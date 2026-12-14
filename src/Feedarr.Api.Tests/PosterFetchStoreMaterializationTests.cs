using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Dapper;
using Feedarr.Api.Data;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Dtos.Providers;
using Feedarr.Api.Models;
using Feedarr.Api.Options;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Categories;
using Feedarr.Api.Services.ExternalProviders;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Security;
using Feedarr.Api.Services.Titles;
using Feedarr.Api.Services.Tmdb;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using SkiaSharp;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Feedarr.Api.Tests;

public sealed partial class PosterFetchStoreMaterializationTests
{
    [Fact]
    public async Task FetchPosterAsync_AutoDownload_MaterializesStore()
    {
        using var ctx = new PosterStoreContext(ImagePayloadMode.ValidImage);
        var releaseId = ctx.CreateAutomaticMovie("The Matrix", 1999);

        var result = await ctx.Posters.FetchPosterWithEngineAsync(releaseId, CancellationToken.None, skipIfExists: true, IsolatedMatchingEngine.V2);

        Assert.True(result.Ok);

        var release = ctx.Releases.GetForPoster(releaseId);
        Assert.NotNull(release);
        Assert.Equal("tmdb:movie:100", release!.PosterKey);
        Assert.Equal("tmdb-movie-100", release.PosterStoreDir);
        Assert.True(File.Exists(Path.Combine(ctx.StoreDir, "tmdb-movie-100", "w500.webp")));

        using var conn = ctx.Db.Open();
        var refCount = conn.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM poster_store_refs WHERE store_dir = @storeDir AND release_id = @releaseId;",
            new { storeDir = "tmdb-movie-100", releaseId });
        Assert.Equal(1, refCount);
    }

    [Fact]
    public async Task FetchPosterAsync_SkipIfExists_PreservesAmbiguousLegacyFileWithoutMaterializing()
    {
        using var ctx = new PosterStoreContext(ImagePayloadMode.ValidImage);
        var releaseId = ctx.CreateRelease(
            "Cached Movie",
            "Cached Movie",
            1999,
            posterFile: "tmdb-550-w500.jpg",
            posterProvider: "tmdb",
            posterProviderId: "550");

        ctx.WriteLegacyPoster("tmdb-550-w500.jpg", PosterStoreContext.CreateValidImageBytes());

        var result = await ctx.Posters.FetchPosterAsync(releaseId, CancellationToken.None, logSingle: false, skipIfExists: true);

        Assert.False(result.Ok);
        Assert.Equal(409, result.StatusCode);
        Assert.Null(ctx.Releases.GetForPoster(releaseId)!.TmdbId);

        var release = ctx.Releases.GetForPoster(releaseId);
        Assert.NotNull(release);
        Assert.Null(release!.PosterKey);
        Assert.Null(release.PosterStoreDir);
        Assert.True(File.Exists(Path.Combine(ctx.PostersDir, "tmdb-550-w500.jpg")));
        Assert.False(Directory.Exists(Path.Combine(ctx.StoreDir, "tmdb-550")));
        using var conn = ctx.Db.Open();
        Assert.Equal(0, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM poster_store_refs WHERE release_id=@releaseId", new { releaseId }));
    }

    [Fact]
    public async Task FetchPosterAsync_InvalidImageBytes_AreNotPublished()
    {
        using var ctx = new PosterStoreContext(ImagePayloadMode.InvalidImage);
        var releaseId = ctx.CreateAutomaticMovie("The Matrix", 1999);

        var result = await ctx.Posters.FetchPosterAsync(releaseId, CancellationToken.None, logSingle: false, skipIfExists: true);
        Assert.False(result.Ok);
        Assert.Equal("v3:publication:artwork-format-rejected", ctx.Releases.GetForPoster(releaseId)!.PosterLastError);
        Assert.Equal(422, result.StatusCode);

        var release = ctx.Releases.GetForPoster(releaseId);
        Assert.NotNull(release);
        Assert.True(string.IsNullOrEmpty(release!.PosterFile));
        Assert.Null(release.TmdbId);
        Assert.Null(release.ExtOverview);
        Assert.Null(release.ExtProviderId);
        Assert.Null(release.PosterKey);
        using (var conn = ctx.Db.Open())
            Assert.Equal(0, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM poster_store_refs WHERE release_id=@releaseId", new { releaseId }));
        if (Directory.Exists(ctx.PostersDir))
            Assert.Empty(Directory.EnumerateFiles(ctx.PostersDir, "*.jpg", SearchOption.AllDirectories));
        Assert.False(File.Exists(Path.Combine(ctx.PostersDir, "tmdb-100-w500.jpg")));
        Assert.False(File.Exists(Path.Combine(ctx.StoreDir, "tmdb-movie-100", "w500.webp")));
    }

    [Fact]
    public async Task FetchPosterAsync_EstablishedIdentity_PreservesMissingMetadataWithoutRematching()
    {
        using var ctx = new PosterStoreContext(ImagePayloadMode.ValidImage);
        var releaseId = ctx.CreateRelease(
            "Metadata Missing",
            "Metadata Missing",
            1999,
            posterFile: "tmdb-100-w500.jpg",
            posterProvider: "tmdb",
            posterProviderId: "100",
            tmdbId: 100);

        ctx.WriteLegacyPoster("tmdb-100-w500.jpg", PosterStoreContext.CreateValidImageBytes());

        var result = await ctx.Posters.FetchPosterAsync(releaseId, CancellationToken.None, logSingle: false, skipIfExists: true);

        Assert.True(result.Ok);
        var release = ctx.Releases.GetForPoster(releaseId);
        Assert.NotNull(release);
        Assert.Equal(100, release!.TmdbId);
        Assert.Equal("tmdb-100-w500.jpg", release.PosterFile);
        Assert.Null(release.ExtUpdatedAtTs);
        Assert.Null(release.ExtOverview);
        Assert.Equal(0, ctx.TmdbHandler.MovieDetailsCalls);
        Assert.Equal(0, ctx.TmdbHandler.MovieSearchCalls);
    }

    [Fact]
    public async Task FetchPosterAsync_V2IgnoresHistoricalCacheAndPublishesVerifiedMetadata()
    {
        using var ctx = new PosterStoreContext(ImagePayloadMode.ValidImage);
        var releaseId = ctx.CreateAutomaticMovie("The Matrix", 1999);

        ctx.WriteLegacyPoster("tmdb-movie-999-w500.jpg", PosterStoreContext.CreateValidImageBytes());
        ctx.SeedPosterMatch(
            mediaType: "movie",
            titleClean: "The Matrix",
            year: 1999,
            posterFile: "tmdb-movie-999-w500.jpg",
            tmdbId: 999,
            matchSource: "tmdb",
            posterProvider: "tmdb",
            posterProviderId: "movie:999");

        var result = await ctx.Posters.FetchPosterWithEngineAsync(releaseId, CancellationToken.None, skipIfExists: true, IsolatedMatchingEngine.V2);

        Assert.True(result.Ok);
        var release = ctx.Releases.GetForPoster(releaseId);
        Assert.NotNull(release);
        Assert.Equal(100, release!.TmdbId);
        Assert.StartsWith("tmdb-movie-100-v2-", release.PosterFile);
        Assert.True(File.Exists(Path.Combine(ctx.PostersDir, "tmdb-movie-999-w500.jpg")));
        // P1 already covers three admissible years in FR/EN for this reliable year.
        // The historical title cache still cannot choose ID 999 or bypass that collection.
        Assert.Equal(6, ctx.TmdbHandler.MovieSearchCalls);
        Assert.True((release.ExtUpdatedAtTs ?? 0) > 0);
        Assert.Equal("tmdb", release.ExtProvider);
        Assert.Equal(1, ctx.TmdbHandler.MovieDetailsCalls);
    }

    [Fact]
    public async Task FetchPosterAsync_SkipIfExists_WithExistingMetadata_DoesNotRefreshMetadata()
    {
        using var ctx = new PosterStoreContext(ImagePayloadMode.ValidImage);
        var existingTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 120;
        var releaseId = ctx.CreateRelease(
            "Metadata Present",
            "Metadata Present",
            1999,
            posterFile: "tmdb-100-w500.jpg",
            posterProvider: "tmdb",
            posterProviderId: "100",
            tmdbId: 100,
            extProvider: "tmdb",
            extOverview: "already present",
            extUpdatedAtTs: existingTs);

        ctx.WriteLegacyPoster("tmdb-100-w500.jpg", PosterStoreContext.CreateValidImageBytes());

        using (var db = ctx.Db.Open()) db.Execute("UPDATE releases SET ext_snapshot_version=1,ext_provider_id='100' WHERE id=@id", new { id = releaseId });
        var result = await ctx.Posters.FetchPosterAsync(releaseId, CancellationToken.None, logSingle: false, skipIfExists: true);

        Assert.True(result.Ok);
        var release = ctx.Releases.GetForPoster(releaseId);
        Assert.NotNull(release);
        Assert.Equal(existingTs, release!.ExtUpdatedAtTs);
        Assert.Equal("already present", release.ExtOverview);
        Assert.Equal(0, ctx.TmdbHandler.MovieDetailsCalls);
    }

    [Fact]
    public async Task FetchPosterAsync_SkipIfExists_WithoutTmdbId_DoesNotRefreshMetadata()
    {
        using var ctx = new PosterStoreContext(ImagePayloadMode.ValidImage);
        var releaseId = ctx.CreateRelease(
            "No Tmdb",
            "No Tmdb",
            1999,
            posterFile: "tmdb-100-w500.jpg",
            posterProvider: "tmdb",
            posterProviderId: "100",
            tmdbId: null);

        ctx.WriteLegacyPoster("tmdb-100-w500.jpg", PosterStoreContext.CreateValidImageBytes());

        var result = await ctx.Posters.FetchPosterAsync(releaseId, CancellationToken.None, logSingle: false, skipIfExists: true);

        Assert.False(result.Ok);
        Assert.Equal(409, result.StatusCode);
        Assert.Null(ctx.Releases.GetForPoster(releaseId)!.TmdbId);
        var release = ctx.Releases.GetForPoster(releaseId);
        Assert.NotNull(release);
        Assert.Null(release!.ExtUpdatedAtTs);
        Assert.Equal(0, ctx.TmdbHandler.MovieDetailsCalls);
        Assert.True(File.Exists(Path.Combine(ctx.PostersDir, "tmdb-100-w500.jpg")));
    }

    private enum ImagePayloadMode
    {
        ValidImage,
        InvalidImage
    }

    private sealed class PosterStoreContext : IDisposable
    {
        private readonly TestWorkspace _workspace;
        private readonly TestWebHostEnvironment _env;

        public PosterStoreContext(ImagePayloadMode imageMode)
        {
            _workspace = new TestWorkspace();
            _env = new TestWebHostEnvironment(_workspace.RootDir);

            var options = OptionsFactory.Create(new AppOptions
            {
                DataDir = _workspace.DataDir,
                DbFileName = "feedarr.db"
            });

            Db = new Db(options);
            new MigrationsRunner(Db, new ListLogger<MigrationsRunner>()).Run();

            var protection = new PassthroughProtectionService();
            var settings = new SettingsRepository(Db, protection, new ListLogger<SettingsRepository>());
            var stats = new ProviderStatsService(new StatsRepository(Db, new MemoryCache(new MemoryCacheOptions())));
            var registry = new ExternalProviderRegistry();
            var instances = new ExternalProviderInstanceRepository(
                Db,
                settings,
                protection,
                registry,
                new ListLogger<ExternalProviderInstanceRepository>());

            instances.Create(new ExternalProviderCreateDto
            {
                ProviderKey = ExternalProviderKeys.Tmdb,
                Enabled = true,
                Auth = new Dictionary<string, string?> { ["apiKey"] = "tmdb-key" }
            });

            var activeResolver = new ActiveExternalProviderConfigResolver(
                instances,
                registry,
                new ListLogger<ActiveExternalProviderConfigResolver>());

            Releases = new ReleaseRepository(Db, new TitleParser(), new UnifiedCategoryResolver());
            ThumbLogger = new ListLogger<PosterThumbService>();
            TmdbHandler = new TmdbStoreHandler(imageMode);

            Posters = new PosterFetchService(
                Releases,
                new ActivityRepository(Db, new BadgeSignal()),
                new TmdbClient(new HttpClient(TmdbHandler), settings, stats, activeResolver),
                new Feedarr.Api.Services.Fanart.FanartClient(new HttpClient(TmdbHandler), stats, activeResolver, settings),
                null!,
                null!,
                null!,
                null!,
                null!,
                null!,
                null!,
                null!,
                null!,
                options,
                _env,
                new PosterMatchingOrchestrator(
                    new VideoMatchingStrategy(),
                    new GameMatchingStrategy(),
                    new AnimeMatchingStrategy(),
                    new AudioMatchingStrategy(),
                    new GenericMatchingStrategy()),
                activeResolver,
                new ListLogger<PosterFetchService>(),
                new PosterThumbService(ThumbLogger));

            using var conn = Db.Open();
            var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            conn.Execute(
                """
                INSERT INTO sources(name, enabled, torznab_url, api_key, auth_mode, created_at_ts, updated_at_ts)
                VALUES('test', 1, 'http://localhost:9117/api', 'key', 'query', @ts, @ts);
                """,
                new { ts });
            SourceId = conn.ExecuteScalar<long>("SELECT id FROM sources LIMIT 1;");
        }

        public Db Db { get; }
        public ReleaseRepository Releases { get; }
        public PosterFetchService Posters { get; }
        public ListLogger<PosterThumbService> ThumbLogger { get; }
        public TmdbStoreHandler TmdbHandler { get; }
        public long SourceId { get; }
        public string PostersDir => Posters.PostersDirPath;
        public string StoreDir => Posters.PosterStoreDirPath;

        public long CreateRelease(
            string title,
            string titleClean,
            int? year,
            string? posterFile = null,
            string? posterProvider = null,
            string? posterProviderId = null,
            int? tmdbId = null,
            string? extProvider = null,
            string? extOverview = null,
            long? extUpdatedAtTs = null)
        {
            using var conn = Db.Open();
            var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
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
                  poster_file,
                  poster_provider,
                  poster_provider_id,
                  ext_provider,
                  ext_overview,
                  ext_updated_at_ts
                )
                VALUES(
                  @sourceId,
                  @guid,
                  @title,
                  @ts,
                  @ts,
                  @titleClean,
                  @year,
                  'Film',
                  'movie',
                  @tmdbId,
                  @posterFile,
                  @posterProvider,
                  @posterProviderId,
                  @extProvider,
                  @extOverview,
                  @extUpdatedAtTs
                );
                SELECT last_insert_rowid();
                """,
                new
                {
                    sourceId = SourceId,
                    guid = Guid.NewGuid().ToString("N"),
                    title,
                    ts,
                    titleClean,
                    year,
                    tmdbId,
                    posterFile,
                    posterProvider,
                    posterProviderId,
                    extProvider,
                    extOverview,
                    extUpdatedAtTs
                });
        }

        public long CreateAutomaticMovie(string title, int? year)
        {
            var guid = Guid.NewGuid().ToString("N");
            var raw = $"{title}{(year.HasValue ? $".{year.Value}" : "")}.1080p.BluRay.x264-TEST";
            Releases.UpsertMany(SourceId, "TEST", [new Feedarr.Api.Services.Torznab.TorznabItem
            {
                Guid = guid, Title = raw, CategoryId = 2000, CategoryIds = [2000]
            }], categoryMap: new() { [2000] = ("films", "Films") });
            using var conn = Db.Open();
            return conn.ExecuteScalar<long>("SELECT id FROM releases WHERE source_id=@sourceId AND guid=@guid", new { sourceId = SourceId, guid });
        }

        public void SeedPosterMatch(
            string mediaType,
            string titleClean,
            int? year,
            string posterFile,
            int? tmdbId,
            string matchSource,
            string? posterProvider,
            string? posterProviderId)
        {
            var normalizedTitle = TitleNormalizer.NormalizeTitle(titleClean);
            var fingerprint = PosterMatchCacheService.BuildFingerprint(
                new PosterTitleKey(mediaType, normalizedTitle, year, null, null));
            var idsJson = PosterMatchCacheService.SerializeIds(new PosterMatchIds(tmdbId, null, null, null, null));
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            var cache = new PosterMatchCacheService(Db);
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
                posterSize: "w500",
                createdTs: now,
                lastSeenTs: now,
                lastAttemptTs: null,
                lastError: null));
        }

        public void WriteLegacyPoster(string fileName, byte[] bytes)
        {
            Directory.CreateDirectory(PostersDir);
            File.WriteAllBytes(Path.Combine(PostersDir, fileName), bytes);
        }

        public static byte[] CreateValidImageBytes()
        {
            using var bitmap = new SKBitmap(600, 900);
            bitmap.Erase(new SKColor(220, 20, 60));
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
            return data.ToArray();
        }

        public void Dispose()
        {
            _workspace.Dispose();
        }
    }

    private sealed class TmdbStoreHandler : HttpMessageHandler
    {
        private readonly ImagePayloadMode _imageMode;
        public int MovieDetailsCalls { get; private set; }
        public int MovieSearchCalls { get; private set; }
        public int MovieCreditsCalls { get; private set; }

        public TmdbStoreHandler(ImagePayloadMode imageMode)
        {
            _imageMode = imageMode;
        }

        public string? MovieSearchJson { get; set; }
        public string? TvSearchJson { get; set; }
        public Func<Task>? BeforeMovieDetails { get; set; }
        public Func<Task>? BeforeMovieSearch { get; set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.Contains("/search/movie") && BeforeMovieSearch is { } callback)
            {
                BeforeMovieSearch = null;
                await callback();
            }
            if (request.RequestUri!.AbsolutePath == "/3/movie/100" && BeforeMovieDetails is { } detailsCallback)
            {
                BeforeMovieDetails = null;
                await detailsCallback();
            }
            return await SendCoreAsync(request, cancellationToken);
        }
        private Task<HttpResponseMessage> SendCoreAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? new Uri("https://api.themoviedb.org/3/");
            var path = uri.AbsolutePath.ToLowerInvariant();

            if (path.Contains("/search/movie"))
            {
                MovieSearchCalls++;
                if (MovieSearchJson is not null) return Task.FromResult(SearchResponse(MovieSearchJson));
                return Task.FromResult(SearchResponse(
                    "{\"results\":[{\"id\":100,\"title\":\"The Matrix\",\"original_title\":\"The Matrix\",\"poster_path\":\"/tmdb/matrix-search.jpg\",\"release_date\":\"1999-03-31\",\"original_language\":\"en\"}]}"));
            }

            if (path.Contains("/search/tv"))
                return Task.FromResult(SearchResponse(TvSearchJson ?? "{\"results\":[]}"));

            var match = System.Text.RegularExpressions.Regex.Match(path, @"/movie/(?<id>\d+)(?:/|$)");
            var movieId = match.Success ? int.Parse(match.Groups["id"].Value) : 0;
            if (movieId > 0 && path.EndsWith("/alternative_titles"))
                return Task.FromResult(JsonResponse("{\"id\":" + movieId + ",\"titles\":[]}"));
            if (movieId > 0 && path.EndsWith("/images"))
            {
                return Task.FromResult(JsonResponse(
                    "{\"id\":" + movieId + ",\"posters\":[{\"file_path\":\"/tmdb/matrix-pref.jpg\",\"iso_639_1\":\"en\",\"vote_average\":8,\"vote_count\":100,\"width\":1000,\"height\":1500}],\"backdrops\":[]}"));
            }

            if (movieId > 0 && path.EndsWith("/credits"))
            {
                MovieCreditsCalls++;
                return Task.FromResult(JsonResponse("{\"id\":" + movieId + ",\"cast\":[],\"crew\":[]}"));
            }

            if (movieId > 0)
            {
                MovieDetailsCalls++;
                var releaseDate = MovieSearchJson is null ? "1999-03-31" : JsonNode.Parse(MovieSearchJson)!["results"]!.AsArray()
                    .FirstOrDefault(row => row?["id"]?.GetValue<int>() == 100)?["release_date"]?.GetValue<string>() ?? "1999-03-31";
                return Task.FromResult(JsonResponse(System.Text.Json.JsonSerializer.Serialize(new
                {
                    id = movieId, title = "The Matrix", release_date = releaseDate, overview = "Mock overview",
                    genres = Array.Empty<object>(), vote_average = 8, vote_count = 100
                })));
            }

            if (uri.Host.Contains("image.tmdb.org", StringComparison.OrdinalIgnoreCase))
            {
                var bytes = _imageMode == ImagePayloadMode.ValidImage
                    ? PosterStoreContext.CreateValidImageBytes()
                    : Encoding.UTF8.GetBytes("not-an-image");

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(bytes)
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage SearchResponse(string json)
        {
            var response = JsonNode.Parse(json)!.AsObject();
            var count = response["results"]!.AsArray().Count;
            response["page"] ??= 1;
            response["total_pages"] ??= count == 0 ? 0 : 1;
            response["total_results"] ??= count;
            return JsonResponse(response.ToJsonString());
        }

        private static HttpResponseMessage JsonResponse(string json)
            => new(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull
            => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add(new LogEntry(logLevel, formatter(state, exception), exception));
        }
    }

    private sealed record LogEntry(LogLevel Level, string Message, Exception? Exception);

    private sealed class NullScope : IDisposable
    {
        public static readonly NullScope Instance = new();

        public void Dispose()
        {
        }
    }

    private sealed class PassthroughProtectionService : IApiKeyProtectionService
    {
        public string Protect(string plainText) => plainText;
        public string Unprotect(string protectedText) => protectedText;
        public bool TryUnprotect(string protectedText, out string? plainText) { plainText = protectedText; return true; }
        public bool IsProtected(string value) => false;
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

    private sealed class TestWorkspace : IDisposable
    {
        public TestWorkspace()
        {
            RootDir = Path.Combine(Path.GetTempPath(), "feedarr-store-tests", Guid.NewGuid().ToString("N"));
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
}
