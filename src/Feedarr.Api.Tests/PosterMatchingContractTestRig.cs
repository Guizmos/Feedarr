using System.Net;
using System.Text;
using System.Text.Json;
using Dapper;
using Feedarr.Api.Data;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Dtos.Providers;
using Feedarr.Api.Models;
using Feedarr.Api.Options;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Categories;
using Feedarr.Api.Services.ComicVine;
using Feedarr.Api.Services.ExternalProviders;
using Feedarr.Api.Services.Fanart;
using Feedarr.Api.Services.GoogleBooks;
using Feedarr.Api.Services.Igdb;
using Feedarr.Api.Services.Jikan;
using Feedarr.Api.Services.MusicBrainz;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.OpenLibrary;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Rawg;
using Feedarr.Api.Services.Security;
using Feedarr.Api.Services.TheAudioDb;
using Feedarr.Api.Services.Titles;
using Feedarr.Api.Services.Tmdb;
using Feedarr.Api.Services.TvMaze;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Feedarr.Api.Tests;

internal enum PosterContractScenario
{
    MovieTmdbHit,
    MovieTmdbFallbackFanart,
    MovieTmdbNoPosterNoFanart,
    SeriesTvmazeHit,
    SeriesTvmazeHitNoTvdb,
    SeriesTvmazeMissTmdb,
    SeriesTmdbFallbackFanart,
    EmissionAmbiguousTmdbFallback,
    CacheReuseMovie,
    GameIgdbHit,
    GameIgdbMiss,
    GameRawgHit,
    AnimeJikanHit,
    AudioAudioDbHit,
    BookGoogleBooksHit,
    ComicComicVineHit
}

internal sealed record PosterContractSnapshot(
    bool Ok,
    int StatusCode,
    string? PosterProvider,
    string? PosterFile,
    string? MatchSource,
    int? TmdbId,
    int? TvdbId,
    bool Cached,
    string? Error);

internal sealed class PosterMatchingContractTestRig : IDisposable
{
    private readonly TestWorkspace _workspace;
    private readonly Db _db;
    private ReleaseRepository _releases;
    private PosterFetchService _posters;
    private readonly Func<AppOptions, PosterFetchService> _createPosters;
    private readonly TmdbHandler _tmdbHandler;
    private readonly TvMazeHandler _tvmazeHandler;
    internal IgdbClient Igdb => _igdbDetails;
    internal RawgClient Rawg { get; }
    internal RawgAuthenticationState RawgState { get; } = new();
    internal ExternalProviderInstanceRepository ExternalInstances { get; private set; } = null!;
    internal TmdbClient Tmdb { get; }
    internal TvMazeClient Tvmaze { get; }
    internal int TvmazeMatchingRequests => _tvmazeHandler.MatchingRequests;
    internal int TvmazeImageRequests => _tvmazeHandler.ImageRequests;
    private readonly IgdbHandler _igdbHandler;
    private readonly IgdbClient _igdbDetails;
    private readonly RawgContractHandler _rawgHandler;

