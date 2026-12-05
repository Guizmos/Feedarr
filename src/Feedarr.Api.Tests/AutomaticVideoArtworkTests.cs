using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Dapper;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Categories;
using Feedarr.Api.Services.ExternalProviders;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Omdb;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.TheTvdb;
using Feedarr.Api.Services.Titles;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Feedarr.Api.Tests;

public sealed class AutomaticVideoArtworkTests
{
    [Theory]
    [InlineData(true, true, "image", "thetvdb")]
    [InlineData(true, true, "absent", "omdb")]
    [InlineData(true, true, "not_applicable", "omdb")]
    [InlineData(false, true, "image", "omdb")]
    [InlineData(true, false, "image", "omdb")]
    public async Task PublishesOnlyTheFirstUsableArtworkAndKeepsCanonicalIdentity(bool tvdbEnabled, bool tvdbConfigured, string tvdbOutcome, string expected)
    {
        using var rig = new Rig(tvdbEnabled, tvdbOutcome, tvdbKey: tvdbConfigured ? "mock-tvdb" : null);
        var id = rig.Create("Canonical.Title.1999.1080p", tmdbClaim: true);
        var result = await rig.Contract.FetchAsync(id);
        Assert.True(result.Ok, JsonSerializer.Serialize(result.Body));
        var release = rig.Contract.GetReleaseForPoster(id)!;
        Assert.Equal(expected, release.PosterProvider);
        Assert.Equal("tmdb", release.ExtProvider);
        Assert.Equal("100", release.ExtProviderId);
        Assert.Equal("Canonical Title", release.ExtTitle);
        Assert.Equal(100, release.TmdbId);
        Assert.Equal("movie", release.TmdbMediaType);
        Assert.Null(release.ManualMatchProvider);
        using var conn = rig.Contract.Database.Open();
        Assert.Equal("tt1234567", conn.ExecuteScalar<string>("SELECT imdb_id FROM media_entities WHERE id=@EntityId", release));
        Assert.Equal(expected == "thetvdb" || tvdbOutcome == "absent" ? 123 : (int?)null, release.TvdbId);
        Assert.Equal(expected == "omdb" ? 1 : 0, rig.OmdbCalls);
        if (tvdbEnabled && tvdbConfigured && expected == "omdb") Assert.True(rig.Order.ToArray().ToList().IndexOf("thetvdb:lookup") <
            rig.Order.ToArray().ToList().IndexOf("omdb:metadata"));
        Assert.True(File.Exists(Path.Combine(rig.Contract.PostersDirectory, release.PosterFile!)));
    }

    [Theory]
    [InlineData("quota", "quota")]
    [InlineData("temporary", "network_error")]
    [InlineData("timeout", "timeout")]
    [InlineData("invalid", "invalid_response")]
    [InlineData("conflict", "identity_conflict")]
    public async Task StopsTheChainOnProviderFailureAndRemembersItAcrossRestart(string tvdbOutcome, string reason)
    {
        using var rig = new Rig(true, tvdbOutcome);
        var before = rig.Create("Canonical.Title.1999.1080p", tmdbClaim: true);
        Assert.False((await rig.Contract.FetchAsync(before)).Ok);
        Assert.Contains(reason, rig.Contract.GetReleaseForPoster(before)!.PosterLastError);
        Assert.Equal(1, rig.TvdbLookups);
        rig.Restart();
        var after = rig.Create("Canonical.Title.1999.2160p", tmdbClaim: true);
        Assert.False((await rig.Contract.FetchAsync(after)).Ok);
        Assert.Equal(1, rig.TvdbLookups);
        Assert.Equal(0, rig.OmdbCalls);
        Assert.Contains(reason, rig.Contract.GetReleaseForPoster(after)!.PosterLastError);
    }

