using Dapper;
using Feedarr.Api.Data;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Options;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Categories;
using Feedarr.Api.Services.ExternalProviders;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Security;
using Feedarr.Api.Services.Titles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Feedarr.Api.Tests;

public sealed partial class RetentionServiceTests
{
    // -------------------------------------------------------------------------
    // Fix 3: single GetPosterFilesForReleaseIds call for both deletion passes
    // -------------------------------------------------------------------------

    [Fact]
    public void ApplyRetention_WithBothPerCatAndGlobalLimits_CollectsAllPosterFiles()
    {
        using var context = new RetentionTestContext();

        // 4 Film releases (ts 400–700) — perCat applies to Film
        context.CreateRelease("f-400", 400, "poster-f400.jpg");
        context.CreateRelease("f-500", 500, "poster-f500.jpg");
        context.CreateRelease("f-600", 600, "poster-f600.jpg");
        context.CreateRelease("f-700", 700, "poster-f700.jpg");

        // 3 "Other" releases (ts 100–300) — NOT in RetentionUnifiedCategories
        context.CreateReleaseWithCategory("o-100", 100, "poster-o100.jpg", "Other");
        context.CreateReleaseWithCategory("o-200", 200, "poster-o200.jpg", "Other");
        context.CreateReleaseWithCategory("o-300", 300, "poster-o300.jpg", "Other");

        // perCatLimit=2: keep Film 600,700; delete Film 400,500 → purgedPerCat=2
        // globalLimit=4: keep top-4 (700,600,500,400); delete Other 100,200,300 → purgedGlobal=3
        // allCandidates collected BEFORE any deletion → poster files = 5 (all deleted releases)
        var (result, _, failedDeletes) = context.Service.ApplyRetention(
            context.SourceId, perCatLimit: 2, globalLimit: 4);

        Assert.Equal(2, result.PurgedByPerCategory);
        Assert.Equal(3, result.PurgedByGlobal);
        Assert.Equal(2, result.TotalAfter);
        Assert.Equal(5, result.PosterFiles.Count);
        Assert.Equal(0, failedDeletes);
    }

    [Fact]
    public void ApplyRetention_WhenDeleteThrows_KeepsFileAndCountsFailedDelete()
    {
        using var context = new RetentionTestContext(new ThrowingPosterFileStore());
        context.CreateRelease("newer-guid", 200, "newer.jpg");
        var purgedId = context.CreateRelease("older-guid", 100, "tmdb-123-w500.jpg");
        var lockedPath = AddHistoryFile(context, "tmdb-123-w500.jpg");

        var (result, postersPurged, failedDeletes) = context.Service.ApplyRetention(context.SourceId, perCatLimit: 1, globalLimit: 0);

        Assert.Single(result.DeletedReleaseIds, purgedId);
        Assert.Equal(0, postersPurged);
        Assert.Equal(1, failedDeletes);
        Assert.True(File.Exists(lockedPath));
    }

    [Fact]
    public void ApplyRetention_WhenPosterFileIsMissing_DoesNotCountPhysicalDeletion()
    {
        using var context = new RetentionTestContext();
        var purgedId = context.CreateRelease("older-guid", 100, "missing.jpg");
        context.CreateRelease("newer-guid", 200, "newer.jpg");

        var (result, postersPurged, failedDeletes) = context.Service.ApplyRetention(context.SourceId, perCatLimit: 1, globalLimit: 0);

        Assert.Single(result.DeletedReleaseIds, purgedId);
        Assert.Equal(0, postersPurged);
        Assert.Equal(0, failedDeletes);
        Assert.Equal(0, context.Releases.GetPosterReferenceCount("missing.jpg"));
    }

    [Fact]
    public void ApplyRetention_UsesTheSameGraceAndOwnershipRulesAsMaintenance()
    {
        using var c = new RetentionTestContext();
        const string recentName = "tmdb-123-w500.jpg";
        const string manualName = "tmdb-124-manual.jpg";
        const string ownedName = "tmdb-125-w500.jpg";
        var recent = AddHistoryFile(c, recentName, recent: true);
        var manual = AddHistoryFile(c, manualName);
        var owned = AddHistoryFile(c, ownedName);
        c.CreateRelease("recent poster", 100, recentName);
        c.CreateRelease("manual poster", 110, manualName);
        c.CreateRelease("other owner", 120, ownedName);
        c.CreateRelease("newest", 200, ownedName);

        var (result, deleted, failures) = c.Service.ApplyRetention(c.SourceId, 1, 0);
        Assert.Equal(3, result.DeletedReleaseIds.Count);
        Assert.Equal(0, deleted);
        Assert.Equal(0, failures);
        Assert.All(new[] { recent, manual, owned }, file => Assert.True(File.Exists(file)));
    }

