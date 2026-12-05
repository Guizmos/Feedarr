using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Feedarr.Api.Controllers;
using Feedarr.Api.Data;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Dtos.Providers;
using Feedarr.Api.Options;
using Feedarr.Api.Services;
using Feedarr.Api.Services.ExternalProviders;
using Feedarr.Api.Services.Omdb;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Feedarr.Api.Tests;

public sealed class OmdbClientTests
{
    private static readonly JsonSerializerOptions ProviderJson = new();
    [Fact]
    public async Task DisabledByDefaultAndConnectionProbeUsesManualReserveWithoutLeakingCredentials()
    {
        using var rig = new Rig((_, _) => Task.FromResult(Record("tt1285016")), budget: 2, reserve: 1);
        var instance = rig.Create();
        Assert.False(instance.Enabled);
        Assert.Equal(OmdbStatus.NotConfigured, (await rig.Client.GetByImdbIdAsync("tt1285016", default)).Status);
        Assert.Equal(0, rig.Transport.Calls);
        Assert.Null(rig.Quota.Reserve(manual: false, default));

        var controller = new ExternalProvidersController(rig.Registry, rig.Instances,
            new ExternalProviderTestService(null!, rig.Stats, NullLogger<ExternalProviderTestService>.Instance, omdb: rig.Client),
            omdbQuota: rig.Quota);
        var bad = Assert.IsType<ObjectResult>(controller.Create(new()
        {
            ProviderKey = "omdb", BaseUrl = "https://example.com/", Auth = new() { ["apiKey"] = "mock-key" }
        }));
        Assert.Equal(400, bad.StatusCode);
        var first = Assert.IsType<OkObjectResult>(await controller.Test(instance.InstanceId, default));
        Assert.True(Assert.IsType<ExternalProviderTestResultDto>(first.Value).Ok);
        var second = Assert.IsType<OkObjectResult>(await controller.Test(instance.InstanceId, default));
        Assert.Equal("omdb_local_budget", Assert.IsType<ExternalProviderTestResultDto>(second.Value).Error);
        Assert.Equal(1, rig.Transport.Calls);
        Assert.Equal(1, rig.Stats.SnapshotByProvider()["omdb"].Calls);
        var api = Assert.IsType<OkObjectResult>(controller.Get());
        var json = System.Text.Json.JsonSerializer.Serialize(api.Value);
        Assert.DoesNotContain("mock-key", json);
        Assert.Contains("\"Used\":2", json);
        Assert.Contains("\"Remaining\":0", json);
    }

    [Fact]
    public async Task AtomicallyReservesAcrossInstancesAndPersistsTheRollingWindow()
    {
        using var rig = new Rig((_, _) => throw new InvalidOperationException(), budget: 8, reserve: 3);
        var quota = Enumerable.Range(0, 20).Select(_ => rig.ReopenQuota()).ToArray();
        var auto = await Task.WhenAll(quota.Select(q => Task.Run(() => q.Reserve(false, default))));
        Assert.Equal(5, auto.Count(result => result is null));
        Assert.Equal(15, auto.Count(result => result == OmdbStatus.LocalBudget));
        Assert.Equal(3, rig.ReopenQuota().Snapshot().Remaining);

        var manual = await Task.WhenAll(quota.Select(q => Task.Run(() => q.Reserve(true, default))));
        Assert.Equal(3, manual.Count(result => result is null));
        Assert.Equal(0, rig.ReopenQuota().Snapshot().Remaining);
        rig.Clock.Now += TimeSpan.FromHours(23);
        Assert.Equal(OmdbStatus.LocalBudget, rig.ReopenQuota().Reserve(true, default));
        rig.Clock.Now += TimeSpan.FromHours(1);
        Assert.Equal(8, rig.ReopenQuota().Snapshot().Remaining);
        Assert.Equal(5, rig.ReopenQuota().Snapshot().AutomaticRemaining);
    }

    [Fact]
    public async Task CoalescesConcurrentLookupsAndParsesRangesAndMissingValues()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var respond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var rig = new Rig(async (request, ct) =>
        {
            Assert.Equal("www.omdbapi.com", request.RequestUri!.Host);
            Assert.Contains("apikey=mock-key", request.RequestUri.Query);
            if (request.RequestUri.Query.Contains("i=tt1234567"))
            {
                started.TrySetResult();
                await respond.Task.WaitAsync(ct);
                return Record("tt1234567", "2014–2017", "series");
            }
            Assert.Contains("t=Un%20titre%20%26%20suite", request.RequestUri.Query);
            Assert.Contains("y=2024", request.RequestUri.Query);
            Assert.Contains("type=series", request.RequestUri.Query);
            return Record("tt1234568", "2024–", "series", "https://example.com/poster.jpg");
        });
        rig.Create(enabled: true);
        var calls = Enumerable.Range(0, 10).Select(_ => rig.Client.GetByImdbIdAsync("tt1234567", default)).ToArray();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        respond.SetResult();

        Assert.All(await Task.WhenAll(calls), answer =>
        {
            Assert.Equal(OmdbStatus.Found, answer.Status);
            Assert.Equal(2014, answer.Metadata!.StartYear);
            Assert.Equal(2017, answer.Metadata.EndYear);
            Assert.False(answer.Metadata.Ongoing);
            Assert.Equal(OmdbMediaType.Series, answer.Metadata.Type);
            Assert.Null(answer.Metadata.PosterUrl);
            Assert.Null(answer.Metadata.Plot);
        });
        Assert.Equal(1, rig.Transport.Calls);