    [Fact]
    public async Task InvalidPrimaryAbsenceBlocksAllLookupsAndUncorroboratedRssNeverReachesOmdb()
    {
        using (var invalid = new Rig(primaryValid: false))
        {
            Assert.False((await invalid.Contract.FetchAsync(invalid.Create("Unrelated.A.1999.1080p", tmdbClaim: true))).Ok);
            Assert.Empty(invalid.Order);
        }

        using var noEvidence = new Rig(imdb: null);
        var id = noEvidence.Create("Canonical.B.1999.1080p", tmdbClaim: true, rssImdb: "tt1234567");
        Assert.False((await noEvidence.Contract.FetchAsync(id)).Ok);
        Assert.Contains("thetvdb:reverse", noEvidence.Order);
        Assert.DoesNotContain("thetvdb:image", noEvidence.Order);
        Assert.Equal(0, noEvidence.OmdbCalls);
    }

    [Theory]
    [InlineData("100", true)]
    [InlineData("101", false)]
    public async Task ReverseMappingOnlyUsesTheExplicitTmdbLink(string remoteTmdbId, bool matched)
    {
        using var rig = new Rig(imdb: null, reverseTmdbLink: remoteTmdbId);
        var id = rig.Create("Canonical.Title.1999.1080p", tmdbClaim: true);
        Assert.Equal(matched, (await rig.Contract.FetchAsync(id)).Ok);
        var row = rig.Contract.GetReleaseForPoster(id)!;
        Assert.Equal(matched ? 123 : (int?)null, row.TvdbId);
        Assert.Equal(matched ? "thetvdb" : null, row.PosterProvider);
        Assert.Equal(0, rig.OmdbCalls);
    }

    [Fact]
    public async Task NativePosterPersistsProofAndLocalSupplementalPosterIsReusedWithoutAnyNewProviderLookup()
    {
        using (var native = new Rig(nativePoster: true))
        {
            var id = native.Create("Canonical.A.1999.1080p", tmdbClaim: true);
            Assert.True((await native.Contract.FetchAsync(id)).Ok);
            using var conn = native.Contract.Database.Open();
            Assert.Equal("tt1234567", conn.ExecuteScalar<string>("SELECT imdb_id FROM media_entities WHERE id=(SELECT entity_id FROM releases WHERE id=@id)", new { id }));
            Assert.Empty(native.Order);
        }

        using var rig = new Rig();
        var first = rig.Create("Canonical.A.1999.1080p", tmdbClaim: true);
        Assert.True((await rig.Contract.FetchAsync(first)).Ok);
        rig.Restart();
        var second = rig.Create("Unrelated.C.1980.1080p", tmdbClaim: true);
        Assert.True((await rig.Contract.FetchAsync(second)).Ok);
        var original = rig.Contract.GetReleaseForPoster(first)!;
        var reused = rig.Contract.GetReleaseForPoster(second)!;
        Assert.NotEqual(original.EntityId, reused.EntityId);
        Assert.Equal(original.PosterFile, reused.PosterFile);
        Assert.Equal(1, rig.TvdbLookups);
        Assert.Equal(1, rig.Order.Count(item => item == "thetvdb:image"));
        Assert.Equal(0, rig.OmdbCalls);
    }

    [Fact]
    public async Task ReleaseInheritingTheEntityPosterAlsoReportsItsSupplementalProvenance()
    {
        using var rig = new Rig();
        var first = rig.Create("Canonical.A.1999.1080p", tmdbClaim: true);
        var sibling = rig.Create("Canonical.B.1999.1080p", tmdbClaim: true);
        Assert.True((await rig.Contract.FetchAsync(first)).Ok);
        using var conn = rig.Contract.Database.Open();
        conn.Execute("""
            UPDATE releases SET entity_id=(SELECT entity_id FROM releases WHERE id=@first)
            WHERE id=@sibling
            """, new { first, sibling });

        var donor = rig.Contract.GetReleaseForPoster(first)!;
        var inherited = rig.Contract.GetReleaseForPoster(sibling)!;
        Assert.Equal(donor.PosterFile, inherited.PosterFile);
        Assert.Equal("thetvdb", inherited.PosterProvider);
        Assert.Equal(donor.PosterProviderId, inherited.PosterProviderId);
    }