    [Fact]
    public void ApplyRetention_WhenStoreDirBecomesOrphan_DeletesStoreDirectory()
    {
        using var context = new RetentionTestContext();
        var storeDir = "tmdb-999";
        var oldId = context.CreateRelease("older-guid", 100, "older.jpg", storeDir: storeDir);
        context.CreateRelease("newer-guid", 200, "newer.jpg");
        context.AddStoreRef(oldId, storeDir);
        var storePath = context.CreateStoreDirectory(storeDir);

        var (result, _, failedDeletes) = context.Service.ApplyRetention(context.SourceId, perCatLimit: 1, globalLimit: 0);

        Assert.Single(result.DeletedReleaseIds, oldId);
        Assert.Equal(0, failedDeletes);
        Assert.False(Directory.Exists(storePath));

        using var conn = context.Db.Open();
        var refs = conn.ExecuteScalar<int>(
            "SELECT COUNT(1) FROM poster_store_refs WHERE release_id = @releaseId;",
            new { releaseId = oldId });
        Assert.Equal(0, refs);
    }

    // -------------------------------------------------------------------------
    // SavePosterWithStore: displaced storeDir return value
    // -------------------------------------------------------------------------

    [Fact]
    public void SavePosterWithStore_WhenStoreDirChanges_ReturnsDisplacedDir()
    {
        using var context = new RetentionTestContext();
        var id = context.CreateRelease("guid", 100, "poster.jpg", storeDir: "tmdb-100");
        context.AddStoreRef(id, "tmdb-100");

        var displaced = context.Releases.SavePosterWithStore(
            id, null, null, "poster.jpg", "tmdb:200", "tmdb-200");

        Assert.Equal("tmdb-100", displaced);
    }

    [Fact]
    public void SavePosterWithStore_WhenStoreDirUnchanged_ReturnsNull()
    {
        using var context = new RetentionTestContext();
        var id = context.CreateRelease("guid", 100, "poster.jpg", storeDir: "tmdb-100");
        context.AddStoreRef(id, "tmdb-100");

        var displaced = context.Releases.SavePosterWithStore(
            id, null, null, "poster.jpg", "tmdb:100", "tmdb-100");

        Assert.Null(displaced);
    }

    [Fact]
    public void SavePosterWithStore_WhenNoPreviousStoreDir_ReturnsNull()
    {
        using var context = new RetentionTestContext();
        var id = context.CreateRelease("guid", 100, "poster.jpg", storeDir: null);

        var displaced = context.Releases.SavePosterWithStore(
            id, null, null, "poster.jpg", "tmdb:100", "tmdb-100");

        Assert.Null(displaced);
    }

    // -------------------------------------------------------------------------
    // RetentionService: store sweep belongs to autonomous/manual maintenance
    // -------------------------------------------------------------------------

    [Fact]
    public void ApplyRetention_DoesNotRunAutonomousStoreSweep()
    {
        using var context = new RetentionTestContext();

        // Active release — will not be deleted by retention
        context.CreateRelease("active", 200, "active.jpg");

        // Orphaned store dir on disk with no DB reference (simulates a displaced dir
        // from a poster update that was never cleaned up)
        var orphanPath = context.CreateStoreDirectory("tmdb-orphan");

        // Synchronization keeps targeted cleanup but never launches a full store sweep.
        var (result, _, failedDeletes) = context.Service.ApplyRetention(
            context.SourceId, perCatLimit: 0, globalLimit: 0);

        Assert.Empty(result.DeletedReleaseIds);
        Assert.Equal(0, failedDeletes);
        Assert.True(Directory.Exists(orphanPath));
        var sweep = context.Service.CleanupProgressiveStores();
        Assert.Equal(1, sweep.StoresDeleted);
        Assert.False(Directory.Exists(orphanPath));
    }

    private sealed class RetentionTestContext : IDisposable
    {
        private readonly TestWorkspace _workspace;
        private readonly TestWebHostEnvironment _environment;
        private readonly Microsoft.Extensions.Options.IOptions<AppOptions> _options;

