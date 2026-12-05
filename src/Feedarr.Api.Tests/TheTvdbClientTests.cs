using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Feedarr.Api.Controllers;
using Feedarr.Api.Data;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Dtos.Providers;
using Feedarr.Api.Options;
using Feedarr.Api.Services;
using Feedarr.Api.Services.ExternalProviders;
using Feedarr.Api.Services.TheTvdb;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

namespace Feedarr.Api.Tests;

public sealed class TheTvdbClientTests
{
    [Fact]
    public async Task DisabledByDefaultAndConnectionTestUsesOnlyOfficialLoginAndOptionalPin()
    {
        using var rig = new Rig(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(TheTvdbClient.ApiBase + "login", request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            var auth = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal("test-key", auth.GetProperty("apikey").GetString());
            Assert.Equal("1234", auth.GetProperty("pin").GetString());
            return Json(new { token = "test-token" });
        });

        var instance = rig.Create(pin: "1234");
        Assert.False(instance.Enabled);
        Assert.Null(await rig.Client.SearchAsync(TheTvdbVideoType.Series, "Title", default));
        Assert.Equal(0, rig.Transport.Calls);

        var controller = new ExternalProvidersController(rig.Registry, rig.Instances,
            new ExternalProviderTestService(null!, rig.Stats, NullLogger<ExternalProviderTestService>.Instance, theTvdb: rig.Client));
        var forged = controller.Create(new ExternalProviderCreateDto
        {
            ProviderKey = "thetvdb", BaseUrl = "https://example.com/", Auth = new() { ["apiKey"] = "test-key" }
        });
        Assert.IsType<ObjectResult>(forged);
        Assert.Equal(400, ((ObjectResult)forged).StatusCode);

        var result = Assert.IsType<OkObjectResult>(await controller.Test(instance.InstanceId, default));
        Assert.True(Assert.IsType<ExternalProviderTestResultDto>(result.Value).Ok);
        var json = JsonSerializer.SerializeToElement(result.Value);
        Assert.DoesNotContain("test-key", json.GetRawText());
        Assert.DoesNotContain("test-token", json.GetRawText());
        Assert.DoesNotContain("1234", json.GetRawText());
        Assert.Equal(1, rig.Stats.SnapshotByProvider()["thetvdb"].Calls);
    }

