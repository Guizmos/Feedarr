using Dapper;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Posters;

namespace Feedarr.Api.Tests;

public sealed partial class RetentionServiceTests
{
    private static (long Id, string File, string Store, string Directory) DerivedResource(
        RetentionTestContext c, string origin = "automatic", int ageDays = 100, int tmdbId = 100)
    {
        var file = $"tmdb-movie-{tmdbId}-v2-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.jpg";
        var store = $"tmdb-movie-{tmdbId}";
        var id = AddHistoryEntity(c, tmdbId == 100 ? "The Matrix" : $"The Matrix {tmdbId}", file, origin);
        var bytes = PosterTestImage.Create();
        c.CreatePosterFile(file);
        File.WriteAllBytes(Path.Combine(c.Posters.PostersDirPath, file), bytes);
        var directory = c.CreateStoreDirectory(store);
        File.WriteAllBytes(Path.Combine(directory, "original.jpg"), bytes);
        var old = DateTimeOffset.UtcNow.AddDays(-ageDays);
        File.SetLastWriteTimeUtc(Path.Combine(c.Posters.PostersDirPath, file), old.UtcDateTime);
        foreach (var path in Directory.EnumerateFiles(directory)) File.SetLastWriteTimeUtc(path, old.UtcDateTime);
        using var conn = c.Db.Open();
        conn.Execute("""
            UPDATE media_entities SET year=1999,tmdb_id=@tmdbId,tmdb_media_type='movie',ext_provider='tmdb',ext_provider_id=CAST(@tmdbId AS TEXT),
              ext_snapshot_version=1,ext_title='The Matrix',ext_release_date='1999-03-31',ext_overview='Keep overview',ext_cast='Keep cast',
              ext_updated_at_ts=@old,created_at_ts=@old,updated_at_ts=@old,orphaned_at_ts=@old,poster_updated_at_ts=@old,
              poster_key='tmdb:movie:'||@tmdbId,poster_store_dir=@store,match_revision='technical-revision' WHERE id=@id;
            INSERT INTO media_entity_arr_status(entity_id,checked_at_ts) VALUES(@id,1);
            """, new { id, store, tmdbId, old = old.ToUnixTimeSeconds() });
        return (id, file, store, directory);
    }

    private static void EnableDerivedEviction(RetentionTestContext c)
    {
        EnableAutomaticPurge(c);
        var settings = c.Settings.GetMaintenance(new());
        settings.AutomaticDerivedStoreEvictionEnabled = true;
        c.Settings.SaveMaintenance(settings);
    }

    private static string EntityProofSnapshot(RetentionTestContext c, long id)
    {
        using var conn = c.Db.Open();
        var data = (IDictionary<string, object>)conn.QuerySingle("SELECT * FROM media_entities WHERE id=@id", new { id });
        data.Remove("poster_store_dir");
        return System.Text.Json.JsonSerializer.Serialize(data);
    }