        public RetentionTestContext(IPosterFileStore? fileStore = null, IPosterThumbQueue? thumbQueue = null, Feedarr.Api.Services.Backup.BackupExecutionCoordinator? coordinator = null)
        {
            _workspace = new TestWorkspace();
            _environment = new TestWebHostEnvironment(_workspace.RootDir);
            _options = OptionsFactory.Create(new AppOptions
            {
                DataDir = _workspace.DataDir,
                DbFileName = "feedarr.db"
            });

            Db = new Db(_options);
            new MigrationsRunner(Db, NullLogger<MigrationsRunner>.Instance).Run();

            Releases = new ReleaseRepository(Db, new TitleParser(), new UnifiedCategoryResolver());
            Activity = new ActivityRepository(Db, new BadgeSignal());

            var protection = new PassthroughProtectionService();
            var settings = Settings = new SettingsRepository(Db, protection, NullLogger<SettingsRepository>.Instance);
            var registry = new ExternalProviderRegistry();
            var instances = new ExternalProviderInstanceRepository(
                Db,
                settings,
                protection,
                registry,
                NullLogger<ExternalProviderInstanceRepository>.Instance);
            var resolver = new ActiveExternalProviderConfigResolver(
                instances,
                registry,
                NullLogger<ActiveExternalProviderConfigResolver>.Instance);

            Posters = new PosterFetchService(
                Releases,
                Activity,
                null!,
                null!,
                null!,
                null!,
                null!,
                null!,
                null!,
                null!,
                null!,
                null!,
                null!,
                _options,
                _environment,
                new PosterMatchingOrchestrator(
                    new VideoMatchingStrategy(),
                    new GameMatchingStrategy(),
                    new AnimeMatchingStrategy(),
                    new AudioMatchingStrategy(),
                    new GenericMatchingStrategy()),
                resolver,
                NullLogger<PosterFetchService>.Instance, thumbQueue: thumbQueue, fileStore: fileStore);

            Coordinator = coordinator ?? new Feedarr.Api.Services.Backup.BackupExecutionCoordinator();
            Service = new RetentionService(Releases, Posters, fileStore ?? new PosterFileStore(), NullLogger<RetentionService>.Instance, Coordinator, Settings);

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
        public ActivityRepository Activity { get; }
        public PosterFetchService Posters { get; }
        public RetentionService Service { get; }
        public SettingsRepository Settings { get; }
        public MaintenanceLockService MaintenanceLock { get; } = new();
        public Feedarr.Api.Services.Backup.BackupExecutionCoordinator Coordinator { get; }
        public long SourceId { get; }

        public long CreateRelease(string guid, long publishedAtTs, string posterFile, string? storeDir = null)
        {
            using var conn = Db.Open();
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
                  poster_file,
                  poster_store_dir,
                  poster_updated_at_ts
                )
                VALUES(
                  @sourceId,
                  @guid,
                  @guid,
                  @publishedAtTs,
                  @publishedAtTs,
                  @guid,
                  2024,
                  'Film',
                  'movie',
                  @posterFile,
                  @storeDir,
                  @publishedAtTs
                );
                SELECT last_insert_rowid();
                """,
                new { sourceId = SourceId, guid, publishedAtTs, posterFile, storeDir });
        }

        public long CreateReleaseWithCategory(string guid, long publishedAtTs, string posterFile, string unifiedCategory, string? storeDir = null)
        {
            using var conn = Db.Open();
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
                  poster_file,
                  poster_store_dir,
                  poster_updated_at_ts
                )
                VALUES(
                  @sourceId,
                  @guid,
                  @guid,
                  @publishedAtTs,
                  @publishedAtTs,
                  @guid,
                  2024,
                  @unifiedCategory,
                  'movie',
                  @posterFile,
                  @storeDir,
                  @publishedAtTs
                );
                SELECT last_insert_rowid();
                """,
                new { sourceId = SourceId, guid, publishedAtTs, posterFile, unifiedCategory, storeDir });
        }

        public void AddStoreRef(long releaseId, string storeDir)
        {
            using var conn = Db.Open();
            var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            conn.Execute(
                """
                INSERT OR IGNORE INTO poster_store_refs(store_dir, release_id, created_at_ts)
                VALUES(@storeDir, @releaseId, @ts);
                """,
                new { storeDir, releaseId, ts });
        }

        public string CreateStoreDirectory(string storeDir)
        {
            var path = Path.Combine(Posters.PosterStoreDirPath, storeDir);
            Directory.CreateDirectory(path);
            File.WriteAllBytes(Path.Combine(path, "original.jpg"), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(path, "w500.webp"), [4, 5, 6]);
            return path;
        }

        public string CreatePosterFile(string fileName)
        {
            Directory.CreateDirectory(Posters.PostersDirPath);
            var path = Path.Combine(Posters.PostersDirPath, fileName);
            File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });
            return path;
        }

        public Feedarr.Api.Controllers.MaintenanceController CreateMaintenanceController() => new(
            Db, Releases, Activity, null!, Posters, null!, null!, null!, null!, null!,
            _options, _environment, MaintenanceLock,
            NullLogger<Feedarr.Api.Controllers.MaintenanceController>.Instance);

        public void Dispose()
        {
            _workspace.Dispose();
        }
    }

    private sealed class PassthroughProtectionService : IApiKeyProtectionService
    {
        public string Protect(string plainText) => plainText;
        public string Unprotect(string protectedText) => protectedText;
        public bool TryUnprotect(string protectedText, out string? plainText)
        {
            plainText = protectedText;
            return true;
        }

        public bool IsProtected(string value) => false;
    }

    private sealed class ThrowingPosterFileStore : IPosterFileStore
    {
        public bool Exists(string fullPath) => File.Exists(fullPath);

        public void Delete(string fullPath) => throw new IOException("simulated delete failure");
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
}
