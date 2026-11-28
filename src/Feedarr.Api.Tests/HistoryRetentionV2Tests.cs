using Dapper;
using Feedarr.Api.Services;

namespace Feedarr.Api.Tests;

public sealed partial class RetentionServiceTests
{
    [Fact]
    public async Task HistoryV2_RevisionIsTechnicalAndGraceStillApplies()
    {
        using var c = new RetentionTestContext();
        var old = AddHistoryEntity(c, "v2 old");
        var recent = AddHistoryEntity(c, "v2 recent", recent: true);
        using var conn = c.Db.Open();
        conn.Execute("UPDATE media_entities SET match_revision='revision',ext_snapshot_version=1,tmdb_media_type='movie' WHERE id IN (@old,@recent)", new { old, recent });
        var report = await c.Service.CleanupHistoryAsync(new());
        Assert.Equal(1, report.EntityClassification["eligible"]);
        Assert.Equal(1, report.EntityClassification["grace_period"]);
        Assert.True(HistoryExists(c, old)); // dry-run remains read-only
        Assert.Equal(1, (await c.Service.CleanupHistoryAsync(HistoryExecute)).EntitiesDeleted);
        Assert.True(HistoryExists(c, recent));
    }

    [Theory]
    [InlineData("manual_match_provider")]
    [InlineData("manual_match_type")]
    [InlineData("manual_match_id")]
    public async Task HistoryV2_AnyManualFieldProtectsEvenWithInconsistentAutomaticOrigin(string column)
    {
        using var c = new RetentionTestContext();
        var id = AddHistoryEntity(c, "manual field");
        using var conn = c.Db.Open();
        // The parameter is a fixed theory literal, not user input.
        conn.Execute($"UPDATE media_entities SET {column}='preserve' WHERE id=@id", new { id });
        var report = await c.Service.CleanupHistoryAsync(HistoryExecute);
        Assert.Equal(1, report.EntityClassification["manual_match"]);
        Assert.True(HistoryExists(c, id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoryV2_ManualChoiceSurvivesClearedLockAndLossOfRelease(bool clear)
    {
        using var c = new RetentionTestContext();
        var id = AddHistoryEntity(c, "manual choice");
        var release = c.CreateRelease("choice", 100, "old.jpg");
        using var conn = c.Db.Open();
        conn.Execute("UPDATE releases SET entity_id=@id WHERE id=@release", new { id, release });
        c.Releases.SetManualMatch(release, "tmdb", "movie", "123");
        if (clear) Assert.True(c.Releases.ClearManualMatch(release));
        conn.Execute("DELETE FROM releases WHERE id=@release; UPDATE media_entities SET orphaned_at_ts=@old,created_at_ts=@old,updated_at_ts=@old WHERE id=@id", new { release, id, old = HistoryOld });
        var report = await c.Service.CleanupHistoryAsync(HistoryExecute);
        Assert.Equal(1, report.EntityClassification["manual_correction"]);
        Assert.True(HistoryExists(c, id));
        Assert.Equal("manual", conn.ExecuteScalar<string>("SELECT retention_origin FROM media_entities WHERE id=@id", new { id }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoryV2_LegacyProvenanceIsNeverAdopted(bool dated)
    {
        using var c = new RetentionTestContext();
        var id = AddHistoryEntity(c, "legacy", origin: "legacy_unknown");
        using var conn = c.Db.Open();
        conn.Execute("UPDATE media_entities SET match_revision='revision',orphaned_at_ts=@date WHERE id=@id", new { id, date = dated ? (long?)HistoryOld : null });
        var report = await c.Service.CleanupHistoryAsync(HistoryExecute);
        Assert.Equal(1, report.EntityClassification["unknown_provenance"]);
        Assert.True(HistoryExists(c, id));
        Assert.Equal("legacy_unknown", conn.ExecuteScalar<string>("SELECT retention_origin FROM media_entities WHERE id=@id", new { id }));
    }

    [Fact]
    public async Task HistoryV2_DisabledSourceAndP4RootEvidenceStayProtected()
    {
        using var c = new RetentionTestContext();
        var linked = AddHistoryEntity(c, "disabled root");
        var donor = AddHistoryEntity(c, "historical donor");
        var release = c.CreateRelease("descendant", 100, "shared.jpg");
        using var conn = c.Db.Open();
        conn.Execute("""
            UPDATE releases SET entity_id=@linked WHERE id=@release;
            UPDATE sources SET enabled=0;
            UPDATE media_entities SET ext_snapshot_version=1,ext_provider='tmdb',ext_provider_id='123',tmdb_id=123,tmdb_media_type='movie' WHERE id IN (@linked,@donor);
            INSERT INTO local_identity_reuse VALUES(@release,999,@source,@donor,'tmdb','123','original_release_fingerprint',1);
            """, new { linked, donor, release, source = c.SourceId });
        var report = await c.Service.CleanupHistoryAsync(HistoryExecute);
        Assert.Equal(1, report.EntityClassification["release"]);
        Assert.Equal(1, report.EntityClassification["p4_provenance"]);
        Assert.Equal(0, report.EntitiesDeleted);
        Assert.True(HistoryExists(c, donor));
        Assert.Equal(1, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM local_identity_reuse"));
    }

    [Theory]
    [InlineData("tmdb", "automatic", 1, "{\"TmdbId\":123,\"TmdbMediaType\":\"movie\"}", "automatic_demonstrated")]
    [InlineData("tmdb", "legacy_unknown", 1, "{\"TmdbId\":123,\"TmdbMediaType\":\"movie\"}", "unknown")]
    [InlineData("tmdb", "manual", 1, "{\"TmdbId\":123,\"TmdbMediaType\":\"movie\"}", "unknown")]
    [InlineData("tmdb", "automatic", 0, "{\"TmdbId\":123,\"TmdbMediaType\":\"movie\"}", "unknown")]
    [InlineData("tmdb", "automatic", 1, "{\"TmdbId\":123}", "unknown")]
    [InlineData("tmdb", "automatic", 1, "invalid-json", "unknown")]
    [InlineData("tmdb", "automatic", 1, "{\"TmdbId\":999,\"TmdbMediaType\":\"movie\"}", "unknown")]
    [InlineData("manual", "automatic", 1, "{\"TmdbId\":123,\"TmdbMediaType\":\"movie\"}", "manual")]
    [InlineData("unrecognized", "automatic", 1, "{\"TmdbId\":123,\"TmdbMediaType\":\"movie\"}", "unknown")]
    public async Task HistoryV2_CacheRequiresCorroboratedProvenanceAndNeverExpires(string source, string origin, int snapshot, string ids, string expected)
    {
        using var c = new RetentionTestContext();
        var entity = AddHistoryEntity(c, "cache evidence", origin: origin);
        using var conn = c.Db.Open();
        conn.Execute("""
            UPDATE media_entities SET tmdb_id=123,tmdb_media_type='movie',ext_provider='tmdb',ext_provider_id='123',ext_snapshot_version=@snapshot WHERE id=@entity;
            INSERT INTO poster_matches(fingerprint,match_source,ids_json,created_ts,last_seen_ts) VALUES('cache',@source,@ids,1,1);
            """, new { entity, snapshot, source, ids });
        var report = await c.Service.CleanupHistoryAsync(new());
        var cohort = Assert.Single(report.CacheCohorts);
        Assert.Equal(expected, cohort.Provenance);
        Assert.Equal(1, cohort.Count);
        Assert.False(cohort.PosterFileDeclared);
        conn.Execute("UPDATE poster_matches SET last_seen_ts=unixepoch()");
        Assert.Equal(expected, Assert.Single(c.Releases.HistoryCacheCohorts()).Provenance);
        await c.Service.CleanupHistoryAsync(HistoryExecute);
        Assert.Equal(1, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM poster_matches"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoryV2_CachePhysicalDependencyIsIndependentFromProvenance(bool shared)
    {
        using var c = new RetentionTestContext();
        const string name = "tmdb-301-w500.jpg";
        var file = AddHistoryFile(c, name);
        if (shared) c.CreateRelease("shared", 100, name);
        using var conn = c.Db.Open();
        conn.Execute("INSERT INTO poster_matches(fingerprint,poster_file,created_ts,last_seen_ts) VALUES('cache',@name,1,1)", new { name });
        var report = await c.Service.CleanupHistoryAsync(HistoryExecute);
        var cohort = Assert.Single(report.CacheCohorts);
        Assert.Equal("unknown", cohort.Provenance);
        Assert.True(cohort.PosterFileDeclared);
        Assert.Equal(shared, cohort.PersistentPosterOwner);
        Assert.Equal(0, report.PostersDeleted);
        Assert.True(File.Exists(file));
        Assert.Equal(1, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM poster_matches"));
    }
    [Fact]
    public async Task HistoryV2_RevalidatesP4DependencyBeforeEntityDeletion()
    {
        using var c = new RetentionTestContext();
        var donor = AddHistoryEntity(c, "late donor proof");
        var release = c.CreateRelease("descendant", 100, "poster.jpg");
        c.Service.HistoryFaultPoint = point =>
        {
            if (point != "before-entity-revalidation") return;
            using var conn = c.Db.Open();
            conn.Execute("INSERT INTO local_identity_reuse VALUES(@release,999,@source,@donor,'tmdb','123','proof',1)", new { release, source = c.SourceId, donor });
        };
        Assert.Equal(0, (await c.Service.CleanupHistoryAsync(HistoryExecute)).EntitiesDeleted);
        Assert.True(HistoryExists(c, donor));
    }

    [Fact]
    public void HistoryV2_ManualPosterNameOverridesCacheProviderLabel()
    {
        using var c = new RetentionTestContext();
        using var conn = c.Db.Open();
        conn.Execute("INSERT INTO poster_matches(fingerprint,match_source,poster_file,created_ts,last_seen_ts) VALUES('manual','tmdb','tmdb-movie-123-manual-abc.jpg',1,1)");
        Assert.Equal("manual", Assert.Single(c.Releases.HistoryCacheCohorts()).Provenance);
    }

    [Fact]
    public void HistoryV2_ReadonlySqlDiagnosticsAgreeWithRuntimeAndFutureDependencies()
    {
        using var c = new RetentionTestContext();
        var unknown = AddHistoryEntity(c, "unknown column");
        var dependency = AddHistoryEntity(c, "future dependency");
        AddHistoryEntity(c, "eligible");
        using (var setup = c.Db.Open())
        {
            setup.Execute("""
                ALTER TABLE media_entities ADD COLUMN future_note TEXT;
                UPDATE media_entities SET future_note='preserve' WHERE id=@unknown;
                CREATE TABLE future_owner(media_entity_id INTEGER,poster_file TEXT);
                INSERT INTO future_owner VALUES(@dependency,'cache.jpg');
                INSERT INTO poster_matches(fingerprint,poster_file,created_ts,last_seen_ts) VALUES('cache','cache.jpg',1,1);
                """, new { unknown, dependency });
        }
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "docs", "diagnostics", "retention-v2-readonly.sql")))
            root = root.Parent;
        Assert.NotNull(root);
        var script = File.ReadAllText(Path.Combine(root.FullName, "docs", "diagnostics", "retention-v2-readonly.sql"));
        using var conn = c.Releases.OpenHistoryRead();
        string entitySql, cacheSql;
        using (var results = conn.QueryMultiple(script))
        {
            entitySql = results.ReadSingle<(string Diagnostic, string Sql)>().Sql;
            cacheSql = results.ReadSingle<(string Diagnostic, string Sql)>().Sql;
        }
        var counts = conn.Query<(string Reason, long Count)>(entitySql).ToDictionary(row => row.Reason, row => row.Count);
        Assert.Equal(c.Releases.HistoryEntityCounts(DateTimeOffset.UtcNow.AddDays(-30).ToUnixTimeSeconds()).OrderBy(row => row.Key), counts.OrderBy(row => row.Key));
        var cohorts = conn.Query<HistoryCacheCohort>(cacheSql).ToArray();
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(c.Releases.HistoryCacheCohorts()), System.Text.Json.JsonSerializer.Serialize(cohorts));
        Assert.Equal(1, counts["unknown_data"]);
        Assert.Equal(1, counts["other_dependency"]);
        Assert.Equal(1, counts["eligible"]);
        Assert.True(Assert.Single(cohorts).PersistentPosterOwner);
    }

}