    [Fact]
    public async Task DerivedEviction_EntityRetentionDoesNotChangeTheThirtyDayStoreCohort()
    {
        using var c = new RetentionTestContext();
        var unlinked = DerivedResource(c, ageDays: 60);
        var arrRetained = DerivedResource(c, ageDays: 60, tmdbId: 101);
        DerivedResource(c, ageDays: 20, tmdbId: 102);
        using (var conn = c.Db.Open())
            conn.Execute("DELETE FROM media_entity_arr_status WHERE entity_id=@Id", new { unlinked.Id });

        c.Settings.SaveMaintenance(new() { HistoricalEntityRetentionDays = 90, OrphanPosterRetentionDays = 1 });
        var worker = MaintenanceWorker(c);
        var longer = await worker.RunCycleAsync();
        Assert.True(longer.DryRun);
        Assert.Equal(0, longer.Cleanup.EntityCandidates);
        Assert.Equal(1, longer.DerivedStoreResourcesExamined);
        Assert.Equal(1, longer.Cleanup.DerivedStoresReconstructible);
        Assert.Equal(1, longer.Cleanup.DerivedStoreClassification["grace_period"]);

        c.Settings.SaveMaintenance(new() { HistoricalEntityRetentionDays = 10, OrphanPosterRetentionDays = 365 });
        var shorter = await worker.RunCycleAsync();
        Assert.Equal(1, shorter.Cleanup.EntityCandidates);
        Assert.Equal(longer.DerivedStoreResourcesExamined, shorter.DerivedStoreResourcesExamined);
        Assert.Equal(longer.Cleanup.DerivedStoresReconstructible, shorter.Cleanup.DerivedStoresReconstructible);
        Assert.Equal(longer.Cleanup.DerivedStoreClassification.OrderBy(row => row.Key),
            shorter.Cleanup.DerivedStoreClassification.OrderBy(row => row.Key));
        Assert.True(Directory.Exists(unlinked.Directory));
        Assert.True(Directory.Exists(arrRetained.Directory));
    }

    [Fact]
    public async Task DerivedEviction_ValidationSharesTheFiveHundredPhysicalCandidateBudget()
    {
        using var c = new RetentionTestContext();
        for (var i = 0; i < 25; i++) DerivedResource(c, tmdbId: 100 + i);
        for (var i = 0; i < 260; i++)
        {
            AddHistoryFile(c, $"aaa-unknown-{i:D4}.jpg");
            c.CreateStoreDirectory($"rawg-{i:D4}");
        }
        var report = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(25, report.DerivedStoreResourcesExamined);
        Assert.Equal(500, report.PhysicalCandidatesExamined);
        Assert.Equal(250, report.Cleanup.PostersScanned);
        Assert.Equal(225, report.Cleanup.StoresScanned);
        Assert.Equal(0, report.Cleanup.DerivedStoresDetached);
    }