    public PosterMatchingContractTestRig(PosterContractScenario scenario, bool completeTmdbMetadata = false, int tmdbTotalPages = 1, string? localizedMovieTitle = null,
        Action<AppOptions>? configure = null,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>>? tmdbResponse = null,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>>? jikanResponse = null,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>>? igdbResponse = null,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>>? rawgResponse = null,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>>? audioResponse = null,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>>? musicBrainzResponse = null,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>>? booksResponse = null,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>>? openLibraryResponse = null,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>>? comicResponse = null,
        Microsoft.Extensions.Logging.ILogger<PosterFetchService>? posterLogger = null,
        IgdbMatchingState? igdbMatchingState = null,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>>? tvmazeResponse = null,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>>? fanartResponse = null,
        IPosterFileStore? posterFileStore = null, bool isolatedV3 = false)
    {
        _workspace = new TestWorkspace();

        _db = new Db(OptionsFactory.Create(new AppOptions
        {
            DataDir = _workspace.DataDir,
            DbFileName = "feedarr.db"
        }));

        new MigrationsRunner(_db, NullLogger<MigrationsRunner>.Instance).Run();

        var protection = new DeterministicProtectionService();
        var settings = Settings = new SettingsRepository(_db, protection, NullLogger<SettingsRepository>.Instance);
        var stats = new ProviderStatsService(new StatsRepository(_db, new MemoryCache(new MemoryCacheOptions())));

        var registry = new ExternalProviderRegistry();
        var externalInstances = new ExternalProviderInstanceRepository(
            _db,
            settings,
            protection,
            registry,
            NullLogger<ExternalProviderInstanceRepository>.Instance);

        ExternalInstances = externalInstances;
        SeedExternalInstances(externalInstances);
        if (scenario == PosterContractScenario.GameRawgHit)
            externalInstances.Create(new ExternalProviderCreateDto { ProviderKey = ExternalProviderKeys.Rawg, Enabled = true,
                Auth = new Dictionary<string, string?> { ["apiKey"] = "rawg-test-key" } });

        if (musicBrainzResponse is not null)
            externalInstances.Create(new ExternalProviderCreateDto { ProviderKey = ExternalProviderKeys.MusicBrainz, Enabled = true });

        var resolver = new ActiveExternalProviderConfigResolver(
            externalInstances,
            registry,
            NullLogger<ActiveExternalProviderConfigResolver>.Instance);

        _tmdbHandler = new TmdbHandler(scenario);
        HttpMessageHandler tmdbTransport = completeTmdbMetadata ? new CompleteSearchMetadataHandler(_tmdbHandler, tmdbTotalPages, localizedMovieTitle) : _tmdbHandler;
        if (tmdbResponse is not null) tmdbTransport = new OverrideTmdbHandler(tmdbTransport, tmdbResponse);
        var tmdb = Tmdb = new TmdbClient(new HttpClient(new MatchingProviderRequestHandler(tmdbTransport)), settings, stats, resolver);
        HttpMessageHandler fanartTransport = new FanartHandler(scenario);
        if (fanartResponse is not null) fanartTransport = new OverrideTmdbHandler(fanartTransport, fanartResponse);
        var fanart = new FanartClient(new HttpClient(fanartTransport), stats, resolver, settings);
        _igdbHandler = new IgdbHandler(scenario);
        HttpMessageHandler igdbTransport = _igdbHandler;
        if (igdbResponse is not null) igdbTransport = new OverrideTmdbHandler(igdbTransport, igdbResponse);
        var igdb = new IgdbClient(new HttpClient(new MatchingProviderRequestHandler(igdbTransport)), stats, resolver, igdbMatchingState);
        _igdbDetails = igdb;
        _tvmazeHandler = new TvMazeHandler(scenario);
        HttpMessageHandler tvmazeTransport = _tvmazeHandler;
        if (tvmazeResponse is not null) tvmazeTransport = new OverrideTmdbHandler(tvmazeTransport, tvmazeResponse);
        var tvmaze = Tvmaze = new TvMazeClient(new HttpClient(new MatchingProviderRequestHandler(tvmazeTransport)), stats, resolver);
        HttpMessageHandler jikanTransport = new JikanHandler(scenario);
        if (jikanResponse is not null) jikanTransport = new OverrideTmdbHandler(jikanTransport, jikanResponse);
        var jikan = new JikanClient(new HttpClient(jikanTransport), resolver, stats);
        HttpMessageHandler audioTransport = new TheAudioDbHandler(scenario);
        if (audioResponse is not null) audioTransport = new OverrideTmdbHandler(audioTransport, audioResponse);
        var theAudioDb = new TheAudioDbClient(new HttpClient(audioTransport), resolver, stats);
        AudioClient = theAudioDb;
        HttpMessageHandler booksTransport = new GoogleBooksHandler(scenario);
        if (booksResponse is not null) booksTransport = new OverrideTmdbHandler(booksTransport, booksResponse);
        var googleBooks = new GoogleBooksClient(new HttpClient(booksTransport), resolver, stats);
        HttpMessageHandler comicTransport = new ComicVineHandler(scenario);
        if (comicResponse is not null) comicTransport = new OverrideTmdbHandler(comicTransport, comicResponse);
        var comicVine = new ComicVineClient(new HttpClient(comicTransport), resolver, stats);
        ComicClient = comicVine;

        _releases = new ReleaseRepository(_db, new TitleParser(), new UnifiedCategoryResolver());
        var activity = new ActivityRepository(_db, new BadgeSignal());
        var matchCache = new PosterMatchCacheService(_db);
        var orchestrator = new PosterMatchingOrchestrator(
            new VideoMatchingStrategy(),
            new GameMatchingStrategy(),
            new AnimeMatchingStrategy(),
            new AudioMatchingStrategy(),
            new GenericMatchingStrategy());

        HttpMessageHandler libraryTransport = new NullHttpHandler();
        if (openLibraryResponse is not null) libraryTransport = new OverrideTmdbHandler(libraryTransport, openLibraryResponse);
        var openLibrary = new OpenLibraryClient(new HttpClient(libraryTransport), stats);
        _rawgHandler = new RawgContractHandler();
        HttpMessageHandler rawgTransport = scenario == PosterContractScenario.GameRawgHit ? _rawgHandler : new NullHttpHandler();
        if (rawgResponse is not null) rawgTransport = new OverrideTmdbHandler(rawgTransport, rawgResponse);
        var rawg = Rawg = new RawgClient(new HttpClient(new MatchingProviderRequestHandler(rawgTransport)), stats, resolver, RawgState);
        HttpMessageHandler musicTransport = new NullHttpHandler();
        if (musicBrainzResponse is not null) musicTransport = new OverrideTmdbHandler(musicTransport, musicBrainzResponse);
        var musicBrainz = new MusicBrainzClient(new HttpClient(musicTransport), resolver, stats);

        var posterOptions = new AppOptions { DataDir = _workspace.DataDir, DbFileName = "feedarr.db" };
        configure?.Invoke(posterOptions);
        _createPosters = options => new PosterFetchService(
            _releases,
            activity,
            tmdb,
            fanart,
            igdb,
            tvmaze,
            jikan,
            theAudioDb,
            googleBooks,
            openLibrary,
            rawg,
            comicVine,
            musicBrainz,
            OptionsFactory.Create(options),
            new TestWebHostEnvironment(_workspace.RootDir),
            orchestrator,
            resolver,
            posterLogger ?? NullLogger<PosterFetchService>.Instance, fileStore: posterFileStore, automaticVideoArtwork: AutomaticArtwork) { IsolatedV3Allowed = isolatedV3 };

        _posters = _createPosters(posterOptions);
        SeedSource();
    }

    internal AutomaticVideoArtwork? AutomaticArtwork { get; set; }
    internal string PostersDirectory => Path.Combine(_workspace.DataDir, "posters");
    internal void RestartPosters(Action<AppOptions> configure, bool reopenRepository = false)
    {
        var options = new AppOptions { DataDir = _workspace.DataDir, DbFileName = "feedarr.db" };
        configure(options);
        if (reopenRepository)
            _releases = new ReleaseRepository(_db, new TitleParser(), new UnifiedCategoryResolver());
        _posters = _createPosters(options);
    }