    [Fact]
    public async Task OmdbUsesTheAutomaticBudgetAndCooldownAndKeepsManualReserveAvailable()
    {
        using var rig = new Rig(false, budget: 2, manualReserve: 1, omdbPoster: false);
        var id = rig.Create("Canonical.A.1999.1080p", tmdbClaim: true);
        Assert.False((await rig.Contract.FetchAsync(id)).Ok);
        Assert.Equal(1, rig.OmdbCalls);
        rig.Restart();
        Assert.False((await rig.Contract.FetchAsync(rig.Create("Canonical.B.1999.1080p", tmdbClaim: true))).Ok);
        Assert.Equal(1, rig.OmdbCalls);
        Assert.Equal(0, rig.Quota.Snapshot().AutomaticRemaining);
        var separate = await rig.Service.LookupAsync("tmdb:movie:200", "movie", CorroboratedVideoIds.From("tt1234568", null), (_, _) => { }, default);
        Assert.Equal("quota", separate.Outcome);
        Assert.Equal(1, rig.OmdbCalls);
        Assert.Null(rig.Quota.Reserve(manual: true, default));
    }

    [Fact]
    public async Task ConcurrentWorkSharesTheWholeArtworkLookupAndAProtectedReleaseMakesNoExtraCalls()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var rig = new Rig(imageGate: async ct =>
        {
            started.TrySetResult();
            await gate.Task.WaitAsync(ct);
        });
        var proof = CorroboratedVideoIds.From("tt1234567", null);
        var first = rig.Service.LookupAsync("tmdb:movie:100", "movie", proof, (_, _) => { }, default);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = rig.Service.LookupAsync("tmdb:movie:100", "movie", proof, (_, _) => { }, default);
        gate.TrySetResult();
        Assert.All(await Task.WhenAll(first, second), attempt => Assert.NotNull(attempt.Image));
        Assert.Equal(1, rig.Order.Count(item => item == "thetvdb:image"));

