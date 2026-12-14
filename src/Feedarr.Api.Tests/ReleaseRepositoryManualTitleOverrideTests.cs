using Dapper;
using Feedarr.Api.Data;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Options;
using Feedarr.Api.Services.Categories;
using Feedarr.Api.Services.Titles;
using Feedarr.Api.Services.Torznab;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Feedarr.Api.Tests;

public sealed class ReleaseRepositoryManualTitleOverrideTests
{
    [Fact]
    public void UpsertMany_DoesNotOverwriteManualRename()
    {
        using var workspace = new TestWorkspace();
        var db = CreateDb(workspace);
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();

        long sourceId;
        using (var conn = db.Open())
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            conn.Execute(
                """
                INSERT INTO sources(name, enabled, torznab_url, api_key, auth_mode, created_at_ts, updated_at_ts)
                VALUES(@name, 1, @url, @apiKey, 'query', @ts, @ts);
                """,
                new
                {
                    name = "Test Source",
                    url = "http://localhost:9117/torznab",
                    apiKey = "secret",
                    ts = now
                });
            sourceId = conn.ExecuteScalar<long>("SELECT id FROM sources LIMIT 1;");
        }

        var repository = new ReleaseRepository(db, new TitleParser(), new UnifiedCategoryResolver());
        var originalTitle = "Goldorak (2013) iNTEGRALE REEDITION MULTi VFF 1080p DVDRip AC3 2.0 x264-GuS2SuG";
        var item = new TorznabItem
        {
            Guid = "guid-goldorak-1",
            Title = originalTitle,
            CategoryId = 2000,
            CategoryIds = new List<int> { 2000 }
        };

        repository.UpsertMany(sourceId, "TEST", new[] { item });

        long releaseId;
        using (var conn = db.Open())
        {
            releaseId = conn.ExecuteScalar<long>(
                "SELECT id FROM releases WHERE source_id = @sourceId AND guid = @guid;",
                new { sourceId, guid = item.Guid });
        }

        repository.RenameAndRebindEntity(releaseId, "Goldorak");
        repository.UpsertMany(sourceId, "TEST", new[] { item });