    public long CreateRelease(
        string title,
        string titleClean,
        int? year,
        UnifiedCategory unifiedCategory,
        string mediaType,
        int? tmdbId = null,
        string? extProvider = null,
        string? extOverview = null,
        long? extUpdatedAtTs = null)
    {
        using var conn = _db.Open();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        return conn.ExecuteScalar<long>(
            """
            INSERT INTO releases(
              source_id,
              guid,
              title,
              created_at_ts,
              published_at_ts,
              title_clean,
              year,
              unified_category,
              media_type,
              tmdb_id,
              ext_provider,
              ext_overview,
              ext_updated_at_ts
            )
            VALUES(
              1,
              @guid,
              @title,
              @ts,
              @ts,
              @titleClean,
              @year,
              @unifiedCategory,
              @mediaType,
              @tmdbId,
              @extProvider,
              @extOverview,
              @extUpdatedAtTs
            );
            SELECT last_insert_rowid();
            """,
            new
            {
                guid = Guid.NewGuid().ToString("N"),
                title,
                ts = now,
                titleClean,
                year,
                unifiedCategory = unifiedCategory.ToString(),
                mediaType,
                tmdbId,
                extProvider,
                extOverview,
                extUpdatedAtTs
            });
    }

    public async Task<PosterContractSnapshot> FetchSnapshotAsync(long releaseId)
    {
        var result = await FetchAsync(releaseId);
        var release = _releases.GetForPoster(releaseId);

        string? matchSource;
        using (var conn = _db.Open())
        {
            matchSource = conn.ExecuteScalar<string?>(
                "SELECT match_source FROM poster_matches ORDER BY last_seen_ts DESC, created_ts DESC LIMIT 1;");
        }

        var bodyJson = JsonSerializer.Serialize(result.Body);
        using var bodyDoc = JsonDocument.Parse(bodyJson);
        var root = bodyDoc.RootElement;

        return new PosterContractSnapshot(
            Ok: result.Ok,
            StatusCode: result.StatusCode,
            PosterProvider: release?.PosterProvider,
            PosterFile: release?.PosterFile,
            MatchSource: matchSource,
            TmdbId: release?.TmdbId,
            TvdbId: release?.TvdbId,
            Cached: TryGetBool(root, "cached"),
            Error: TryGetString(root, "error"));
    }

    public async Task<PosterFetchResult> FetchAsync(long releaseId, CancellationToken ct = default)
        => await _posters.FetchPosterAsync(releaseId, ct, logSingle: true, skipIfExists: true);

    public ReleaseForPoster? GetReleaseForPoster(long releaseId)
        => _releases.GetForPoster(releaseId);

    internal void SetManualTitleForTest(long id)
    {
        using var conn = _db.Open();
        conn.Execute("UPDATE releases SET title_manual_override=1 WHERE id=@id", new { id });
    }

    internal SettingsRepository Settings { get; }
    internal Feedarr.Api.Data.Db Database => _db;
    internal Feedarr.Api.Services.Matching.Replay.MatchingReplayReader ReplayReader => new(_db, new DeterministicProtectionService());
    internal PosterFetchService Posters => _posters;
    internal string DatabasePath => _db.DbPath;
    internal TheAudioDbClient AudioClient { get; }
    internal ComicVineClient ComicClient { get; }
    public ReleaseRepository Repository => _releases;
    public IReadOnlyList<Uri> TmdbSearchRequests => _tmdbHandler.SearchRequests;
    public IReadOnlyList<string> IgdbSearchRequests => _igdbHandler.SearchRequests;
    public IReadOnlyList<Uri> RawgSearchRequests => _rawgHandler.SearchRequests;

    public long IngestRelease(string raw, UnifiedCategory category)
    {
        var guid = Guid.NewGuid().ToString("N");
        _releases.UpsertMany(1, "TEST", new[]
        {
            new Feedarr.Api.Services.Torznab.TorznabItem
            {
                Guid = guid, Title = raw, CategoryId = 2000, CategoryIds = new() { 2000 }
            }
        }, categoryMap: new() { [2000] = (UnifiedCategoryMappings.ToKey(category), UnifiedCategoryMappings.ToLabel(category)) });
        using var conn = _db.Open();
        return conn.ExecuteScalar<long>("SELECT id FROM releases WHERE source_id = 1 AND guid = @guid", new { guid });
    }
    public void BeforeIgdbDetails(Func<Task> action) => _igdbHandler.BeforeDetails = action;
    public Task<Microsoft.AspNetCore.Mvc.IActionResult> FetchIgdbDetailsAsync(long id)
        => new Feedarr.Api.Controllers.ReleasesController(_releases, _db, new TitleParser(), _igdbDetails, null!,
            NullLogger<Feedarr.Api.Controllers.ReleasesController>.Instance).FetchIgdbDetails(id, true, default);

    public int TmdbDetailsCalls => _tmdbHandler.DetailsCalls;

    public void SeedPosterMatch(
        string mediaType,
        string titleClean,
        int? year,
        int? tmdbId,
        int? tvdbId,
        int? tvmazeId,
        string? posterFile,
        string matchSource = "tvmaze",
        string? posterProvider = "tvmaze",
        string? posterProviderId = null)
    {
        var normalizedTitle = TitleNormalizer.NormalizeTitle(titleClean);
        var fingerprint = PosterMatchCacheService.BuildFingerprint(
            new PosterTitleKey(mediaType, normalizedTitle, year, null, null));
        var idsJson = PosterMatchCacheService.SerializeIds(new PosterMatchIds(tmdbId, tvdbId, tvmazeId, null, null));
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var cache = new PosterMatchCacheService(_db);
        cache.Upsert(new Feedarr.Api.Services.Posters.PosterMatch(
            fingerprint: fingerprint,
            mediaType: mediaType,
            normalizedTitle: normalizedTitle,
            year: year,
            season: null,
            episode: null,
            idsJson: idsJson,
            confidence: 0.95,
            matchSource: matchSource,
            posterFile: posterFile,
            posterProvider: posterProvider,
            posterProviderId: posterProviderId,
            posterLang: null,
            posterSize: "original",
            createdTs: now,
            lastSeenTs: now,
            lastAttemptTs: null,
            lastError: null));
    }