        var title = await rig.Client.SearchByTitleAsync("Un titre & suite", 2024, OmdbMediaType.Series, default);
        Assert.True(title.Metadata!.Ongoing);
        Assert.Null(title.Metadata.EndYear);
        Assert.Equal("https://example.com/poster.jpg", title.Metadata.PosterUrl!.AbsoluteUri);
        Assert.Equal(2, rig.Quota.Snapshot().Used);
    }

    [Theory]
    [InlineData(200, "Request limit reached!", true)]
    [InlineData(429, "", true)]
    [InlineData(200, "Invalid API key!", false)]
    [InlineData(200, "Movie not found!", false)]
    [InlineData(200, "Unexpected!", false)]
    public async Task RecognizesProviderErrorsAndPersistsQuotaSuspension(int status, string message, bool suspended)
    {
        using var rig = new Rig((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = JsonContent.Create(new { Response = "False", Error = message }, options: ProviderJson)
        }));
        rig.Create(enabled: true);
        var result = await rig.Client.GetByImdbIdAsync("tt1234567", default);
        Assert.Equal(suspended ? OmdbStatus.ProviderQuota : message switch
        {
            "Invalid API key!" => OmdbStatus.InvalidAuthentication,
            "Movie not found!" => OmdbStatus.Absent,
            _ => OmdbStatus.InvalidResponse
        }, result.Status);

        if (suspended)
        {
            Assert.NotNull(rig.ReopenQuota().Snapshot().SuspendedUntil);
            Assert.Equal(OmdbStatus.ProviderQuota, rig.ReopenQuota().Reserve(true, default));
            Assert.Equal(OmdbStatus.ProviderQuota, (await rig.Client.GetByImdbIdAsync("tt1122334", default)).Status);
            Assert.Equal(1, rig.Quota.Snapshot().Used);
            Assert.Equal(1, rig.Transport.Calls);
            rig.Clock.Now += TimeSpan.FromDays(1);
            Assert.Null(rig.ReopenQuota().Reserve(false, default));
        }
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task CountsEveryRetryAndStopsWhenItsBudgetIsGone(bool timeout, int budget)
    {
        using var rig = new Rig((_, _) => timeout ? throw new TimeoutException() : throw new HttpRequestException("private URL"),
            budget: budget, reserve: 0);
        rig.Create(enabled: true);
        var result = await rig.Client.GetByImdbIdAsync("tt1234567", default);
        Assert.Equal(timeout ? OmdbStatus.Timeout : OmdbStatus.NetworkError, result.Status);
        Assert.Equal(budget, rig.Transport.Calls);
        Assert.Equal(budget, rig.Quota.Snapshot().Used);
        Assert.Equal(budget, rig.Stats.SnapshotByProvider()["omdb"].Failures);
    }

    private static HttpResponseMessage Record(string id, string year = "2010", string type = "movie", string poster = "N/A") =>
        new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                Response = "True", imdbID = id, Title = "Title", Year = year, Type = type, Poster = poster, Plot = "N/A"
            }, options: ProviderJson)
        };

    private sealed class ClockStub : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class TransportHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return send(request, ct);
        }
    }

    private sealed class Rig : IDisposable
    {
        private readonly PosterMatchingContractTestRig.TestWorkspace _workspace = new();
        private readonly OmdbState _state = new();
        private readonly MemoryCache _statsCache = new(new MemoryCacheOptions());
        private readonly HttpClient _http;
        private readonly OmdbQuotaOptions _options;
        internal readonly ClockStub Clock = new();
        internal readonly ExternalProviderRegistry Registry = new();
        internal readonly ExternalProviderInstanceRepository Instances;
        internal readonly TransportHandler Transport;
        internal readonly OmdbClient Client;
        internal readonly OmdbQuota Quota;
        internal readonly ProviderStatsService Stats;

        internal Rig(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send, int budget = 800, int reserve = 100)
        {
            _options = new() { Budget = budget, ManualReserve = reserve };
            var db = CreateDb();
            new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
            var protection = new PosterMatchingContractTestRig.DeterministicProtectionService();
            var settings = new SettingsRepository(db, protection, NullLogger<SettingsRepository>.Instance);
            Instances = new(db, settings, protection, Registry, NullLogger<ExternalProviderInstanceRepository>.Instance);
            var resolver = new ActiveExternalProviderConfigResolver(Instances, Registry, NullLogger<ActiveExternalProviderConfigResolver>.Instance);
            Quota = ReopenQuota();
            Stats = new(new StatsRepository(db, _statsCache));
            Transport = new(send);
            _http = new(new OmdbQuotaHandler(Quota) { InnerHandler = Transport });
            Client = new(_http, resolver, new ExternalProviderLimiter(settings, NullLogger<ExternalProviderLimiter>.Instance), Stats, Quota, _state, Clock);
        }

        internal OmdbQuota ReopenQuota() => new(CreateDb(), OptionsFactory.Create(_options), Clock);
        private Db CreateDb() => new(OptionsFactory.Create(new AppOptions { DataDir = _workspace.DataDir }));
        internal Feedarr.Api.Models.ExternalProviderInstance Create(bool? enabled = null) =>
            Instances.Create(new() { ProviderKey = "omdb", Enabled = enabled, Auth = new() { ["apiKey"] = "mock-key" } });

        public void Dispose()
        {
            _http.Dispose();
            _state.Dispose();
            _statsCache.Dispose();
            _workspace.Dispose();
        }
    }
}
