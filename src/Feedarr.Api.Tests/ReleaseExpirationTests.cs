using Dapper;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Torznab;
using Microsoft.Data.Sqlite;

namespace Feedarr.Api.Tests;

public sealed partial class RetentionServiceTests
{
    private static readonly DateTimeOffset ExpirationNow = new(2026, 12, 29, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReleaseExpiration_UsesIndependentOptInAndIncludesDisabledSources()
    {
        using var c = new RetentionTestContext();
        var clock = new MaintenanceClock();
        var boundary = clock.GetUtcNow().AddDays(-30).ToUnixTimeSeconds();
        var expired = c.CreateRelease("boundary", boundary, "old.jpg");
        var fresh = c.CreateRelease("fresh", boundary + 1, "fresh.jpg");
        var manual = c.CreateRelease("manual-title", boundary - 1, "manual.jpg");
        var artwork = c.CreateRelease("manual-artwork", boundary - 1, "artwork.jpg");
        using var db = c.Db.Open();
        db.Execute("""
            UPDATE sources SET enabled=0;
            UPDATE releases SET title_manual_override=1 WHERE id=@manual;
            UPDATE releases SET poster_size='manual' WHERE id=@artwork;
            """, new { manual, artwork });

        EnableAutomaticPurge(c);
        var preview = await MaintenanceWorker(c, clock).RunCycleAsync();
        Assert.True(preview.ReleaseExpirationDryRun);
        Assert.Equal(1, preview.ReleasesEligible);
        Assert.Equal(0, preview.ReleasesDeleted);
        Assert.Equal(2, preview.ReleaseManualCorrections);

        c.Settings.SaveMaintenance(new() { AutomaticReleaseExpirationEnabled = true });
        var report = await MaintenanceWorker(c, clock).RunCycleAsync();
        Assert.True(report.DryRun);
        Assert.False(report.ReleaseExpirationDryRun);
        Assert.Equal(1, report.ReleasesDeleted);
        Assert.Equal(new[] { fresh, manual, artwork }, db.Query<long>("SELECT id FROM releases ORDER BY id"));
        Assert.Equal(0, db.ExecuteScalar<int>("SELECT COUNT(*) FROM releases WHERE id=@expired", new { expired }));
    }

    [Theory]
    [InlineData(null, -30, true)]
    [InlineData(0, -30, true)]
    [InlineData(-1, -30, true)]
    [InlineData(1, -30, true)]
    [InlineData(1, -29, false)]
    [InlineData(-30, -1, true)]
    [InlineData(null, null, false)]
    public void ReleaseExpiration_UsesOnlyPlausibleDates(int? publishedDay, int? createdDay, bool deleted)
    {
        using var c = new RetentionTestContext();
        c.Settings.SaveMaintenance(new() { AutomaticReleaseExpirationEnabled = true });
        var id = c.CreateRelease("release", 1, "poster.jpg");
        using var db = c.Db.Open();
        db.Execute("UPDATE releases SET published_at_ts=@published, created_at_ts=@created WHERE id=@id",
            new
            {
                published = publishedDay is null or 0 or -1 ? (long?)publishedDay : ExpirationNow.AddDays(publishedDay.Value).ToUnixTimeSeconds(),
                created = createdDay is null ? 0 : ExpirationNow.AddDays(createdDay.Value).ToUnixTimeSeconds(),
                id
            });
        var result = c.Releases.ExpireReleaseWindow(0, ExpirationNow, allowDelete: true, default);
        Assert.Equal(deleted ? 1 : 0, result.Deleted);
        Assert.Equal(createdDay is null ? 1 : 0, result.UnknownDates);
    }

    [Fact]
    public void ReleaseExpiration_RssFiltersDatesAndRememberedIdentityBeforeUpsert()
    {
        using var c = new RetentionTestContext();
        c.Settings.SaveMaintenance(new() { AutomaticReleaseExpirationEnabled = true });
        var now = ExpirationNow.ToUnixTimeSeconds();
        var boundary = ExpirationNow.AddDays(-30).ToUnixTimeSeconds();
        var expired = c.CreateRelease("expired", boundary, "old.jpg");
        c.CreateRelease("rewritten", boundary + 1, "fresh.jpg");
        c.Releases.ExpireReleaseWindow(0, ExpirationNow, allowDelete: true, default);

        var admitted = new HashSet<string>();
        var newRows = c.Releases.UpsertMany(c.SourceId, "source",
            [RssRelease("expired", now), RssRelease("old-new-guid", boundary), RssRelease("unknown", null),
             RssRelease("future", now + 1), RssRelease("invalid", 0), RssRelease("fresh", boundary + 1),
             RssRelease("rewritten", now)], now, admittedGuids: admitted);
        Assert.Equal(4, newRows);
        Assert.Equal(new[] { "fresh", "future", "invalid", "rewritten", "unknown" }, admitted.Order());
        using var db = c.Db.Open();
        Assert.Equal(boundary + 1, db.QuerySingle<long>("SELECT published_at_ts FROM releases WHERE guid='rewritten'"));
        Assert.Equal(0, c.Releases.UpsertMany(c.SourceId, "source", [RssRelease("rewritten", null)], now));
        Assert.Equal(boundary + 1, db.QuerySingle<long>("SELECT published_at_ts FROM releases WHERE guid='rewritten'"));
        Assert.Equal(0, db.ExecuteScalar<int>("SELECT COUNT(*) FROM releases WHERE id=@expired", new { expired }));
        Assert.Equal(3, db.ExecuteScalar<int>("SELECT COUNT(*) FROM releases WHERE published_at_ts IS NULL AND created_at_ts=@now", new { now }));
        var afterUndatedExpiration = ExpirationNow.AddDays(30);
        Assert.Equal(5, c.Releases.ExpireReleaseWindow(0, afterUndatedExpiration, allowDelete: true, default).Deleted);
        Assert.Equal(0, c.Releases.UpsertMany(c.SourceId, "source",
            [RssRelease("unknown", null), RssRelease("future", afterUndatedExpiration.ToUnixTimeSeconds())],
            afterUndatedExpiration.ToUnixTimeSeconds()));

        var afterMemory = ExpirationNow.AddDays(ReleaseRepository.ExpiredIdentityDays);
        Assert.Equal(1, c.Releases.UpsertMany(c.SourceId, "source",
            [RssRelease("expired", afterMemory.ToUnixTimeSeconds())], afterMemory.ToUnixTimeSeconds()));
    }

    [Fact]
    public void ReleaseExpiration_DeletesDependentsAtomicallyAndLeavesPhysicalFilesAndSharedEntity()
    {
        using var c = new RetentionTestContext();
        c.Settings.SaveMaintenance(new() { AutomaticReleaseExpirationEnabled = true });
        var boundary = ExpirationNow.AddDays(-30).ToUnixTimeSeconds();
        var entity = AddHistoryEntity(c, "shared");
        var expired = c.CreateRelease("expired", boundary, "old.jpg", "tmdb-123");
        var other = c.CreateRelease("other", boundary + 1, "other.jpg");
        var file = c.CreatePosterFile("old.jpg");
        var store = c.CreateStoreDirectory("tmdb-123");
        using var db = c.Db.Open();
        db.Execute("""
            UPDATE releases SET entity_id=@entity WHERE id IN (@expired,@other);
            INSERT INTO release_arr_status(release_id,checked_at_ts) VALUES(@expired,1);
            INSERT INTO direct_rss_provenance(source_id,guid,feed_id) VALUES(@source,'expired',42);
            INSERT INTO local_identity_reuse VALUES(@expired,@other,@source,@entity,'tmdb','123','test',1);
            CREATE TRIGGER reject_release_delete BEFORE DELETE ON releases
            BEGIN SELECT RAISE(ABORT,'test rollback'); END;
            """, new { expired, other, entity, source = c.SourceId });
        Assert.Throws<SqliteException>(() => c.Releases.ExpireReleaseWindow(0, ExpirationNow, allowDelete: true, default));
        Assert.Equal(1, db.ExecuteScalar<int>("SELECT COUNT(*) FROM release_arr_status"));
        Assert.Equal(1, db.ExecuteScalar<int>("SELECT COUNT(*) FROM poster_store_refs"));
        Assert.Equal(0, db.ExecuteScalar<int>("SELECT COUNT(*) FROM app_settings WHERE key='release_expiration_identities'"));
        db.Execute("DROP TRIGGER reject_release_delete");

        Assert.Equal(1, c.Releases.ExpireReleaseWindow(0, ExpirationNow, allowDelete: true, default).Deleted);
        Assert.Equal(0, db.ExecuteScalar<int>("SELECT COUNT(*) FROM release_arr_status"));
        Assert.Equal(0, db.ExecuteScalar<int>("SELECT COUNT(*) FROM poster_store_refs"));
        Assert.Equal(0, db.ExecuteScalar<int>("SELECT COUNT(*) FROM direct_rss_provenance"));
        Assert.Equal(0, db.ExecuteScalar<int>("SELECT COUNT(*) FROM local_identity_reuse"));
        Assert.Empty(db.Query("PRAGMA foreign_key_check"));
        Assert.Null(db.QuerySingle<long?>("SELECT orphaned_at_ts FROM media_entities WHERE id=@entity", new { entity }));
        Assert.True(File.Exists(file));
        Assert.True(Directory.Exists(store));
    }

    [Fact]
    public void ReleaseExpiration_CapsRememberedIdentitiesAndKeepsTheNewest()
    {
        using var c = new RetentionTestContext();
        c.Settings.SaveMaintenance(new() { AutomaticReleaseExpirationEnabled = true });
        var now = ExpirationNow.ToUnixTimeSeconds();
        var boundary = ExpirationNow.AddDays(-30).ToUnixTimeSeconds();
        c.CreateRelease("newly-expired", boundary, "old.jpg");
        using var db = c.Db.Open();
        var remembered = Enumerable.Range(0, ReleaseRepository.ExpiredIdentityLimit)
            .ToDictionary(i => $"previous-{i}", _ => now + 30);
        db.Execute("""
            INSERT INTO app_settings(key,value_json,updated_at_ts) VALUES('release_expiration_identities',@json,@now)
            """, new { json = System.Text.Json.JsonSerializer.Serialize(remembered), now });

        Assert.Equal(1, c.Releases.ExpireReleaseWindow(0, ExpirationNow, allowDelete: true, default).Deleted);
        Assert.Equal(ReleaseRepository.ExpiredIdentityLimit, db.ExecuteScalar<int>("""
            SELECT COUNT(*) FROM app_settings,json_each(value_json) WHERE app_settings.key='release_expiration_identities'
            """));
        Assert.Equal(0, c.Releases.UpsertMany(c.SourceId, "source", [RssRelease("newly-expired", now)], now));
    }

    private static TorznabItem RssRelease(string guid, long? publishedAt)
        => new() { Guid = guid, Title = "Example Movie 2024", PublishedAtTs = publishedAt, CategoryId = 2000 };
}