        var id = rig.Create("Protected.C.1999.1080p", tmdbClaim: true);
        rig.Releases.SetManualMatch(id, "tmdb", "movie", "100");
        var before = rig.Contract.GetReleaseForPoster(id)!;
        await rig.Contract.FetchAsync(id);
        var after = rig.Contract.GetReleaseForPoster(id)!;
        Assert.Equal(before.MatchRevision, after.MatchRevision);
        Assert.Null(after.PosterFile);
        Assert.Equal(1, rig.TvdbLookups);
        Assert.Equal(0, rig.OmdbCalls);
    }

    [Fact]
    public async Task TvMazeNullImageUsesOmdbAndKeepsTheTvMazeSnapshot()
    {
        using var rig = new Rig(false, television: true);
        var id = rig.Create("Show Tvmaze Hit (2015)", tmdbClaim: false, television: true);
        var result = await rig.Contract.FetchAsync(id);
        Assert.True(result.Ok, JsonSerializer.Serialize(result.Body));
        var release = rig.Contract.GetReleaseForPoster(id)!;
        Assert.Equal("omdb", release.PosterProvider);
        Assert.Equal("tvmaze", release.ExtProvider);
        Assert.Equal("3001", release.ExtProviderId);
        Assert.Null(release.TmdbId);
        Assert.Equal(123, release.TvdbId);
    }

    [Fact]
    public async Task IncompleteFanartApplicabilityEvidenceBlocksTheSupplementalChain()
    {
        using var rig = new Rig(television: true, incompleteExternalIds: true);
        var id = rig.Create("Show.Tmdb.Hit.S01E02.1080p", tmdbClaim: true, television: true);
        Assert.False((await rig.Contract.FetchAsync(id)).Ok);
        Assert.Empty(rig.Order);
        Assert.Contains("outcome=invalid_response", rig.Contract.GetReleaseForPoster(id)!.PosterLastError);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, true, true, "thetvdb")]
    [InlineData(HttpStatusCode.Unauthorized, false, true, "thetvdb")]
    [InlineData(HttpStatusCode.Unauthorized, false, false, "omdb")]
    [InlineData(HttpStatusCode.Forbidden, false, true, null)]
    [InlineData(HttpStatusCode.TooManyRequests, false, true, null)]
    [InlineData(HttpStatusCode.GatewayTimeout, true, true, null)]
    [InlineData(HttpStatusCode.OK, false, true, null)]
    public async Task ConfirmedFanartAuthenticationFailureAllowsOnlyCorroboratedSupplementalArtwork(
        HttpStatusCode response, bool reverse, bool tvdbEnabled, string? winner)
    {
        using var rig = new Rig(tvdbEnabled, television: true, fanartStatus: response,
            reverseTmdbLink: reverse ? "600" : null);
        var id = rig.Create("Show.Tmdb.Hit.S01E02.1080p", tmdbClaim: true, television: true);
        var result = await rig.Contract.FetchAsync(id);
        var row = rig.Contract.GetReleaseForPoster(id)!;
        Assert.Equal(winner is not null, result.Ok);
        Assert.Equal(winner, row.PosterProvider);
        Assert.Equal(winner == "omdb" ? 1 : 0, rig.OmdbCalls);
        Assert.Equal(1, rig.Order.Count(item => item == "fanart:lookup"));
        if (winner is not null) Assert.Equal("600", row.ExtProviderId);
    }

    [Theory]
    [InlineData("login_unauthorized", "tt1234567", true)]
    [InlineData("login_unauthorized", null, false)]
    [InlineData("login_forbidden", "tt1234567", false)]
    [InlineData("bearer_unauthorized", "tt1234567", false)]
    public async Task OnlyTheTvdbLoginRejectionCanContinueToOmdb(string failure, string? imdb, bool succeeds)
    {
        using var rig = new Rig(tvdbOutcome: failure, imdb: imdb);
        var id = rig.Create("Canonical.Title.1999.1080p", tmdbClaim: true);
        Assert.Equal(succeeds, (await rig.Contract.FetchAsync(id)).Ok);
        Assert.Equal(succeeds ? "omdb" : null, rig.Contract.GetReleaseForPoster(id)!.PosterProvider);
        Assert.Equal(succeeds ? 1 : 0, rig.OmdbCalls);
        if (failure != "login_unauthorized") return;
        rig.Restart();
        await rig.Contract.FetchAsync(rig.Create("Other.Release.1999.1080p", tmdbClaim: true));
        Assert.Equal(1, rig.Order.Count(item => item == "thetvdb:login"));
    }

    [Fact]
    public async Task CorroboratedTvdbIdSkipsExternalSearch()
    {
        using var rig = new Rig(television: true);
        var id = rig.Create("Show Tvmaze Hit (2015)", tmdbClaim: false, television: true);
        var result = await rig.Contract.FetchAsync(id);
        Assert.True(result.Ok, JsonSerializer.Serialize(result.Body));
        var release = rig.Contract.GetReleaseForPoster(id)!;
        Assert.Equal("thetvdb", release.PosterProvider);
        Assert.Equal("tvmaze", release.ExtProvider);
        Assert.Equal(0, rig.TvdbLookups);
        Assert.Equal(0, rig.OmdbCalls);
        Assert.Contains("thetvdb:details", rig.Order);
    }

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json")
    };

    private static HttpResponseMessage Image() => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(PosterTestImage.Create()) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } }
    };

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request, ct);
    }

    private sealed class ArtworkFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler((request, _) =>
        {
            Assert.Equal("images.example.com", request.RequestUri!.Host);
            return Task.FromResult(Image());
        }));
    }

    private sealed class Rig : IDisposable
    {
        private readonly ManualVideoPosterCache _manualCache = new();
        private TheTvdbState _tvdbState = new();
        private OmdbState _omdbState = new();
        private AutomaticVideoArtworkState _state = new();
        private readonly MemoryCache _statsCache = new(new MemoryCacheOptions());
        private readonly HttpClient _tvdbHttp;
        private readonly HttpClient _omdbHttp;
        private readonly ProviderStatsService _stats;
        private readonly IExternalProviderLimiter _limiter;
        private readonly ActiveExternalProviderConfigResolver _config;
        internal readonly PosterMatchingContractTestRig Contract;
        internal readonly ReleaseRepository Releases;
        internal readonly OmdbQuota Quota;
        internal readonly ConcurrentQueue<string> Order = new();
        internal int TvdbLookups => Order.Count(call => call == "thetvdb:lookup");
        internal int OmdbCalls => Order.Count(call => call == "omdb:metadata");
        internal AutomaticVideoArtwork Service { get; private set; } = null!;

        internal Rig(bool tvdbEnabled = true, string tvdbOutcome = "image", bool primaryValid = true, bool nativePoster = false,
            string? imdb = "tt1234567", int budget = 800, int manualReserve = 100, bool omdbPoster = true,
            bool television = false, Func<CancellationToken, Task>? imageGate = null, bool incompleteExternalIds = false,
            string? tvdbKey = "mock-tvdb", string? reverseTmdbLink = null, HttpStatusCode? fanartStatus = null)
        {
            Contract = new(television ? PosterContractScenario.SeriesTvmazeHit : PosterContractScenario.MovieTmdbHit,
                completeTmdbMetadata: true,
                tmdbResponse: (req, _) => Task.FromResult<HttpResponseMessage?>(req.RequestUri!.AbsolutePath switch
                {
                    "/3/movie/100" => Json(new { id = 100, title = "Canonical Title", imdb_id = imdb, poster_path = nativePoster ? "/native.jpg" : null }),
                    "/3/tv/600" when incompleteExternalIds => Json(new { id = 600, name = "Show Tmdb Hit",
                        poster_path = (string?)null, external_ids = new { imdb_id = "tt1234567" } }),
                    "/3/tv/600" when fanartStatus.HasValue => Json(new { id = 600, name = "Show Tmdb Hit",
                        poster_path = (string?)null, external_ids = new { imdb_id = reverseTmdbLink is null ? imdb : null,
                            tvdb_id = reverseTmdbLink is null ? 123 : (int?)null } }),
                    "/3/tv/600/images" when incompleteExternalIds || fanartStatus.HasValue => Json(new { id = 600, posters = Array.Empty<object>() }),
                    "/3/movie/100/images" when !primaryValid => Json(new { id = 100 }),
                    "/3/movie/100/images" => Json(new { id = 100, posters = Array.Empty<object>() }),
                    _ => null
                }),
                fanartResponse: (req, _) =>
                {
                    if (fanartStatus is not { } status) return Task.FromResult<HttpResponseMessage?>(null);
                    Order.Enqueue("fanart:lookup");
                    return Task.FromResult<HttpResponseMessage?>(status == HttpStatusCode.OK
                        ? Json(new { invalid = true }) : new(status));
                },
                tvmazeResponse: (req, _) => Task.FromResult<HttpResponseMessage?>(req.RequestUri!.AbsolutePath == "/shows/3001"
                    ? Json(new { id = 3001, name = "Show Tvmaze Hit", premiered = "2015-01-01",
                        externals = new { imdb = "tt1234567", thetvdb = 123 }, image = (object?)null })
                    : null));
            Releases = new(Contract.Database, new TitleParser(), new UnifiedCategoryResolver());
            var registry = new ExternalProviderRegistry();
            Contract.ExternalInstances.Create(new() { ProviderKey = "thetvdb", Enabled = tvdbEnabled, Auth = new() { ["apiKey"] = tvdbKey } });
            Contract.ExternalInstances.Create(new() { ProviderKey = "omdb", Enabled = true, Auth = new() { ["apiKey"] = "mock-omdb" } });
            _config = new(Contract.ExternalInstances, registry, NullLogger<ActiveExternalProviderConfigResolver>.Instance);
            _limiter = new ExternalProviderLimiter(Contract.Settings, NullLogger<ExternalProviderLimiter>.Instance);
            _stats = new(new StatsRepository(Contract.Database, _statsCache));
            Quota = new(Contract.Database, OptionsFactory.Create(new OmdbQuotaOptions { Budget = budget, ManualReserve = manualReserve }), TimeProvider.System);

            _tvdbHttp = new(new Handler(async (req, ct) =>
            {
                if (req.RequestUri!.Host == "artworks.thetvdb.com")
                {
                    Order.Enqueue("thetvdb:image");
                    if (imageGate is not null) await imageGate(ct);
                    return Image();
                }
                var path = req.RequestUri.AbsolutePath;
                if (path == "/v4/login")
                {
                    Order.Enqueue("thetvdb:login");
                    return tvdbOutcome switch
                    {
                        "login_unauthorized" => new(HttpStatusCode.Unauthorized),
                        "login_forbidden" => new(HttpStatusCode.Forbidden),
                        _ => Json(new { status = "success", data = new { token = "test-token" } })
                    };
                }
                if (path == "/v4/search/remoteid/100")
                {
                    Order.Enqueue("thetvdb:reverse");
                    return Json(new { status = "success", data = reverseTmdbLink is null ? null : new[] { new { movie = new { id = 123 } } } });
                }
                if (path == "/v4/search/remoteid/600")
                {
                    Order.Enqueue("thetvdb:reverse");
                    return Json(new { status = "success", data = new[] { new { series = new { id = 123 } } } });
                }
                if (path == "/v4/search/remoteid/tt1234567")
                {
                    Order.Enqueue("thetvdb:lookup");
                    return tvdbOutcome switch
                    {
                        "quota" => new(HttpStatusCode.TooManyRequests),
                        "bearer_unauthorized" => new(HttpStatusCode.Unauthorized),
                        "temporary" => new(HttpStatusCode.ServiceUnavailable),
                        "timeout" => throw new TimeoutException(),
                        "invalid" => Json(new { status = "success", data = new { wrong = 1 } }),
                        "conflict" => Json(new { status = "success", data = new[] { new { movie = new { id = 123 } }, new { movie = new { id = 124 } } } }),
                        "not_applicable" => Json(new { status = "success", data = Array.Empty<object>() }),
                        _ => Json(new { status = "success", data = new[] { new { movie = new { id = 123 } } } })
                    };
                }
                Assert.Equal(television ? "/v4/series/123/extended" : "/v4/movies/123/extended", path);
                Order.Enqueue("thetvdb:details");
                return Json(new { status = "success", data = new { id = 123, image = tvdbOutcome == "image"
                    ? "https://artworks.thetvdb.com/banners/test.png" : null,
                    remoteIds = reverseTmdbLink is null ? Array.Empty<object>() : new[] { new { sourceName = "TheMovieDB.com", id = reverseTmdbLink } } } });
            }));
            _omdbHttp = new(new OmdbQuotaHandler(Quota) { InnerHandler = new Handler((req, _) =>
            {
                Order.Enqueue("omdb:metadata");
                Assert.Contains("i=tt1234567", req.RequestUri!.Query);
                return Task.FromResult(Json(new { Response = "True", imdbID = "tt1234567", Title = "Other-provider title",
                    Type = television ? "series" : "movie", Poster = omdbPoster ? "https://images.example.com/test.png" : "N/A" }));
            }) });
            Restart();
        }

        internal void Restart()
        {
            _state.Dispose();
            _omdbState.Dispose();
            _tvdbState.Dispose();
            _state = new();
            _omdbState = new();
            _tvdbState = new();
            var tvdb = new TheTvdbClient(_tvdbHttp, _config, _limiter, _stats, _tvdbState);
            var omdb = new OmdbClient(_omdbHttp, _config, _limiter, _stats, Quota, _omdbState, TimeProvider.System);
            var manual = new ManualVideoPosterService(Releases, Contract.Tmdb, Contract.Tvmaze, tvdb, omdb, _config, _limiter,
                new ArtworkFactory(), _manualCache,
                NullLogger<ManualVideoPosterService>.Instance);
            Service = new(manual, tvdb, omdb, new(Contract.Database, TimeProvider.System), _state);
            Contract.AutomaticArtwork = Service;
            Contract.RestartPosters(_ => { });
        }

        internal long Create(string title, bool tmdbClaim, bool television = false, string? rssImdb = null)
        {
            var id = Contract.IngestRelease(title, television ? UnifiedCategory.Serie : UnifiedCategory.Film);
            if (tmdbClaim)
            {
                using var conn = Contract.Database.Open();
                conn.Execute("UPDATE releases SET raw_json=@json WHERE id=@id",
                    new { id, json = JsonSerializer.Serialize(new RssMatchingEvidence(1, television ? 600 : 100, null, rssImdb, null)) });
            }
            return id;
        }

        public void Dispose()
        {
            _tvdbHttp.Dispose();
            _omdbHttp.Dispose();
            _tvdbState.Dispose();
            _omdbState.Dispose();
            _state.Dispose();
            _statsCache.Dispose();
            _manualCache.Dispose();
            Contract.Dispose();
        }
    }
}
