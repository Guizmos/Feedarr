using Dapper;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Services.Arr;

namespace Feedarr.Api.Tests;

public sealed partial class RetentionServiceTests
{
    [Fact]
    public async Task ArrStatusRetention_OnlyExpiresProvenNegativesAndDoesNotRequeueOrphans()
    {
        using var c = new RetentionTestContext();
        var negative = AddHistoryEntity(c, "negative", origin: "legacy_unknown");
        var positive = AddHistoryEntity(c, "positive");
        var unknown = AddHistoryEntity(c, "unknown");
        var linked = AddHistoryEntity(c, "linked");
        var late = AddHistoryEntity(c, "late", origin: "legacy_unknown");
        using var conn = c.Db.Open();
        conn.Execute("""
            INSERT INTO media_entity_arr_status(entity_id, in_sonarr, checked_at_ts, match_method)
            VALUES (@negative,0,1,'none'), (@positive,1,1,'id'), (@unknown,0,1,NULL),
                   (@linked,0,1,'none'), (@late,0,1,'none');
            UPDATE media_entities SET request_tmdb_id=42 WHERE id=@linked;
            """, new { negative, positive, unknown, linked, late });

        var simulation = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(2, simulation.ArrNegativesEligible);
        Assert.Equal(0, simulation.ArrNegativesDeleted);
        EnableAutomaticPurge(c);
        c.Service.HistoryFaultPoint = point =>
        {
            if (point == "before-arr-negative-revalidation")
                conn.Execute("UPDATE media_entity_arr_status SET in_sonarr=1 WHERE entity_id=@late", new { late });
        };
        var run = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(1, run.ArrNegativesDeleted);
        Assert.Equal(4, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM media_entity_arr_status"));
        Assert.Equal(5, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM media_entities"));
        var refresh = new MediaEntityArrStatusRepository(c.Db);
        Assert.Equal(new[] { linked }, refresh.GetEntityIdsNeedingRefresh(100, 100));
    }

    [Fact]
    public void ArrStatusRetention_ReleaseOnDisabledSourceBringsEntityBackIntoRefresh()
    {
        using var c = new RetentionTestContext();
        var orphan = AddHistoryEntity(c, "reused", origin: "legacy_unknown");
        var refresh = new MediaEntityArrStatusRepository(c.Db);
        Assert.Empty(refresh.GetEntityIdsNeedingRefresh(100, 100));
        var release = c.CreateRelease("reused", 100, "poster.jpg");
        using var conn = c.Db.Open();
        conn.Execute("UPDATE sources SET enabled=0; UPDATE releases SET entity_id=@orphan WHERE id=@release",
            new { orphan, release });
        Assert.Equal(new[] { orphan }, refresh.GetEntityIdsNeedingRefresh(100, 100));
    }

    [Fact]
    public async Task ArrStatusRetention_BoundedWindowResumesAfterCommittedBatch()
    {
        using var c = new RetentionTestContext();
        using var conn = c.Db.Open();
        for (var i = 0; i < 110; i++)
            AddHistoryEntity(c, $"legacy {i}", origin: "legacy_unknown");
        conn.Execute("""
            INSERT INTO media_entity_arr_status(entity_id, checked_at_ts, match_method)
            SELECT id, 1, 'none' FROM media_entities
            """);
        EnableAutomaticPurge(c);
        using var stop = new CancellationTokenSource();
        c.Service.HistoryFaultPoint = point =>
        {
            if (point == "after-maintenance-arr-batch") { stop.Cancel(); stop.Token.ThrowIfCancellationRequested(); }
        };
        Assert.True((await MaintenanceWorker(c).RunCycleAsync(stop.Token)).Interrupted);
        Assert.Equal(100, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM media_entity_arr_status"));
        c.Service.HistoryFaultPoint = null;
        var resumed = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(100, resumed.ArrNegativesDeleted);
        Assert.Equal(0, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM media_entity_arr_status"));
        Assert.Equal(110, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM media_entities"));
    }

    [Fact]
    public void ArrStatusRetention_UnavailableLibrariesCannotProduceAuthoritativeNegatives()
    {
        var now = DateTimeOffset.UtcNow;
        var healthy = new SyncStatusDto { IsEnabled = true, AppType = "sonarr", LastSyncAt = now.ToString("O") };
        Assert.True(MediaEntityArrStatusService.LibraryReady([healthy], "sonarr", now.ToUnixTimeSeconds()));
        Assert.False(MediaEntityArrStatusService.LibraryReady([healthy], "radarr", now.ToUnixTimeSeconds()));
        Assert.False(MediaEntityArrStatusService.LibraryReady([healthy], "sonarr", now.AddHours(7).ToUnixTimeSeconds()));
        healthy.LastError = "unavailable";
        Assert.False(MediaEntityArrStatusService.LibraryReady([healthy], "sonarr", now.ToUnixTimeSeconds()));
    }
}