    [Fact]
    public async Task ConcurrencyAndUnauthorizedRenewalReuseTokenAndValidatedMetadata()
    {
        var logins = 0;
        var detailCalls = 0;
        using var rig = new Rig(async (request, ct) =>
        {
            Assert.Equal("api4.thetvdb.com", request.RequestUri!.Host);
            var path = request.RequestUri.AbsolutePath;
            if (path == "/v4/login")
            {
                var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
                Assert.False(body.TryGetProperty("pin", out _));
                return Json(new { token = $"token-{Interlocked.Increment(ref logins)}" });
            }

            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            if (request.Headers.Authorization?.Parameter == "token-1")
                return new(HttpStatusCode.Unauthorized);
            Assert.Equal("token-2", request.Headers.Authorization?.Parameter);

            if (path == "/v4/search")
            {
                Assert.Contains("query=Un%20titre%20%26%20suite", request.RequestUri.Query);
                Assert.Contains("type=movie", request.RequestUri.Query);
                return Json(new[] { new { tvdb_id = "77" } });
            }
            if (path == "/v4/search/remoteid/tt1234567")
                return Json(new[] { new { series = new { id = 42 } } });

            Assert.Equal("/v4/series/42/extended", path);
            Interlocked.Increment(ref detailCalls);
            return Json(new { id = 42, name = "Series", remoteIds = new[] { new { id = "tt1234567" } },
                image = "https://artworks.thetvdb.com/banners/poster.jpg" });
        });
        rig.Create(enabled: true);

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => rig.Client.GetDetailsAsync(TheTvdbVideoType.Series, 42, default)));
        Assert.All(results, row => Assert.Equal("tt1234567", row!.Value.GetProperty("remoteIds")[0].GetProperty("id").GetString()));
        Assert.Equal(2, logins);
        Assert.Equal(1, detailCalls);
        Assert.Single((await rig.Client.SearchAsync(TheTvdbVideoType.Movie, "Un titre & suite", default))!.Value.EnumerateArray());
        Assert.Single((await rig.Client.SearchByRemoteIdAsync("tt1234567", default))!.Value.EnumerateArray());
        Assert.Equal(6, rig.Stats.SnapshotByProvider()["thetvdb"].Calls);
        Assert.Equal(1, rig.Stats.SnapshotByProvider()["thetvdb"].Failures);
    }

    [Fact]
    public async Task InvalidRecordAndQuotaAreNotCachedAndArtworkNeverCarriesBearer()
    {
        var records = 0;
        using var rig = new Rig((request, _) =>
        {
            var uri = request.RequestUri!;
            if (uri.Host == "artworks.thetvdb.com")
            {
                Assert.Null(request.Headers.Authorization);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(new byte[] { 1, 2, 3 })
                    {
                        Headers = { ContentType = new MediaTypeHeaderValue("image/jpeg") }
                    }
                });
            }

            if (uri.AbsolutePath == "/v4/login") return Task.FromResult(Json(new { token = "test-token" }));
            Assert.Equal("/v4/movies/77/extended", uri.AbsolutePath);
            return Task.FromResult(++records switch
            {
                1 => Json(new { id = 88 }),
                2 => new HttpResponseMessage(HttpStatusCode.TooManyRequests),
                _ => Json(new { id = 77 })
            });
        });
        rig.Create(enabled: true);

        await Assert.ThrowsAsync<InvalidDataException>(() => rig.Client.GetDetailsAsync(TheTvdbVideoType.Movie, 77, default));
        var quota = await Assert.ThrowsAsync<HttpRequestException>(() => rig.Client.GetDetailsAsync(TheTvdbVideoType.Movie, 77, default));
        Assert.Equal(HttpStatusCode.TooManyRequests, quota.StatusCode);
        Assert.NotNull(await rig.Client.GetDetailsAsync(TheTvdbVideoType.Movie, 77, default));
        Assert.Equal(new byte[] { 1, 2, 3 }, await rig.Client.DownloadArtworkAsync(new("https://artworks.thetvdb.com/banners/poster.jpg"), default));
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Client.DownloadArtworkAsync(new("https://artworks.thetvdb.com.invalid/banners/poster.jpg"), default));
        Assert.Equal(5, rig.Transport.Calls);
    }

    private static HttpResponseMessage Json(object data) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new { status = "success", data })
    };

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
        private readonly TheTvdbState _state = new();
        private readonly MemoryCache _statsCache = new(new MemoryCacheOptions());
        private readonly HttpClient _http;
        internal TheTvdbClient Client { get; }
        internal TransportHandler Transport { get; }
        internal ProviderStatsService Stats { get; }
        internal ExternalProviderRegistry Registry { get; } = new();
        internal ExternalProviderInstanceRepository Instances { get; }

        internal Rig(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        {
            var db = new Db(Microsoft.Extensions.Options.Options.Create(new AppOptions { DataDir = _workspace.DataDir }));
            new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
            var protection = new PosterMatchingContractTestRig.DeterministicProtectionService();
            var settings = new SettingsRepository(db, protection, NullLogger<SettingsRepository>.Instance);
            Instances = new(db, settings, protection, Registry, NullLogger<ExternalProviderInstanceRepository>.Instance);
            var resolver = new ActiveExternalProviderConfigResolver(Instances, Registry, NullLogger<ActiveExternalProviderConfigResolver>.Instance);
            Stats = new(new StatsRepository(db, _statsCache));
            Transport = new(send);
            _http = new(Transport);
            Client = new(_http, resolver, new ExternalProviderLimiter(settings, NullLogger<ExternalProviderLimiter>.Instance), Stats, _state);
        }

        internal Feedarr.Api.Models.ExternalProviderInstance Create(bool? enabled = null, string? pin = null) =>
            Instances.Create(new() { ProviderKey = "thetvdb", Enabled = enabled, Auth = new() { ["apiKey"] = "test-key", ["pin"] = pin } });

        public void Dispose()
        {
            _http.Dispose();
            _state.Dispose();
            _statsCache.Dispose();
            _workspace.Dispose();
        }
    }
}
