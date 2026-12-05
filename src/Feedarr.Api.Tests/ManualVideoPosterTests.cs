using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Dapper;
using Feedarr.Api.Controllers;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Categories;
using Feedarr.Api.Services.ExternalProviders;
using Feedarr.Api.Services.Omdb;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.TheTvdb;
using Feedarr.Api.Services.Titles;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Feedarr.Api.Tests;

public sealed class ManualVideoPosterTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task EarlierPosterOrLegacyContractNeverCallsSupplementalProviders(bool tmdbPoster, bool releaseScoped)
    {
        using var rig = new Rig(tmdbPoster: tmdbPoster);
        var id = rig.CreateRelease();
        var result = await rig.Search(releaseScoped ? id : null);
        var row = Assert.Single(result.GetProperty("results").EnumerateArray());
        Assert.Equal("tmdb", row.GetProperty("Provider").GetString());
        Assert.False(row.TryGetProperty("ArtworkToken", out _));
        Assert.Equal(0, rig.TvdbCalls);
        Assert.Equal(0, rig.OmdbCalls);
    }

    [Fact]
    public async Task TvdbStopsFallbackAfterValidatedImageAndPublishesUsingOnlyTheReleaseToken()
    {
        using var rig = new Rig();
        var id = rig.CreateRelease();
        var result = await rig.Search(id);
        var row = Find(result, "thetvdb");
        var token = row.GetProperty("ArtworkToken").GetString()!;
        Assert.Contains("/manual-preview/", row.GetProperty("PosterUrl").GetString());
        Assert.Equal(0, rig.OmdbCalls);
        Assert.IsType<NotFoundResult>(rig.Controller.GetManualVideoPreview(id + 1, token));
        Assert.IsType<FileContentResult>(rig.Controller.GetManualVideoPreview(id, token));

        var invalid = await rig.Controller.SetManualPoster(id, new() { Provider = "thetvdb", PosterPath = "https://example.com/forged.png" }, default);
        Assert.IsType<BadRequestObjectResult>(invalid);
        Assert.Null(rig.Contract.GetReleaseForPoster(id)!.PosterFile);

        var publication = await rig.Controller.SetManualPoster(id, new() { Provider = "thetvdb", ArtworkToken = token }, default);
        Assert.IsType<OkObjectResult>(publication);
        var saved = rig.Contract.GetReleaseForPoster(id)!;
        Assert.Equal("thetvdb", saved.ManualMatchProvider);
        Assert.Equal("123", saved.ManualMatchId);
        Assert.Equal("thetvdb", saved.PosterProvider);
        Assert.NotNull(saved.MatchRevision);
        Assert.Equal(PosterTestImage.Create(), File.ReadAllBytes(Path.Combine(rig.Contract.PostersDirectory, saved.PosterFile!)));
        Assert.IsType<ConflictObjectResult>(await rig.Controller.SetManualPoster(id, new() { Provider = "thetvdb", ArtworkToken = token }, default));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public async Task OmdbUsesManualReserveAfterTvdbHasNoUsablePoster(bool tvdbEnabled, bool temporary, bool callTvdb)
    {
        using var rig = new Rig(tvdbEnabled: tvdbEnabled, tvdbPoster: false, tvdbTemporary: temporary);
        var id = rig.CreateRelease();
        Assert.Null(rig.Quota.Reserve(false, default));
        Assert.Equal(0, rig.Quota.Snapshot().AutomaticRemaining);

        var result = await rig.Search(id);
        Assert.Equal(temporary, result.GetProperty("providersErrored").GetBoolean());
        Assert.NotNull(Find(result, "omdb").GetProperty("ArtworkToken").GetString());
        Assert.Equal(callTvdb, rig.TvdbCalls > 0);
        Assert.Equal(1, rig.OmdbCalls);
        Assert.Equal(0, rig.Quota.Snapshot().Remaining);
    }

    [Fact]
    public async Task IrrelevantTmdbPosterAndInvalidTvdbImageDoNotStopFallback()
    {
        using var rig = new Rig(tmdbPoster: true, tmdbTitle: "Another Film", invalidArtwork: true);
        var result = await rig.Search(rig.CreateRelease());
        Assert.True(result.GetProperty("providersErrored").GetBoolean());
        Assert.NotNull(Find(result, "omdb").GetProperty("ArtworkToken").GetString());
        Assert.Equal(1, rig.OmdbCalls);
        Assert.False(Directory.Exists(rig.Contract.PostersDirectory) &&
            Directory.EnumerateFiles(rig.Contract.PostersDirectory).Any());
    }

    [Fact]
    public async Task DisabledAndUnconfiguredProvidersAreSkippedAndExhaustedQuotaIsReported()
    {
        using (var disabled = new Rig(tvdbEnabled: false, omdbEnabled: false))
        {
            var result = await disabled.Search(disabled.CreateRelease());
            Assert.False(result.GetProperty("providersErrored").GetBoolean());
            Assert.Equal(0, disabled.TvdbCalls + disabled.OmdbCalls);
        }
        using (var unconfigured = new Rig(tvdbKey: null, omdbKey: null))
        {
            var result = await unconfigured.Search(unconfigured.CreateRelease());
            Assert.False(result.GetProperty("providersErrored").GetBoolean());
            Assert.Equal(0, unconfigured.TvdbCalls + unconfigured.OmdbCalls);
        }
        using var exhausted = new Rig(tvdbEnabled: false);
        Assert.Null(exhausted.Quota.Reserve(true, default));
        Assert.Null(exhausted.Quota.Reserve(true, default));
        var exhaustedResult = await exhausted.Search(exhausted.CreateRelease());
        Assert.True(exhaustedResult.GetProperty("providersErrored").GetBoolean());
        Assert.Equal(0, exhausted.OmdbCalls);
    }

    [Fact]
    public async Task OmdbUsesCorroboratedImdbAndPreservesCanonicalIdentityAndMetadata()
    {
        using var rig = new Rig(tvdbEnabled: false);
        var id = rig.CreateRelease();
        rig.Releases.SetManualMatch(id, "tmdb", "movie", "100");
        using (var conn = rig.Contract.Database.Open())
            conn.Execute("""
                UPDATE media_entities SET ext_provider='tmdb', ext_provider_id='100', ext_title='Canonical title'
                WHERE id=(SELECT entity_id FROM releases WHERE id=@id)
                """, new { id });
        var before = rig.Contract.GetReleaseForPoster(id)!;
        var token = Find(await rig.Search(id), "omdb").GetProperty("ArtworkToken").GetString();
        Assert.Contains("i=tt1234567", rig.OmdbQuery);

        var result = await rig.Controller.SetManualPoster(id, new() { Provider = "omdb", ArtworkToken = token }, default);
        Assert.IsType<OkObjectResult>(result);
        var after = rig.Contract.GetReleaseForPoster(id)!;
        Assert.Equal(before.EntityId, after.EntityId);
        Assert.Equal(100, after.TmdbId);
        Assert.Equal("tmdb", after.ManualMatchProvider);
        Assert.Equal("100", after.ManualMatchId);
        Assert.Equal("Canonical title", after.ExtTitle);
        Assert.Equal("omdb", after.PosterProvider);
        Assert.NotEqual(before.MatchRevision, after.MatchRevision);
    }

    private static JsonElement Find(JsonElement result, string provider) =>
        Assert.Single(result.GetProperty("results").EnumerateArray(), row => row.GetProperty("Provider").GetString() == provider);

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json")
    };

    private static HttpResponseMessage Image() => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(PosterTestImage.Create()) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } }
    };

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(send(request));
    }

    private sealed class ArtworkFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(request =>
        {
            Assert.Equal("images.example.com", request.RequestUri!.Host);
            Assert.Null(request.Headers.Authorization);
            return Image();
        }));
    }

    private sealed class Rig : IDisposable
    {
        private readonly ManualVideoPosterCache _cache = new();
        private readonly TheTvdbState _tvdbState = new();
        private readonly OmdbState _omdbState = new();
        private readonly MemoryCache _stats = new(new MemoryCacheOptions());
        private readonly HttpClient _tvdbHttp;
        private readonly HttpClient _omdbHttp;
        internal readonly PosterMatchingContractTestRig Contract;
        internal readonly ReleaseRepository Releases;
        internal readonly PostersController Controller;
        internal readonly OmdbQuota Quota;
        internal int TvdbCalls { get; private set; }
        internal int OmdbCalls { get; private set; }
        internal string? OmdbQuery { get; private set; }

        internal Rig(bool tmdbPoster = false, bool tvdbEnabled = true, bool omdbEnabled = true,
            bool tvdbPoster = true, bool tvdbTemporary = false, string? tvdbKey = "mock-tvdb", string? omdbKey = "mock-omdb",
            string tmdbTitle = "The Matrix", bool invalidArtwork = false)
        {
            Contract = new(PosterContractScenario.MovieTmdbHit, tmdbResponse: (req, _) =>
                Task.FromResult<HttpResponseMessage?>(req.RequestUri!.AbsolutePath switch
                {
                    "/3/search/movie" => Json(new { results = new[]
                    {
                        new { id = 100, title = tmdbTitle, release_date = "1999-01-01",
                            poster_path = tmdbPoster ? "/tmdb.jpg" : null }
                    } }),
                    "/3/movie/100/external_ids" => Json(new { id = 100, imdb_id = "tt1234567" }),
                    _ => null
                }));
            Releases = new(Contract.Database, new TitleParser(), new UnifiedCategoryResolver());
            var registry = new ExternalProviderRegistry();
            Contract.ExternalInstances.Create(new() { ProviderKey = "thetvdb", Enabled = tvdbEnabled, Auth = new() { ["apiKey"] = tvdbKey } });
            Contract.ExternalInstances.Create(new() { ProviderKey = "omdb", Enabled = omdbEnabled, Auth = new() { ["apiKey"] = omdbKey } });
            var config = new ActiveExternalProviderConfigResolver(Contract.ExternalInstances, registry, NullLogger<ActiveExternalProviderConfigResolver>.Instance);
            var limiter = new ExternalProviderLimiter(Contract.Settings, NullLogger<ExternalProviderLimiter>.Instance);
            var stats = new ProviderStatsService(new StatsRepository(Contract.Database, _stats));
            Quota = new(Contract.Database, OptionsFactory.Create(new OmdbQuotaOptions { Budget = 2, ManualReserve = 1 }), TimeProvider.System);

            _tvdbHttp = new(new Handler(req =>
            {
                TvdbCalls++;
                if (tvdbTemporary) return new(HttpStatusCode.ServiceUnavailable);
                if (req.RequestUri!.Host == "artworks.thetvdb.com")
                    return invalidArtwork ? new(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(new byte[] { 1, 2, 3 }) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } }
                    } : Image();
                return req.RequestUri.AbsolutePath switch
                {
                    "/v4/login" => Json(new { status = "success", data = new { token = "test-token" } }),
                    "/v4/search" => Json(new { status = "success", data = new[] { new { tvdb_id = "123", name = "The Matrix", year = "1999" } } }),
                    "/v4/movies/123/extended" => Json(new { status = "success", data = new { id = 123, name = "The Matrix", year = "1999",
                        image = tvdbPoster ? "https://artworks.thetvdb.com/banners/test.png" : null } }),
                    _ => throw new InvalidOperationException(req.RequestUri.AbsolutePath)
                };
            }));
            _omdbHttp = new(new OmdbQuotaHandler(Quota) { InnerHandler = new Handler(req =>
            {
                OmdbCalls++;
                OmdbQuery = req.RequestUri!.Query;
                return Json(new { Response = "True", imdbID = "tt1234567", Title = "The Matrix", Year = "1999", Type = "movie",
                    Poster = "https://images.example.com/test.png" });
            }) });
            var tvdb = new TheTvdbClient(_tvdbHttp, config, limiter, stats, _tvdbState);
            var omdb = new OmdbClient(_omdbHttp, config, limiter, stats, Quota, _omdbState, TimeProvider.System);
            var service = new ManualVideoPosterService(Releases, Contract.Tmdb, Contract.Tvmaze, tvdb, omdb, config,
                limiter, new ArtworkFactory(), _cache,
                NullLogger<ManualVideoPosterService>.Instance);
            Controller = new(Releases, null!, null!, Contract.Posters, null!, null!, null!, Contract.Tmdb,
                null!, null!, null!, null!, null!, null!, null!, null!, NullLogger<PostersController>.Instance,
                manualVideoPosters: service)
            {
                ControllerContext = new() { HttpContext = new DefaultHttpContext() }
            };
        }

        internal long CreateRelease() => Contract.CreateRelease("The.Matrix.1999.1080p", "The Matrix", 1999, UnifiedCategory.Film, "movie");

        internal async Task<JsonElement> Search(long? releaseId) =>
            JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(
                await Controller.Search("The Matrix", "movie", default, releaseId)).Value);

        public void Dispose()
        {
            _tvdbHttp.Dispose();
            _omdbHttp.Dispose();
            _stats.Dispose();
            _cache.Dispose();
            _tvdbState.Dispose();
            _omdbState.Dispose();
            Contract.Dispose();
        }
    }
}