        using (var conn = db.Open())
        {
            var row = conn.QuerySingle<(string title, string titleClean, int titleManualOverride)>(
                """
                SELECT
                  title as title,
                  title_clean as titleClean,
                  title_manual_override as titleManualOverride
                FROM releases
                WHERE id = @id;
                """,
                new { id = releaseId });

            Assert.Equal("Goldorak", row.title);
            Assert.Equal("Goldorak", row.titleClean);
            Assert.Equal(1, row.titleManualOverride);
        }
    }

    [Fact]
    public void ReparseAllTitles_PreservesManualAndBoundTitles_AndSkipsUnchangedRows()
    {
        using var workspace = new TestWorkspace();
        var db = CreateDb(workspace);
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        using var conn = db.Open();
        var sourceId = conn.ExecuteScalar<long>(
            """
            INSERT INTO sources(name, enabled, torznab_url, api_key, auth_mode, created_at_ts, updated_at_ts)
            VALUES('Test Source', 1, 'http://localhost:9117/torznab', 'test', 'query', 1, 1)
            RETURNING id;
            """);
        var repository = new ReleaseRepository(db, new TitleParser(), new UnifiedCategoryResolver());
        repository.UpsertMany(sourceId, "TEST",
        [
            new() { Guid = "manual", Title = "Alien.1979.1080p.BluRay.x264-GRP", CategoryId = 2000, CategoryIds = [2000] },
            new() { Guid = "bound", Title = "Aliens.1986.1080p.BluRay.x264-GRP", CategoryId = 2000, CategoryIds = [2000] },
            new() { Guid = "unbound", Title = "Arrival.2016.1080p.BluRay.x264-GRP", CategoryId = 2000, CategoryIds = [2000] }
        ]);
        conn.Execute(
            """
            UPDATE releases SET title_manual_override = 1, title_clean = 'Manual title' WHERE guid = 'manual';
            UPDATE releases SET title_clean = 'Bound title', resolution = NULL, matching_v3_proof = 'test-proof'
            WHERE guid = 'bound' AND entity_id IS NOT NULL;
            UPDATE releases SET entity_id = NULL, title_clean = 'Old title' WHERE guid = 'unbound';
            """);

        Assert.Equal(2, repository.ReparseAllTitles());
        Assert.Equal(0, repository.ReparseAllTitles());
        Assert.Equal("Manual title", conn.ExecuteScalar<string>("SELECT title_clean FROM releases WHERE guid = 'manual'"));
        Assert.Equal("Bound title", conn.ExecuteScalar<string>("SELECT title_clean FROM releases WHERE guid = 'bound'"));
        Assert.Equal("1080p", conn.ExecuteScalar<string>("SELECT resolution FROM releases WHERE guid = 'bound'"));
        Assert.Equal("test-proof", conn.ExecuteScalar<string>("SELECT matching_v3_proof FROM releases WHERE guid = 'bound'"));
        Assert.Equal("Arrival", conn.ExecuteScalar<string>("SELECT title_clean FROM releases WHERE guid = 'unbound'"));
    }

    [Fact]
    public void ReparseAllTitles_ReconcilesCataloguedTitleWithoutChangingSharedIdentity()
    {
        using var workspace = new TestWorkspace();
        var db = CreateDb(workspace);
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        using var conn = db.Open();
        var sourceId = conn.ExecuteScalar<long>(
            """
            INSERT INTO sources(name, enabled, torznab_url, api_key, auth_mode, created_at_ts, updated_at_ts)
            VALUES('Test Source', 1, 'http://localhost:9117/torznab', 'test', 'query', 1, 1)
            RETURNING id;
            """);
        var repository = new ReleaseRepository(db, new TitleParser(), new UnifiedCategoryResolver());
        repository.UpsertMany(sourceId, "TEST",
        [
            new() { Guid = "compatible", Title = "Arrival.2016.1080p.BluRay.x264-GRP", CategoryId = 2000, CategoryIds = [2000] },
            new() { Guid = "sibling", Title = "Arrival.2016.2160p.BluRay.x265-GRP", CategoryId = 2000, CategoryIds = [2000] },
            new() { Guid = "conflict", Title = "Alien.1979.1080p.BluRay.x264-GRP", CategoryId = 2000, CategoryIds = [2000] },
            new() { Guid = "proof", Title = "Aliens.1986.1080p.BluRay.x264-GRP", CategoryId = 2000, CategoryIds = [2000] },
            new() { Guid = "unidentified", Title = "Guerre.Et.Paix.1966.ISO.FULLBD50.BD1.BD2.MULTi.FR-RU.TrueHD.5.1.TrueHD.2.0", CategoryId = 2000, CategoryIds = [2000] }
        ]);
        conn.Execute(
            """
            UPDATE media_entities SET ext_title=title_clean, ext_provider='tmdb', tmdb_media_type='movie',
                ext_provider_id=CAST(id AS TEXT), ext_release_date=printf('%04d-01-01',year), poster_file='existing.jpg' WHERE title_clean<>'Guerre Et Paix';
            UPDATE media_entities SET ext_release_date='1999-01-01' WHERE title_clean='Alien';
            UPDATE releases SET title_clean=title_clean || ' old', year=NULL WHERE guid IN ('compatible','conflict','proof');
            UPDATE media_entities SET title_clean='Guerre Et Paix ISO', year=NULL
                WHERE id=(SELECT entity_id FROM releases WHERE guid='unidentified');
            UPDATE releases SET title_clean='Guerre Et Paix ISO', year=NULL WHERE guid='unidentified';
            UPDATE releases SET matching_v3_proof='existing-receipt' WHERE guid='proof';
            """);
        var entity = conn.ExecuteScalar<long>("SELECT entity_id FROM releases WHERE guid='compatible'");
        Assert.Equal(entity, conn.ExecuteScalar<long>("SELECT entity_id FROM releases WHERE guid='sibling'"));

        var unidentified = conn.ExecuteScalar<long>("SELECT entity_id FROM releases WHERE guid='unidentified'");
        Assert.Equal(2, repository.ReparseAllTitles());
        Assert.Equal(unidentified, conn.ExecuteScalar<long>("SELECT entity_id FROM releases WHERE guid='unidentified'"));
        Assert.Equal("Guerre Et Paix", conn.ExecuteScalar<string>("SELECT title_clean FROM media_entities WHERE id=@unidentified", new { unidentified }));
        Assert.Equal(1966, conn.ExecuteScalar<int>("SELECT year FROM releases WHERE guid='unidentified'"));
        Assert.Equal(0, repository.ReparseAllTitles());
        Assert.Equal("Arrival", conn.ExecuteScalar<string>("SELECT title_clean FROM releases WHERE guid='compatible'"));
        Assert.Equal(2016, conn.ExecuteScalar<int>("SELECT year FROM releases WHERE guid='compatible'"));
        Assert.Equal(entity, conn.ExecuteScalar<long>("SELECT entity_id FROM releases WHERE guid='compatible'"));
        Assert.Equal("existing.jpg", conn.ExecuteScalar<string>("SELECT poster_file FROM media_entities WHERE id=@entity", new { entity }));
        Assert.Equal("Alien old", conn.ExecuteScalar<string>("SELECT title_clean FROM releases WHERE guid='conflict'"));
        Assert.Equal("Aliens old", conn.ExecuteScalar<string>("SELECT title_clean FROM releases WHERE guid='proof'"));
        Assert.Equal("existing-receipt", conn.ExecuteScalar<string>("SELECT matching_v3_proof FROM releases WHERE guid='proof'"));
    }

    private static Db CreateDb(TestWorkspace workspace)
    {
        var options = OptionsFactory.Create(new AppOptions
        {
            DataDir = workspace.DataDir,
            DbFileName = "feedarr.db"
        });
        return new Db(options);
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