    public Feedarr.Api.Services.Posters.PosterMatch? TryGetCachedMatch(string mediaType, string normalizedTitle, int? year, int? season = null, int? episode = null)
    {
        var fingerprint = PosterMatchCacheService.BuildFingerprint(
            new PosterTitleKey(mediaType, normalizedTitle, year, season, episode));
        var cache = new PosterMatchCacheService(_db);
        return cache.TryGet(fingerprint);
    }

    private static bool TryGetBool(JsonElement root, string propertyName)
    {
        return root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty(propertyName, out var value)
            && value.ValueKind == JsonValueKind.True;
    }

    private static string? TryGetString(JsonElement root, string propertyName)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return null;
        if (!root.TryGetProperty(propertyName, out var value))
            return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private void SeedSource()
    {
        using var conn = _db.Open();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        conn.Execute(
            """
            INSERT INTO sources(
              id,
              name,
              enabled,
              torznab_url,
              api_key,
              auth_mode,
              created_at_ts,
              updated_at_ts
            )
            VALUES(
              1,
              'Test Source',
              1,
              'http://localhost:9117/api',
              'x',
              'query',
              @ts,
              @ts
            );
            """,
            new { ts = now });
    }

    private static void SeedExternalInstances(ExternalProviderInstanceRepository repository)
    {
        repository.Create(new ExternalProviderCreateDto
        {
            ProviderKey = ExternalProviderKeys.Tmdb,
            Enabled = true,
            Auth = new Dictionary<string, string?> { ["apiKey"] = "tmdb-key" }
        });

        repository.Create(new ExternalProviderCreateDto
        {
            ProviderKey = ExternalProviderKeys.Tvmaze,
            Enabled = true,
            Auth = new Dictionary<string, string?> { ["apiKey"] = "" }
        });

        repository.Create(new ExternalProviderCreateDto
        {
            ProviderKey = ExternalProviderKeys.Fanart,
            Enabled = true,
            Auth = new Dictionary<string, string?> { ["apiKey"] = "fanart-key" }
        });

        repository.Create(new ExternalProviderCreateDto
        {
            ProviderKey = ExternalProviderKeys.Igdb,
            Enabled = true,
            Auth = new Dictionary<string, string?>
            {
                ["clientId"] = "igdb-client-id",
                ["clientSecret"] = "igdb-client-secret"
            }
        });

        repository.Create(new ExternalProviderCreateDto
        {
            ProviderKey = ExternalProviderKeys.Jikan,
            Enabled = true
        });

        repository.Create(new ExternalProviderCreateDto
        {
            ProviderKey = ExternalProviderKeys.GoogleBooks,
            Enabled = true,
            Auth = new Dictionary<string, string?> { ["apiKey"] = "google-books-key" }
        });

        repository.Create(new ExternalProviderCreateDto
        {
            ProviderKey = ExternalProviderKeys.TheAudioDb,
            Enabled = true,
            Auth = new Dictionary<string, string?> { ["apiKey"] = "theaudiodb-key" }
        });

        repository.Create(new ExternalProviderCreateDto
        {
            ProviderKey = ExternalProviderKeys.ComicVine,
            Enabled = true,
            Auth = new Dictionary<string, string?> { ["apiKey"] = "comicvine-key" }
        });
    }

    public void Dispose()
    {
        Tmdb.Dispose();
        Tvmaze.Dispose();
        RawgState.Dispose();
        _workspace.Dispose();
    }

    internal sealed class DeterministicProtectionService : IApiKeyProtectionService
    {
        public string Protect(string plainText)
        {
            if (string.IsNullOrWhiteSpace(plainText))
                return "";
            if (IsProtected(plainText))
                return plainText;
            return "ENC:TEST:" + plainText;
        }

        public string Unprotect(string protectedText)
        {
            if (TryUnprotect(protectedText, out var plainText))
                return plainText;
            return protectedText;
        }

        public bool TryUnprotect(string protectedText, out string plainText)
        {
            plainText = protectedText;
            if (string.IsNullOrWhiteSpace(protectedText))
                return true;
            if (!IsProtected(protectedText))
                return true;
            if (protectedText.StartsWith("ENC:TEST:", StringComparison.Ordinal))
            {
                plainText = protectedText["ENC:TEST:".Length..];
                return true;
            }

            return false;
        }

        public bool IsProtected(string value)
            => !string.IsNullOrWhiteSpace(value) && value.StartsWith("ENC:", StringComparison.Ordinal);
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public TestWebHostEnvironment(string rootDir)
        {
            ApplicationName = "Feedarr.Api.Tests";
            EnvironmentName = "Test";
            ContentRootPath = rootDir;
            ContentRootFileProvider = new NullFileProvider();
            WebRootPath = rootDir;
            WebRootFileProvider = new NullFileProvider();
        }

        public string ApplicationName { get; set; }
        public IFileProvider WebRootFileProvider { get; set; }
        public string WebRootPath { get; set; }
        public string EnvironmentName { get; set; }
        public string ContentRootPath { get; set; }
        public IFileProvider ContentRootFileProvider { get; set; }
    }

    internal sealed class TestWorkspace : IDisposable
    {
        public TestWorkspace()
        {
            RootDir = Path.Combine(Path.GetTempPath(), "feedarr-tests", Guid.NewGuid().ToString("N"));
            DataDir = Path.Combine(RootDir, "data");
            Directory.CreateDirectory(DataDir);
        }

