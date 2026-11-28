using Dapper;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Services.Arr;
using Microsoft.Extensions.Logging.Abstractions;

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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ArrStatusRetention_PartialRefreshFindsPositiveAndPreservesUnavailableSide(bool sonarrReady)
    {
        using var c = new RetentionTestContext();
        using var http = new HttpClient();
        var library = new ArrLibraryRepository(c.Db);
        var entity = AddHistoryEntity(c, "ambiguous category");
        var release = c.CreateRelease("ambiguous category release", 100, "poster.jpg");
        using var conn = c.Db.Open();
        conn.Execute("""
            UPDATE media_entities SET unified_category='Autre',tmdb_id=11,tvdb_id=22 WHERE id=@entity;
            UPDATE releases SET entity_id=@entity WHERE id=@release;
            """, new { entity, release });
        var availableApp = AddArrStatusApp(c, sonarrReady ? "sonarr" : "radarr");
        var unavailableApp = AddArrStatusApp(c, sonarrReady ? "radarr" : "sonarr");
        library.SetSyncError(unavailableApp, "Unavailable");
        library.SyncAppLibrary(availableApp, sonarrReady ? "series" : "movie",
            [new() { InternalId = 42, TmdbId = 11, TvdbId = 22, Title = "Exact match", TitleSlug = "exact-match" }]);
        var statuses = new MediaEntityArrStatusRepository(c.Db);
        var service = new MediaEntityArrStatusService(statuses, new(c.Db), c.Releases, library,
            new(http), new(http), NullLogger<MediaEntityArrStatusService>.Instance);

        var first = service.GetArrStatusForReleaseIds([release])[release];
        Assert.Equal(sonarrReady, first.InSonarr);
        Assert.Equal(!sonarrReady, first.InRadarr);
        Assert.Equal(42, sonarrReady ? first.SonarrItemId : first.RadarrItemId);

        conn.Execute("""
            UPDATE media_entity_arr_status SET checked_at_ts=1,
              in_sonarr=1, sonarr_url='https://arr.invalid/known-series', sonarr_item_id=61,
              in_radarr=1, radarr_url='https://arr.invalid/known-movie', radarr_item_id=62
            WHERE entity_id=@entity
            """, new { entity });
        var merged = service.GetArrStatusForReleaseIds([release])[release];
        Assert.True(merged.InSonarr);
        Assert.True(merged.InRadarr);
        Assert.Equal(sonarrReady ? 42 : 61, merged.SonarrItemId);
        Assert.Equal(sonarrReady ? 62 : 42, merged.RadarrItemId);
        Assert.Equal(sonarrReady ? "https://arr.invalid/known-movie" : "https://arr.invalid/known-series",
            sonarrReady ? merged.RadarrUrl : merged.SonarrUrl);
        Assert.Equal("partial", Assert.Single(statuses.GetByEntityIds([entity])).MatchMethod);

        conn.Execute("""
            UPDATE media_entities SET tmdb_media_type=@type WHERE id=@entity;
            UPDATE media_entity_arr_status SET checked_at_ts=1 WHERE entity_id=@entity;
            """, new { entity, type = sonarrReady ? "tv" : "movie" });
        var typed = service.GetArrStatusForReleaseIds([release])[release];
        Assert.Equal(merged.SonarrItemId, typed.SonarrItemId);
        Assert.Equal(merged.RadarrItemId, typed.RadarrItemId);
        Assert.Equal("id", Assert.Single(statuses.GetByEntityIds([entity])).MatchMethod);
    }

    [Fact]
    public void ArrStatusRetention_PartialNegativeNeverExpiresButCompleteNegativeCan()
    {
        using var c = new RetentionTestContext();
        using var http = new HttpClient();
        var library = new ArrLibraryRepository(c.Db);
        var entity = AddHistoryEntity(c, "not found");
        using var conn = c.Db.Open();
        conn.Execute("UPDATE media_entities SET unified_category='Autre', request_tmdb_id=11 WHERE id=@entity", new { entity });
        var radarr = AddArrStatusApp(c, "radarr");
        var sonarr = AddArrStatusApp(c, "sonarr");
        library.SyncAppLibrary(radarr, "movie", []);
        library.SetSyncError(sonarr, "Unavailable");
        var statuses = new MediaEntityArrStatusRepository(c.Db);
        var service = new MediaEntityArrStatusService(statuses, new(c.Db), c.Releases, library,
            new(http), new(http), NullLogger<MediaEntityArrStatusService>.Instance);
        Assert.Equal(1, service.RefreshStaleStatuses(10));
        var observed = Assert.Single(statuses.GetByEntityIds([entity]));
        Assert.False(observed.InSonarr || observed.InRadarr);
        Assert.Equal("partial", observed.MatchMethod);

        conn.Execute("""
            UPDATE media_entities SET request_tmdb_id=NULL WHERE id=@entity;
            UPDATE media_entity_arr_status SET checked_at_ts=1 WHERE entity_id=@entity;
            """, new { entity });
        var cutoff = DateTimeOffset.UtcNow.AddDays(-30).ToUnixTimeSeconds();
        Assert.False(Assert.Single(c.Releases.ExpiredArrWindow(0, 10, cutoff)).Eligible);
        Assert.Equal(0, c.Releases.DeleteExpiredArrNegatives([entity], cutoff));

        library.SyncAppLibrary(sonarr, "series", []);
        conn.Execute("UPDATE media_entities SET request_tmdb_id=11 WHERE id=@entity", new { entity });
        Assert.Equal(1, service.RefreshStaleStatuses(10));
        Assert.Equal("none", Assert.Single(statuses.GetByEntityIds([entity])).MatchMethod);
        conn.Execute("""
            UPDATE media_entities SET request_tmdb_id=NULL WHERE id=@entity;
            UPDATE media_entity_arr_status SET checked_at_ts=1 WHERE entity_id=@entity;
            """, new { entity });
        Assert.True(Assert.Single(c.Releases.ExpiredArrWindow(0, 10, cutoff)).Eligible);
        Assert.Equal(1, c.Releases.DeleteExpiredArrNegatives([entity], cutoff));
    }

    private static long AddArrStatusApp(RetentionTestContext c, string type)
    {
        using var conn = c.Db.Open();
        return conn.ExecuteScalar<long>("""
            INSERT INTO arr_applications(type,base_url,api_key_encrypted,created_at_ts,updated_at_ts)
            VALUES(@type,'https://arr.invalid','fixture',1,1) RETURNING id
            """, new { type });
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