    [Fact]
    public async Task DerivedEviction_PreservesEveryProofMetadataAndOriginal_AndIsIdempotent()
    {
        using var c = new RetentionTestContext();
        var resource = DerivedResource(c);
        var proof = EntityProofSnapshot(c, resource.Id);
        var original = File.ReadAllBytes(Path.Combine(c.Posters.PostersDirPath, resource.File));
        EnableDerivedEviction(c);
        var report = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(1, report.Cleanup.DerivedStoresDetached);
        Assert.Equal(1, report.StoresDeleted);
        Assert.False(Directory.Exists(resource.Directory));
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(c.Posters.PostersDirPath, resource.File)));
        Assert.Equal(proof, EntityProofSnapshot(c, resource.Id));
        Assert.Equal(0, report.Cleanup.EntitiesDeleted);
        Assert.Equal(0, (await MaintenanceWorker(c).RunCycleAsync()).Cleanup.DerivedStoresDetached);
    }

    [Fact]
    public async Task DerivedEviction_DefaultSimulationAndSeparateOptInAreNonDestructive()
    {
        using var c = new RetentionTestContext();
        var resource = DerivedResource(c);
        var before = BusinessSnapshot(c);
        var files = HistorySnapshot(c.Posters.PostersDirPath);
        var simulation = await MaintenanceWorker(c).RunCycleAsync();
        Assert.True(simulation.DerivedStoreEvictionDryRun);
        Assert.Equal(1, simulation.Cleanup.DerivedStoreClassification["eligible"]);
        Assert.Equal(before, BusinessSnapshot(c));
        Assert.Equal(files.OrderBy(row => row.Key), HistorySnapshot(c.Posters.PostersDirPath).OrderBy(row => row.Key));
        EnableAutomaticPurge(c); // A3 activation alone must not activate A4 detachment.
        var purgeOnly = await MaintenanceWorker(c).RunCycleAsync();
        Assert.True(purgeOnly.DerivedStoreEvictionDryRun);
        Assert.Equal(0, purgeOnly.Cleanup.DerivedStoresDetached);
        Assert.True(Directory.Exists(resource.Directory));
    }

    [Theory]
    [InlineData("manual")]
    [InlineData("legacy_unknown")]
    public async Task DerivedEviction_PreservesHistoricalProvenanceEvenWithVerifiedSnapshot(string origin)
    {
        using var c = new RetentionTestContext();
        var resource = DerivedResource(c, origin);
        var before = BusinessSnapshot(c);
        EnableDerivedEviction(c);
        Assert.Equal(0, (await MaintenanceWorker(c).RunCycleAsync()).Cleanup.DerivedStoresDetached);
        Assert.Equal(before, BusinessSnapshot(c));
        Assert.True(Directory.Exists(resource.Directory));
    }

    [Theory]
    [InlineData("disabled_source")]
    [InlineData("manual_lock")]
    [InlineData("unknown_payload")]
    [InlineData("recent")]
    [InlineData("unknown_file")]
    [InlineData("different_original")]
    [InlineData("manual_cache")]
    [InlineData("future_dependency")]
    [InlineData("symlink")]
    [InlineData("other_store_owner")]
    public async Task DerivedEviction_ProtectsLiveManualUnknownRecentAndUncorroboratedResources(string protection)
    {
        using var c = new RetentionTestContext();
        var resource = DerivedResource(c, ageDays: protection == "recent" ? 29 : 100);
        using var conn = c.Db.Open();
        switch (protection)
        {
            case "disabled_source":
                var release = c.CreateRelease("disabled owner", 100, resource.File, resource.Store);
                conn.Execute("UPDATE releases SET entity_id=@id WHERE id=@release; UPDATE sources SET enabled=0", new { id = resource.Id, release });
                break;
            case "manual_lock": conn.Execute("UPDATE media_entities SET manual_match_id='100' WHERE id=@id", new { id = resource.Id }); break;
            case "unknown_payload": conn.Execute("ALTER TABLE media_entities ADD COLUMN future_evidence TEXT; UPDATE media_entities SET future_evidence='preserve'"); break;
            case "other_store_owner":
                conn.Execute("CREATE TABLE extra_physical_owner(store_dir TEXT); INSERT INTO extra_physical_owner VALUES(@store)", new { store = resource.Store });
                break;
            case "manual_cache":
                conn.Execute("INSERT INTO poster_matches(fingerprint,poster_file,match_source,created_ts,last_seen_ts) VALUES('manual',@file,'manual',1,1)", new { file = resource.File });
                break;
            case "future_dependency":
                conn.Execute("CREATE TABLE extra_business_owner(entity_id INTEGER); INSERT INTO extra_business_owner VALUES(@id)", new { id = resource.Id });
                break;
            case "symlink":
                var source = Path.Combine(c.Posters.PostersDirPath, resource.File);
                var target = source + ".manual";
                File.Move(source, target); File.CreateSymbolicLink(source, target);
                break;
            case "unknown_file": File.WriteAllText(Path.Combine(resource.Directory, "manual-notes.txt"), "preserve"); break;
            case "different_original":
                File.WriteAllBytes(Path.Combine(resource.Directory, "original.jpg"), [1, 2, 3]);
                File.SetLastWriteTimeUtc(Path.Combine(resource.Directory, "original.jpg"), DateTime.UtcNow.AddDays(-100));
                break;
        }
        EnableDerivedEviction(c);
        var report = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(0, report.Cleanup.DerivedStoresDetached);
        Assert.True(Directory.Exists(resource.Directory));
        Assert.Equal(resource.Store, conn.ExecuteScalar<string>("SELECT poster_store_dir FROM media_entities WHERE id=@id", new { id = resource.Id }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DerivedEviction_SharedStoresAndCacheOnlyImagesRemainReferenced(bool shared)
    {
        using var c = new RetentionTestContext();
        var resource = DerivedResource(c);
        if (shared) c.CreateRelease("shared store owner", 100, resource.File, resource.Store);
        var cacheOnly = AddHistoryFile(c, "tmdb-991-w500.jpg");
        using var conn = c.Db.Open();
        conn.Execute("INSERT INTO poster_matches(fingerprint,poster_file,created_ts,last_seen_ts) VALUES('cache-only','tmdb-991-w500.jpg',1,1); INSERT INTO poster_matches(fingerprint,poster_file,created_ts,last_seen_ts) VALUES('shared',@file,1,1)", new { file = resource.File });
        EnableDerivedEviction(c);
        var report = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(shared ? 0 : 1, report.Cleanup.DerivedStoresDetached);
        Assert.Equal(shared ? 0 : 1, report.StoresDeleted);
        Assert.Equal(shared, Directory.Exists(resource.Directory)); Assert.True(File.Exists(cacheOnly));
        Assert.Equal(2, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM poster_matches"));
        Assert.True(File.Exists(Path.Combine(c.Posters.PostersDirPath, resource.File)));
    }

    [Theory]
    [InlineData("request")]
    [InlineData("p4")]
    public async Task DerivedEviction_LeavesRequestAndP4EvidenceUnchanged(string dependency)
    {
        using var c = new RetentionTestContext();
        var resource = DerivedResource(c);
        using var conn = c.Db.Open();
        conn.Execute("DELETE FROM media_entity_arr_status");
        if (dependency == "request")
            conn.Execute("UPDATE media_entities SET request_tmdb_id=100,request_tmdb_status='resolved',request_tmdb_updated_at_ts=1 WHERE id=@id", new { id = resource.Id });
        else
        {
            var descendant = c.CreateRelease("descendant", 100, "other.jpg");
            conn.Execute("INSERT INTO local_identity_reuse VALUES(@descendant,999,@source,@entity,'tmdb','100','proof',1)", new { descendant, source = c.SourceId, entity = resource.Id });
        }
        var proof = EntityProofSnapshot(c, resource.Id);
        var lineage = conn.Query("SELECT * FROM local_identity_reuse").ToArray();
        EnableDerivedEviction(c);
        Assert.Equal(1, (await MaintenanceWorker(c).RunCycleAsync()).Cleanup.DerivedStoresDetached);
        Assert.Equal(proof, EntityProofSnapshot(c, resource.Id));
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(lineage), System.Text.Json.JsonSerializer.Serialize(conn.Query("SELECT * FROM local_identity_reuse").ToArray()));
    }

    [Fact]
    public async Task DerivedEviction_RevalidatesNewReleaseBeforeDetaching()
    {
        using var c = new RetentionTestContext();
        var resource = DerivedResource(c); EnableDerivedEviction(c);
        c.Service.HistoryFaultPoint = point =>
        {
            if (point != "before-resource-revalidation") return;
            var release = c.CreateRelease("raced owner", 100, resource.File, resource.Store);
            using var conn = c.Db.Open();
            conn.Execute("UPDATE releases SET entity_id=@id WHERE id=@release", new { id = resource.Id, release });
        };
        var report = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(0, report.Cleanup.DerivedStoresDetached);
        Assert.True(Directory.Exists(resource.Directory));
    }

    [Fact]
    public async Task DerivedEviction_PublicationLeaseDefersThenAllowsEviction()
    {
        using var c = new RetentionTestContext();
        var resource = DerivedResource(c); EnableDerivedEviction(c);
        using (await c.Releases.PosterLifecycle.EnterPublicationAsync(default))
        {
            Assert.Equal(0, (await MaintenanceWorker(c).RunCycleAsync()).Cleanup.DerivedStoresDetached);
            Assert.True(Directory.Exists(resource.Directory));
        }
        Assert.Equal(1, (await MaintenanceWorker(c).RunCycleAsync()).Cleanup.DerivedStoresDetached);
    }

    [Fact]
    public async Task DerivedEviction_InterruptionAfterDetachResumesThroughExistingGc()
    {
        using var c = new RetentionTestContext();
        var resource = DerivedResource(c); EnableDerivedEviction(c);
        using var stop = new CancellationTokenSource();
        c.Service.HistoryFaultPoint = point =>
        {
            if (point == "after-resource-detach") { stop.Cancel(); stop.Token.ThrowIfCancellationRequested(); }
        };
        Assert.True((await MaintenanceWorker(c).RunCycleAsync(stop.Token)).Interrupted);
        Assert.True(Directory.Exists(resource.Directory));
        c.Service.HistoryFaultPoint = null;
        Assert.Equal(1, (await MaintenanceWorker(c).RunCycleAsync()).StoresDeleted);
        Assert.True(File.Exists(Path.Combine(c.Posters.PostersDirPath, resource.File)));
    }

    [Fact]
    public async Task DerivedEviction_ReusesIdentityAndReconstructsStoreLocallyWithoutRematching()
    {
        using var c = new RetentionTestContext();
        var resource = DerivedResource(c); EnableDerivedEviction(c);
        await MaintenanceWorker(c).RunCycleAsync();
        const string raw = "The.Matrix.1999.1080p.BluRay.x264-GRP";
        var release = c.CreateRelease(raw, 100, "");
        using var conn = c.Db.Open();
        conn.Execute("UPDATE releases SET entity_id=@id,poster_file=NULL,year=1999 WHERE id=@release", new { id = resource.Id, release });
        var state = c.Releases.ReadMatchingShadowState(release);
        var metadata = c.Releases.GetForPoster(release)!;
        Assert.Equal(100, metadata.TmdbId);
        Assert.True((await c.Posters.FetchPosterAsync(release, default, logSingle: false)).Ok);
        // All provider dependencies in this fixture are null: recovery must be local.
        Assert.Equal(resource.Store, await c.Posters.RestoreDerivedStoreAsync(release, default));
        Assert.Equal(state, c.Releases.ReadMatchingShadowState(release));
        Assert.Equal(metadata.ExtOverview, c.Releases.GetForPoster(release)!.ExtOverview);
        Assert.Equal(File.ReadAllBytes(Path.Combine(c.Posters.PostersDirPath, resource.File)), File.ReadAllBytes(Path.Combine(resource.Directory, "original.jpg")));
        foreach (var width in PosterThumbService.SupportedWidths) Assert.True(File.Exists(Path.Combine(resource.Directory, $"w{width}.webp")));
        var target = c.CreateRelease("target-guid", 100, "");
        conn.Execute("UPDATE releases SET title=@raw,year=1999,poster_file=NULL WHERE id=@target", new { raw, target });
        Assert.True(c.Releases.TryReuseLocalIdentity(target).Reused);
        Assert.Equal(100, c.Releases.GetForPoster(target)!.TmdbId);
    }

    [Fact]
    public async Task MetadataEviction_IsBlockedBecauseNormalRefreshPreservesPartialVerifiedSnapshots()
    {
        using var c = new RetentionTestContext();
        var resource = DerivedResource(c);
        var release = c.CreateRelease("The.Matrix.1999.1080p.BluRay.x264-GRP", 100, resource.File);
        using var conn = c.Db.Open();
        // Characterization only: simulate missing display payload in a temporary DB.
        conn.Execute("UPDATE releases SET entity_id=@id WHERE id=@release; UPDATE media_entities SET ext_overview=NULL WHERE id=@id", new { id = resource.Id, release });
        Assert.True((await c.Posters.FetchPosterAsync(release, default, logSingle: false)).Ok);
        Assert.Null(c.Releases.GetForPoster(release)!.ExtOverview);
        Assert.Equal(1, c.Releases.GetForPoster(release)!.ExtSnapshotVersion);
    }
}