        public string RootDir { get; }
        public string DataDir { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(RootDir))
                    Directory.Delete(RootDir, true);
            }
            catch
            {
            }
        }
    }

    private sealed class RawgContractHandler : HttpMessageHandler
    {
        public List<Uri> SearchRequests { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.Host == "api.rawg.io")
            {
                SearchRequests.Add(request.RequestUri);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                    """{"count":1,"next":null,"results":[{"id":123,"name":"Game Hit","platforms":[{"platform":{"id":4}}],"released":"2022-01-01","background_image":"https://rawg.test/cover.jpg"}]}""", Encoding.UTF8, "application/json") });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(PosterTestImage.Create()) });
        }
    }

    private sealed class OverrideTmdbHandler(HttpMessageHandler inner,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>> response) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => await response(request, ct) ?? await base.SendAsync(request, ct);
    }

    private sealed class CompleteSearchMetadataHandler(HttpMessageHandler inner, int totalPages, string? localizedMovieTitle) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (request.RequestUri!.AbsolutePath.Contains("/search/"))
            {
                var json = System.Text.Json.Nodes.JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))!;
                if (localizedMovieTitle is not null && request.RequestUri.AbsolutePath.Contains("/search/movie") &&
                    Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(request.RequestUri.Query).ContainsKey("language"))
                    foreach (var row in json["results"]!.AsArray()) row!["title"] = localizedMovieTitle;
                json["page"] = 1;
                json["total_pages"] = totalPages;
                json["total_results"] = json["results"]!.AsArray().Count;
                response.Content = new StringContent(json.ToJsonString(), Encoding.UTF8, "application/json");
            }
            return response;
        }
    }

    private sealed class TmdbHandler : HttpMessageHandler
    {
        private readonly PosterContractScenario _scenario;
        public int DetailsCalls { get; private set; }
        public List<Uri> SearchRequests { get; } = new();

        public TmdbHandler(PosterContractScenario scenario)
        {
            _scenario = scenario;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? new Uri("https://api.themoviedb.org/3/");
            var path = uri.AbsolutePath.ToLowerInvariant();

            if (path.Contains("/search/")) SearchRequests.Add(uri);

            if (path.Contains("/search/movie"))
                return Task.FromResult(JsonResponse(MovieSearchPayload()));

            if (path.Contains("/search/tv"))
                return Task.FromResult(JsonResponse(TvSearchPayload()));

            if (path.EndsWith("/alternative_titles"))
                return Task.FromResult(JsonResponse(WithIdentity("{\"titles\":[]}", path)));

            if (path.Contains("/images"))
                return Task.FromResult(JsonResponse(WithIdentity(ImagesPayload(path), path)));

            if (path.Contains("/external_ids"))
                return Task.FromResult(JsonResponse(path.Contains("/tv/700/") ? "{\"tvdb_id\":8700}" : "{\"tvdb_id\":8600}"));

            if (path.Contains("/find/3001"))
                return Task.FromResult(JsonResponse("{\"tv_results\":[{\"id\":501}]}"));

            if (path.Contains("/credits"))
                return Task.FromResult(JsonResponse(WithIdentity("{\"cast\":[],\"crew\":[]}", path)));

            if (path.Contains("/movie/") || path.Contains("/tv/"))
            {
                DetailsCalls++;
                if (path.Contains("/tv/") && request.RequestUri!.Query.Contains("append_to_response"))
                    return Task.FromResult(JsonResponse(WithIdentity("{\"external_ids\":{\"tvdb_id\":8700},\"seasons\":[{\"season_number\":1,\"episode_count\":10}]}", path)));
                return Task.FromResult(JsonResponse(WithIdentity("{\"title\":\"Mock\",\"name\":\"Mock\",\"overview\":\"Mock\",\"genres\":[],\"vote_average\":0,\"vote_count\":0}", path)));
            }

            if (uri.Host.Contains("image.tmdb.org", StringComparison.OrdinalIgnoreCase))
            {
                var bytes = ImageBytesForPath(path);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(bytes)
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static string WithIdentity(string payload, string path)
        {
            var parts = path.Split('/');
            var kind = Array.FindIndex(parts, part => part is "movie" or "tv");
            var owner = parts[kind + 1];
            var node = System.Text.Json.Nodes.JsonNode.Parse(payload)!;
            node["id"] = int.Parse(owner!);
            return node.ToJsonString();
        }

        private string MovieSearchPayload()
        {
            var payload = _scenario switch
            {
                PosterContractScenario.MovieTmdbHit => "{\"results\":[{\"id\":100,\"title\":\"The Matrix\",\"original_title\":\"The Matrix\",\"poster_path\":\"/tmdb/matrix-search.jpg\",\"release_date\":\"1999-03-31\",\"original_language\":\"en\"}]}",
                PosterContractScenario.MovieTmdbFallbackFanart => "{\"results\":[{\"id\":200,\"title\":\"Fallback Movie\",\"original_title\":\"Fallback Movie\",\"poster_path\":\"/tmdb/fallback-empty.jpg\",\"release_date\":\"2001-01-01\",\"original_language\":\"en\"}]}",
                PosterContractScenario.MovieTmdbNoPosterNoFanart => "{\"results\":[{\"id\":210,\"title\":\"No Fanart Movie\",\"original_title\":\"No Fanart Movie\",\"poster_path\":\"/tmdb/no-fanart-empty.jpg\",\"release_date\":\"2002-01-01\",\"original_language\":\"en\"}]}",
                PosterContractScenario.CacheReuseMovie => "{\"results\":[{\"id\":900,\"title\":\"Cache Movie\",\"original_title\":\"Cache Movie\",\"poster_path\":\"/tmdb/cache-900.jpg\",\"release_date\":\"2022-01-01\",\"original_language\":\"en\"}]}",
                _ => "{\"results\":[]}"
            };
            return payload;
        }

        private string TvSearchPayload()
        {
            var payload = _scenario switch
            {
                PosterContractScenario.SeriesTvmazeMissTmdb => "{\"results\":[{\"id\":600,\"name\":\"Show Tmdb Hit\",\"original_name\":\"Show Tmdb Hit\",\"poster_path\":\"/tmdb/series-600.jpg\",\"first_air_date\":\"2018-01-01\",\"original_language\":\"en\"}]}",
                PosterContractScenario.SeriesTmdbFallbackFanart => "{\"results\":[{\"id\":700,\"name\":\"Show Fanart\",\"original_name\":\"Show Fanart\",\"poster_path\":null,\"first_air_date\":\"2019-01-01\",\"original_language\":\"en\"}]}",
                PosterContractScenario.EmissionAmbiguousTmdbFallback => "{\"results\":[{\"id\":800,\"name\":\"Emission TF1\",\"original_name\":\"Emission TF1\",\"poster_path\":\"/tmdb/emission-800.jpg\",\"first_air_date\":\"2024-01-01\",\"original_language\":\"fr\"}]}",
                _ => "{\"results\":[]}"
            };
            return payload;
        }

        private string ImagesPayload(string path)
        {
            if (path.Contains("/movie/100/images"))
                return "{\"posters\":[{\"file_path\":\"/tmdb/matrix-pref.jpg\",\"iso_639_1\":\"fr\",\"vote_average\":8,\"vote_count\":100,\"width\":1000,\"height\":1500}],\"backdrops\":[]}";
            if (path.Contains("/movie/200/images"))
                return "{\"posters\":[],\"backdrops\":[]}";
            if (path.Contains("/movie/210/images"))
                return "{\"posters\":[],\"backdrops\":[]}";
            if (path.Contains("/movie/900/images"))
                return "{\"posters\":[{\"file_path\":\"/tmdb/cache-900.jpg\",\"iso_639_1\":\"en\",\"vote_average\":8,\"vote_count\":10,\"width\":1000,\"height\":1500}],\"backdrops\":[]}";
            if (path.Contains("/tv/501/images") || path.Contains("/tv/999/images"))
                return "{\"posters\":[{\"file_path\":\"/tmdb/known-tv.jpg\",\"iso_639_1\":\"en\",\"vote_average\":8,\"vote_count\":10,\"width\":1000,\"height\":1500}],\"backdrops\":[]}";
            if (path.Contains("/tv/600/images"))
                return "{\"posters\":[{\"file_path\":\"/tmdb/series-600-pref.jpg\",\"iso_639_1\":\"en\",\"vote_average\":8,\"vote_count\":10,\"width\":1000,\"height\":1500}],\"backdrops\":[]}";
            if (path.Contains("/tv/800/images"))
                return "{\"posters\":[{\"file_path\":\"/tmdb/emission-800-pref.jpg\",\"iso_639_1\":\"fr\",\"vote_average\":8,\"vote_count\":10,\"width\":1000,\"height\":1500}],\"backdrops\":[]}";
            return "{\"posters\":[],\"backdrops\":[]}";
        }

        private byte[] ImageBytesForPath(string path)
        {
            if (_scenario == PosterContractScenario.MovieTmdbFallbackFanart && path.Contains("fallback-empty"))
                return Array.Empty<byte>();

            if (_scenario == PosterContractScenario.MovieTmdbNoPosterNoFanart && path.Contains("no-fanart-empty"))
                return Array.Empty<byte>();

            if (_scenario == PosterContractScenario.SeriesTmdbFallbackFanart && path.Contains("/w500") && path.Contains("700"))
                return Array.Empty<byte>();

            return PosterTestImage.Create();
        }

        private static HttpResponseMessage JsonResponse(string json)
            => new(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
    }

    private sealed class FanartHandler : HttpMessageHandler
    {
        private readonly PosterContractScenario _scenario;

        public FanartHandler(PosterContractScenario scenario)
        {
            _scenario = scenario;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? new Uri("https://webservice.fanart.tv/v3/");
            var path = uri.AbsolutePath.ToLowerInvariant();

            if (_scenario == PosterContractScenario.MovieTmdbFallbackFanart && path.Contains("/movies/200"))
                return Task.FromResult(JsonResponse("{\"movieposter\":[{\"url\":\"https://img.fanart.tv/fallback-movie.jpg\",\"lang\":\"en\",\"likes\":\"10\"}]}"));

            if (_scenario == PosterContractScenario.SeriesTmdbFallbackFanart && path.Contains("/tv/8700"))
                return Task.FromResult(JsonResponse("{\"tvposter\":[{\"url\":\"https://img.fanart.tv/series-fallback.jpg\",\"lang\":\"en\",\"likes\":\"10\"}]}"));

            if (uri.Host.Contains("img.fanart.tv", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(PosterTestImage.Create())
                });
            }

            return Task.FromResult(JsonResponse("{}"));
        }

        private static HttpResponseMessage JsonResponse(string json)
            => new(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
    }

    private sealed class IgdbHandler : HttpMessageHandler
    {
        private readonly PosterContractScenario _scenario;

        public IgdbHandler(PosterContractScenario scenario)
        {
            _scenario = scenario;
        }

        public Func<Task>? BeforeDetails { get; set; }
        public List<string> SearchRequests { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? new Uri("https://api.igdb.com/v4/games");
            var path = uri.AbsolutePath.ToLowerInvariant();

            if (uri.Host.Contains("id.twitch.tv", StringComparison.OrdinalIgnoreCase))
            {
                return JsonResponse("{\"access_token\":\"token\",\"expires_in\":3600}");
            }

            if (uri.Host.Contains("api.igdb.com", StringComparison.OrdinalIgnoreCase) && path.EndsWith("/games", StringComparison.Ordinal))
            {
                var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                if (body.Contains("where id =", StringComparison.OrdinalIgnoreCase))
                {
                    if (BeforeDetails is { } callback) { BeforeDetails = null; await callback(); }
                    return JsonResponse("[{\"id\":901,\"name\":\"Game Hit\",\"summary\":\"Mock\",\"genres\":[],\"total_rating\":0,\"total_rating_count\":0}]");
                }

                // Default game fixtures are complete single-page results. Terminal
                // probes have no additional candidates; overrides can model pagination.
                if (System.Text.RegularExpressions.Regex.Match(body, @"offset\s+(\d+)") is { Success: true } offset &&
                    int.Parse(offset.Groups[1].Value) > 0)
                    return JsonResponse("[]");

                if (_scenario == PosterContractScenario.GameIgdbHit)
                {
                    SearchRequests.Add(body);
                    return JsonResponse("[{\"id\":901,\"name\":\"Game Hit\",\"first_release_date\":1640995200,\"platforms\":[6],\"cover\":{\"url\":\"//images.igdb.com/igdb/upload/t_thumb/game901.jpg\"}}]");
                }

                if (_scenario == PosterContractScenario.GameIgdbMiss)
                {
                    SearchRequests.Add(body);
                    return JsonResponse("[]");
                }
            }

            if (uri.Host.Contains("images.igdb.com", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(PosterTestImage.Create())
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage JsonResponse(string json)
            => new(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
    }

    private sealed class TvMazeHandler : HttpMessageHandler
    {
        internal int MatchingRequests;
        internal int ImageRequests;
        private readonly PosterContractScenario _scenario;

        public TvMazeHandler(PosterContractScenario scenario)
        {
            _scenario = scenario;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? new Uri("https://api.tvmaze.com/");
            if (uri.Host == "api.tvmaze.com") Interlocked.Increment(ref MatchingRequests);
            if (uri.Host == "static.tvmaze.com") Interlocked.Increment(ref ImageRequests);
            var path = uri.AbsolutePath.ToLowerInvariant();
            var query = Uri.UnescapeDataString(uri.Query);

            if (path.Contains("/search/shows"))
            {
                if (_scenario == PosterContractScenario.SeriesTvmazeHit)
                    return Task.FromResult(JsonResponse("[{\"show\":{\"id\":3001,\"name\":\"Show Tvmaze Hit\",\"premiered\":\"2015-01-01\",\"externals\":{\"imdb\":\"tt03001\",\"thetvdb\":3001},\"image\":{\"medium\":\"https://static.tvmaze.com/medium-3001.jpg\",\"original\":\"https://static.tvmaze.com/original-3001.jpg\"}}}]"));

                if (_scenario == PosterContractScenario.SeriesTvmazeHitNoTvdb)
                    return Task.FromResult(JsonResponse("[{\"show\":{\"id\":3101,\"name\":\"Show Tvmaze Hit\",\"premiered\":\"2015-01-01\",\"externals\":{\"imdb\":\"tt03101\"},\"image\":{\"medium\":\"https://static.tvmaze.com/medium-3101.jpg\",\"original\":\"https://static.tvmaze.com/original-3101.jpg\"}}}]"));

                if (_scenario == PosterContractScenario.EmissionAmbiguousTmdbFallback)
                    return Task.FromResult(JsonResponse("[{\"show\":{\"id\":4010,\"name\":\"Random Program\",\"premiered\":\"2000-01-01\",\"externals\":{\"imdb\":\"tt04010\",\"thetvdb\":4010},\"image\":{\"medium\":\"https://static.tvmaze.com/medium-4010.jpg\",\"original\":\"https://static.tvmaze.com/original-4010.jpg\"}}}]"));

                if (query.Contains("Show", StringComparison.OrdinalIgnoreCase) || query.Contains("TF1", StringComparison.OrdinalIgnoreCase))
                    return Task.FromResult(JsonResponse("[]"));
            }

            if (path.Contains("/shows/3001/episodes"))
                return Task.FromResult(JsonResponse("[{\"id\":30011,\"season\":1,\"number\":2,\"_links\":{\"show\":{\"href\":\"https://api.tvmaze.com/shows/3001\"}}}]"));
            if (path.Contains("/shows/3001"))
                return Task.FromResult(JsonResponse("{\"id\":3001,\"name\":\"Show Tvmaze Hit\",\"premiered\":\"2015-01-01\",\"externals\":{\"imdb\":\"tt03001\",\"thetvdb\":3001},\"image\":{\"medium\":\"https://static.tvmaze.com/medium-3001.jpg\",\"original\":\"https://static.tvmaze.com/original-3001.jpg\"}}"));

            if (path.Contains("/shows/3101"))
                return Task.FromResult(JsonResponse("{\"id\":3101,\"name\":\"Show Tvmaze Hit\",\"premiered\":\"2015-01-01\",\"externals\":{\"imdb\":\"tt03101\"},\"image\":{\"medium\":\"https://static.tvmaze.com/medium-3101.jpg\",\"original\":\"https://static.tvmaze.com/original-3101.jpg\"}}"));

            if (uri.Host.Contains("static.tvmaze.com", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(PosterTestImage.Create())
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage JsonResponse(string json)
            => new(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
    }

    private sealed class JikanHandler : HttpMessageHandler
    {
        private readonly PosterContractScenario _scenario;

        public JikanHandler(PosterContractScenario scenario)
        {
            _scenario = scenario;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? new Uri("https://api.jikan.moe/v4/");
            var path = uri.AbsolutePath.ToLowerInvariant();

            if (!uri.Host.Contains("cdn.jikan.moe", StringComparison.OrdinalIgnoreCase) && path.Contains("/anime"))
            {
                if (_scenario == PosterContractScenario.AnimeJikanHit)
                {
                    var item = new { mal_id = 1500, title = "Naruto", title_english = "Naruto", title_japanese = "ナルト", year = 2002, type = "TV", episodes = 220,
                        status = "Finished Airing", relations = Array.Empty<object>(), synopsis = "Mock anime synopsis", score = 8.5,
                        images = new { jpg = new { large_image_url = "https://cdn.jikan.moe/images/anime/naruto.jpg" } }, genres = new[] { new { name = "Action" } } };
                    var payload = path.EndsWith("/full") ? JsonSerializer.Serialize(new { data = item }) :
                        JsonSerializer.Serialize(new { data = new[] { item }, pagination = new { current_page = 1, has_next_page = false, items = new { total = 1 } } });
                    return Task.FromResult(JsonResponse(payload));
                }
                return Task.FromResult(JsonResponse("{\"data\":[]}"));
            }

            if (uri.Host.Contains("cdn.jikan.moe", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(PosterTestImage.Create())
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage JsonResponse(string json)
            => new(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
    }

    private sealed class TheAudioDbHandler : HttpMessageHandler
    {
        private readonly PosterContractScenario _scenario;

        public TheAudioDbHandler(PosterContractScenario scenario)
        {
            _scenario = scenario;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? new Uri("https://www.theaudiodb.com/api/v1/json/");
            var path = uri.AbsolutePath.ToLowerInvariant();

            if (path.Contains("searchtrack.php"))
            {
                if (_scenario == PosterContractScenario.AudioAudioDbHit)
                    return Task.FromResult(JsonResponse("{\"track\":[{\"idTrack\":\"4500\",\"strTrack\":\"Around the World\",\"strArtist\":\"Daft Punk\",\"strDescriptionEN\":\"Mock audio description\",\"strGenre\":\"Electronic\",\"intYearReleased\":\"1997\",\"strTrackThumb\":\"https://www.theaudiodb.com/images/media/track/around.jpg\",\"intScore\":\"8.0\"}]}"));
                return Task.FromResult(JsonResponse("{\"track\":null}"));
            }

            if (path.Contains("searchalbum.php"))
            {
                if (_scenario == PosterContractScenario.AudioAudioDbHit)
                    return Task.FromResult(JsonResponse("{\"album\":[{\"idAlbum\":\"5500\",\"strAlbum\":\"Around the World\",\"strArtist\":\"Daft Punk\",\"strDescriptionEN\":\"Mock audio album\",\"strGenre\":\"Electronic\",\"intYearReleased\":\"1997\",\"strAlbumThumb\":\"https://www.theaudiodb.com/images/media/album/around.jpg\",\"intScore\":\"7.8\"}]}"));
                return Task.FromResult(JsonResponse("{\"album\":null}"));
            }

            if (uri.Host.Contains("theaudiodb.com", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".jpg", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(PosterTestImage.Create())
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage JsonResponse(string json)
            => new(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
    }

    private sealed class GoogleBooksHandler : HttpMessageHandler
    {
        private readonly PosterContractScenario _scenario;

        public GoogleBooksHandler(PosterContractScenario scenario)
        {
            _scenario = scenario;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? new Uri("https://www.googleapis.com/books/v1/");
            var path = uri.AbsolutePath.ToLowerInvariant();

            if (path.Contains("/volumes"))
            {
                if (_scenario == PosterContractScenario.BookGoogleBooksHit)
                    return Task.FromResult(JsonResponse("{\"totalItems\":1,\"items\":[{\"id\":\"book-900\",\"volumeInfo\":{\"title\":\"Clean Architecture\",\"description\":\"Mock book description\",\"publishedDate\":\"2017-09-20\",\"categories\":[\"Software Engineering\"],\"averageRating\":4.2,\"ratingsCount\":200,\"imageLinks\":{\"thumbnail\":\"https://books.google.com/mock-book.jpg\"},\"industryIdentifiers\":[{\"type\":\"ISBN_13\",\"identifier\":\"9780134494166\"}]}}]}"));
                return Task.FromResult(JsonResponse("{\"totalItems\":0,\"items\":[]}"));
            }

            if (uri.Host.Contains("books.google.com", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(PosterTestImage.Create())
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage JsonResponse(string json)
            => new(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
    }

    private sealed class ComicVineHandler : HttpMessageHandler
    {
        private readonly PosterContractScenario _scenario;

        public ComicVineHandler(PosterContractScenario scenario)
        {
            _scenario = scenario;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? new Uri("https://comicvine.gamespot.com/api/");
            var path = uri.AbsolutePath.ToLowerInvariant();

            if (path.Contains("/search"))
            {
                if (_scenario == PosterContractScenario.ComicComicVineHit)
                    return Task.FromResult(JsonResponse("{\"status_code\":1,\"number_of_total_results\":1,\"results\":[{\"resource_type\":\"issue\",\"issue_number\":\"1\",\"volume\":{\"name\":\"Batman\",\"id\":100},\"id\":9900,\"name\":\"Batman #1\",\"deck\":\"Mock comic deck\",\"description\":\"<p>Mock comic description</p>\",\"cover_date\":\"2020-10-01\",\"site_detail_url\":\"https://comicvine.gamespot.com/batman-1\",\"image\":{\"original_url\":\"https://comicvine.gamespot.com/mock-comic.jpg\"}}]}"));
                return Task.FromResult(JsonResponse("{\"results\":[]}"));
            }

            if (uri.Host.Contains("comicvine.gamespot.com", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".jpg", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(PosterTestImage.Create())
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage JsonResponse(string json)
            => new(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
    }

    private sealed class NullHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
