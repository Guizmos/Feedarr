using System.Threading.Channels;
using Dapper;
using Feedarr.Api.Models.Settings;
using Feedarr.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

namespace Feedarr.Api.Tests;

public sealed partial class RetentionServiceTests
{
    private static HistoryMaintenanceWorker MaintenanceWorker(RetentionTestContext c, TimeProvider? clock = null)
        => new(c.Releases, c.Settings, c.Service, c.MaintenanceLock, c.Coordinator,
            NullLogger<HistoryMaintenanceWorker>.Instance, clock);

    private static void EnableAutomaticPurge(RetentionTestContext c)
    {
        var settings = c.Settings.GetMaintenance(new());
        settings.AutomaticHistoryPurgeEnabled = true;
        c.Settings.SaveMaintenance(settings);
    }

    private static string BusinessSnapshot(RetentionTestContext c)
    {
        using var conn = c.Db.Open();
        var tables = new[] { "releases", "media_entities", "poster_matches", "media_entity_arr_status", "local_identity_reuse", "activity_log", "sources" };
        return System.Text.Json.JsonSerializer.Serialize(tables.ToDictionary(table => table,
            table => conn.Query($"SELECT * FROM {table}").Select(row => (IDictionary<string, object>)row).ToArray()));
    }

    [Fact]
    public async Task AutomaticMaintenance_DefaultSimulationWorksWithoutSourcesOrAutosync()
    {
        using var c = new RetentionTestContext();
        AddHistoryEntity(c, "old automatic");
        var file = AddHistoryFile(c, "tmdb-400-w500.jpg");
        var store = c.CreateStoreDirectory("rawg-400");
        using (var conn = c.Db.Open())
            conn.Execute("DELETE FROM sources; INSERT INTO app_settings(key,value_json,updated_at_ts) VALUES('general','{\"autoSyncEnabled\":false}',1)");
        var before = BusinessSnapshot(c);
        var posters = HistorySnapshot(c.Posters.PostersDirPath);
        var worker = MaintenanceWorker(c);
        var report = await worker.RunCycleAsync();
        Assert.True(report.DryRun);
        Assert.Equal(1, report.Cleanup.EntityCandidates);
        Assert.Equal(1, report.Cleanup.PosterCandidates);
        Assert.Equal(1, report.StoresEligible);
        Assert.Equal(0, report.Cleanup.EntitiesDeleted + report.Cleanup.PostersDeleted + report.StoresDeleted);
        Assert.Equal(before, BusinessSnapshot(c));
        Assert.Equal(posters.OrderBy(row => row.Key), HistorySnapshot(c.Posters.PostersDirPath).OrderBy(row => row.Key));
        Assert.True(File.Exists(file)); Assert.True(Directory.Exists(store));
        using var check = c.Db.Open();
        Assert.Equal(2, check.ExecuteScalar<int>("SELECT COUNT(*) FROM app_settings WHERE key LIKE 'history_maintenance_%'"));
        Assert.NotNull(c.Releases.ReadHistoryMaintenance<HistoryMaintenanceReport>("report"));
    }

    [Fact]
    public async Task AutomaticMaintenance_ReloadsIndependentRetentionPeriodsWithoutChangingProtections()
    {
        using var c = new RetentionTestContext();
        var entity = AddHistoryEntity(c, "orphan twenty days old");
        var linked = AddHistoryEntity(c, "entity linked to disabled source");
        var manual = AddHistoryEntity(c, "manual", origin: "manual");
        var legacy = AddHistoryEntity(c, "unverified", origin: "legacy_unknown");
        var poster = AddHistoryFile(c, "tmdb-660-w500.jpg");
        var referenced = AddHistoryFile(c, "tmdb-661-w500.jpg");
        var release = c.CreateRelease("disabled release", 100, Path.GetFileName(referenced));
        var age = DateTimeOffset.UtcNow.AddDays(-20);
        File.SetLastWriteTimeUtc(poster, age.UtcDateTime);
        using (var conn = c.Db.Open())
            conn.Execute("""
                UPDATE media_entities SET orphaned_at_ts=@age,created_at_ts=@age,updated_at_ts=@age WHERE id=@entity;
                UPDATE releases SET entity_id=@linked WHERE id=@release;
                UPDATE sources SET enabled=0 WHERE id=@source;
                """, new { age = age.ToUnixTimeSeconds(), entity, linked, release, source = c.SourceId });
        var before = BusinessSnapshot(c);
        var worker = MaintenanceWorker(c);

        var defaults = await worker.RunCycleAsync();
        Assert.Equal(30, defaults.Cleanup.HistoricalEntityRetentionDays);
        Assert.Equal(30, defaults.Cleanup.OrphanPosterRetentionDays);
        Assert.Equal(0, defaults.Cleanup.EntityCandidates);
        Assert.Equal(0, defaults.Cleanup.PosterCandidates);

        c.Settings.SaveMaintenance(new() { HistoricalEntityRetentionDays = 10, OrphanPosterRetentionDays = 40 });
        var shorterEntityGrace = await worker.RunCycleAsync();
        Assert.True(shorterEntityGrace.DryRun);
        Assert.Equal(1, shorterEntityGrace.Cleanup.EntityCandidates);
        Assert.Equal(0, shorterEntityGrace.Cleanup.PosterCandidates);

        c.Settings.SaveMaintenance(new() { HistoricalEntityRetentionDays = 40, OrphanPosterRetentionDays = 10 });
        var shorterPosterGrace = await worker.RunCycleAsync();
        Assert.True(shorterPosterGrace.DryRun);
        Assert.Equal(40, shorterPosterGrace.Cleanup.HistoricalEntityRetentionDays);
        Assert.Equal(10, shorterPosterGrace.Cleanup.OrphanPosterRetentionDays);
        Assert.Equal(0, shorterPosterGrace.Cleanup.EntityCandidates);
        Assert.Equal(1, shorterPosterGrace.Cleanup.PosterCandidates);
        Assert.Equal(1, shorterPosterGrace.Cleanup.ProtectionReasons["entity:release"]);
        Assert.Equal(1, shorterPosterGrace.Cleanup.ProtectionReasons["entity:manual_correction"]);
        Assert.Equal(1, shorterPosterGrace.Cleanup.ProtectionReasons["entity:unknown_provenance"]);
        Assert.Equal(1, shorterPosterGrace.Cleanup.ProtectionReasons["poster:database_reference"]);
        Assert.All(new[] { entity, linked, manual, legacy }, id => Assert.True(HistoryExists(c, id)));
        Assert.True(File.Exists(poster));
        Assert.True(File.Exists(referenced));
        Assert.Equal(before, BusinessSnapshot(c));

        var status = System.Text.Json.JsonSerializer.SerializeToElement(worker.GetStatus());
        Assert.Equal(40, status.GetProperty("historicalEntityRetentionDays").GetInt32());
        Assert.Equal(10, status.GetProperty("orphanPosterRetentionDays").GetInt32());
    }

    [Fact]
    public async Task AutomaticMaintenance_BoundedWindowsAdvancePastProtectedCandidatesAndSurviveRestart()
    {
        using var c = new RetentionTestContext();
        for (var i = 0; i < 105; i++) AddHistoryEntity(c, $"protected-{i}", origin: "legacy_unknown");
        var eligible = AddHistoryEntity(c, "later eligible");
        for (var i = 0; i < 255; i++) AddHistoryFile(c, $"aaa-unknown-{i:D4}.jpg");
        var later = AddHistoryFile(c, "tmdb-499-w500.jpg");
        for (var i = 0; i < 255; i++) c.CreateStoreDirectory($"rawg-{i:D4}");
        var first = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(100, first.EntitiesExamined);
        Assert.Equal(0, first.Cleanup.EntityCandidates);
        Assert.Equal(250, first.Cleanup.PostersScanned);
        Assert.Equal(250, first.Cleanup.StoresScanned);
        var checkpoint = c.Releases.ReadHistoryMaintenance<HistoryMaintenanceState>("cursor")!;
        Assert.True(checkpoint.AfterEntity > 0);
        Assert.NotNull(checkpoint.AfterPoster); Assert.NotNull(checkpoint.AfterStore);
        // A new worker instance reads durable cursors, not process-local enumerators.
        var second = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(6, second.EntitiesExamined);
        Assert.Equal(1, second.Cleanup.EntityCandidates);
        Assert.Equal(6, second.Cleanup.PostersScanned);
        Assert.Equal(1, second.Cleanup.PosterCandidates);
        Assert.Equal(5, second.Cleanup.StoresScanned);
        Assert.True(HistoryExists(c, eligible)); Assert.True(File.Exists(later));
        var reset = c.Releases.ReadHistoryMaintenance<HistoryMaintenanceState>("cursor")!;
        Assert.Equal(0, reset.AfterEntity); Assert.Null(reset.AfterPoster); Assert.Null(reset.AfterStore);
    }

    [Fact]
    public async Task AutomaticMaintenance_ExplicitOptInDeletesOnlyEligibleAndDoesNotLogCandidates()
    {
        using var c = new RetentionTestContext();
        var automatic = AddHistoryEntity(c, "automatic");
        var legacy = AddHistoryEntity(c, "legacy", origin: "legacy_unknown");
        var manual = AddHistoryEntity(c, "manual", origin: "manual");
        var file = AddHistoryFile(c, "tmdb-401-w500.jpg");
        var store = c.CreateStoreDirectory("rawg-401");
        EnableAutomaticPurge(c);
        var report = await MaintenanceWorker(c).RunCycleAsync();
        Assert.False(report.DryRun);
        Assert.Equal(1, report.Cleanup.EntitiesDeleted);
        Assert.Equal(1, report.Cleanup.PostersDeleted);
        Assert.Equal(1, report.StoresDeleted);
        Assert.False(HistoryExists(c, automatic));
        Assert.True(HistoryExists(c, legacy)); Assert.True(HistoryExists(c, manual));
        Assert.False(File.Exists(file)); Assert.False(Directory.Exists(store));
        using var conn = c.Db.Open();
        Assert.Equal(0, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM activity_log"));
    }

    [Fact]
    public async Task AutomaticMaintenance_EntityAndPosterDeletionLimitsAreBounded()
    {
        using var c = new RetentionTestContext();
        for (var i = 0; i < 110; i++) AddHistoryEntity(c, $"automatic-{i}");
        for (var i = 0; i < 260; i++) AddHistoryFile(c, $"tmdb-{410000 + i}-w500.jpg");
        EnableAutomaticPurge(c);
        var first = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(100, first.Cleanup.EntitiesDeleted);
        Assert.Equal(100, first.Cleanup.PostersDeleted); // existing collector's attempt cap
        Assert.Equal(100, first.Cleanup.PostersScanned);
        Assert.Equal(150, first.Cleanup.PosterAttemptLimitDeferrals);
        Assert.Equal("tmdb-410099-w500.jpg", c.Releases.ReadHistoryMaintenance<HistoryMaintenanceState>("cursor")!.AfterPoster);
        var second = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(100, second.Cleanup.PostersDeleted);
        Assert.False(File.Exists(Path.Combine(c.Posters.PostersDirPath, "tmdb-410100-w500.jpg")));
        Assert.True(first.DeferredItems > 0);
        for (var i = 0; i < 4; i++) await MaintenanceWorker(c).RunCycleAsync();
        using var conn = c.Db.Open();
        Assert.Equal(0, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM media_entities"));
        Assert.Empty(Directory.EnumerateFiles(c.Posters.PostersDirPath));
    }

    [Fact]
    public async Task AutomaticMaintenance_ExpiredReleasesReleaseResourcesOnlyAfterLastOwnerAndGrace()
    {
        using var c = new RetentionTestContext();
        var clock = new MaintenanceClock();
        const string exclusiveName = "tmdb-301-w500.jpg";
        const string sharedName = "tmdb-movie-400-v2-0123456789abcdef0123456789abcdef.jpg";
        const string recentName = "rawg-501-v2-0123456789abcdef0123456789abcdef.jpg";
        var exclusive = AddHistoryFile(c, exclusiveName);
        var temporary = AddHistoryFile(c, "tmdb-tv-401-v2-0123456789abcdef0123456789abcdef.jpg.tmp");
        var shared = AddHistoryFile(c, sharedName);
        var recent = AddHistoryFile(c, recentName, recent: true);
        var manual = AddHistoryFile(c, "tmdb-999-manual.jpg");
        var store = c.CreateStoreDirectory("tmdb-movie-400");
        var entity = AddHistoryEntity(c, "shared entity", sharedName);
        var old = clock.GetUtcNow().AddDays(-31).ToUnixTimeSeconds();
        var current = clock.GetUtcNow().ToUnixTimeSeconds();
        c.CreateRelease("exclusive", old, exclusiveName);
        c.CreateRelease("recent poster", old, recentName);
        c.CreateRelease("manual poster", old, Path.GetFileName(manual));
        var expiredShared = c.CreateRelease("expired shared", old, sharedName, "tmdb-movie-400");
        var liveShared = c.CreateRelease("live shared", current, sharedName, "tmdb-movie-400");
        using var db = c.Db.Open();
        db.Execute("""
            UPDATE media_entities SET poster_store_dir='tmdb-movie-400' WHERE id=@entity;
            UPDATE releases SET entity_id=@entity WHERE id IN (@expiredShared,@liveShared);
            """, new { entity, expiredShared, liveShared });
        c.Settings.SaveMaintenance(new() { AutomaticReleaseExpirationEnabled = true, AutomaticHistoryPurgeEnabled = true });

        // Start with expiration so the same cycle can observe the new orphans.
        c.Releases.SaveHistoryMaintenance("cursor", new HistoryMaintenanceState { NextPhase = 5 });
        var first = await MaintenanceWorker(c, clock).RunCycleAsync();
        Assert.Equal(3, first.ReleasesDeleted);
        Assert.Equal(2, first.Cleanup.PostersDeleted);
        Assert.False(File.Exists(exclusive));
        Assert.False(File.Exists(temporary));
        Assert.True(File.Exists(shared));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(manual));
        Assert.True(Directory.Exists(store));
        Assert.Null(db.QuerySingle<long?>("SELECT orphaned_at_ts FROM media_entities WHERE id=@entity", new { entity }));

        db.Execute("UPDATE releases SET published_at_ts=@old WHERE id=@liveShared", new { old, liveShared });
        var second = await MaintenanceWorker(c, clock).RunCycleAsync();
        Assert.Equal(1, second.ReleasesDeleted);
        Assert.True(db.QuerySingle<long>("SELECT orphaned_at_ts FROM media_entities WHERE id=@entity", new { entity }) >= current);
        Assert.True(File.Exists(shared));
        Assert.True(Directory.Exists(store));
        Assert.True(HistoryExists(c, entity));

        clock.Advance(TimeSpan.FromDays(31));
        var third = await MaintenanceWorker(c, clock).RunCycleAsync();
        Assert.Equal(1, third.Cleanup.EntitiesDeleted);
        // The rotating traversal can inspect resources before the entity phase.
        var fourth = await MaintenanceWorker(c, clock).RunCycleAsync();
        Assert.Equal(2, third.Cleanup.PostersDeleted + fourth.Cleanup.PostersDeleted);
        Assert.Equal(1, third.StoresDeleted + fourth.StoresDeleted);
        Assert.False(File.Exists(shared));
        Assert.False(File.Exists(recent));
        Assert.False(Directory.Exists(store));
        Assert.True(File.Exists(manual));
        Assert.Empty(db.Query("PRAGMA foreign_key_check"));
    }

    [Fact]
    public async Task AutomaticMaintenance_PosterFailureIsCountedAndRetriedByNextSweep()
    {
        var fileStore = new RetryPosterFileStore();
        using var c = new RetentionTestContext(fileStore);
        var file = AddHistoryFile(c, "tmdb-302-w500.jpg");
        EnableAutomaticPurge(c);
        var first = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(1, first.Cleanup.PosterDeleteFailures);
        Assert.Equal(0, first.Cleanup.ReclaimedBytes);
        Assert.True(File.Exists(file));

        var size = new FileInfo(file).Length;
        var second = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(1, second.Cleanup.PostersDeleted);
        Assert.Equal(size, second.Cleanup.ReclaimedBytes);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task AutomaticMaintenance_InterruptedPosterResumesFromPersistedCursor()
    {
        using var c = new RetentionTestContext();
        var firstFile = AddHistoryFile(c, "tmdb-303-w500.jpg");
        var secondFile = AddHistoryFile(c, "tmdb-304-w500.jpg");
        EnableAutomaticPurge(c);
        using var stop = new CancellationTokenSource();
        c.Service.HistoryFaultPoint = point =>
        {
            if (point == "after-maintenance-poster")
            {
                stop.Cancel();
                stop.Token.ThrowIfCancellationRequested();
            }
        };
        var first = await MaintenanceWorker(c).RunCycleAsync(stop.Token);
        Assert.True(first.Interrupted);
        Assert.Equal(1, first.Cleanup.PostersDeleted);
        Assert.False(File.Exists(firstFile));
        Assert.True(File.Exists(secondFile));
        c.Service.HistoryFaultPoint = null;
        var second = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(1, second.Cleanup.PostersDeleted);
        Assert.False(File.Exists(secondFile));
    }

    private sealed class RetryPosterFileStore : Feedarr.Api.Services.Posters.IPosterFileStore
    {
        private bool _shouldFail = true;
        public bool Exists(string fullPath) => File.Exists(fullPath);

        public void Delete(string fullPath)
        {
            if (_shouldFail)
            {
                _shouldFail = false;
                throw new IOException("simulated transient delete failure");
            }
            File.Delete(fullPath);
        }
    }

    [Fact]
    public async Task AutomaticMaintenance_SharesManualLockAndBackupRestoreGate()
    {
        using var c = new RetentionTestContext();
        AddHistoryEntity(c, "eligible"); EnableAutomaticPurge(c);
        Assert.True(c.MaintenanceLock.TryEnter());
        try { Assert.Equal("maintenance_busy", (await MaintenanceWorker(c).RunCycleAsync()).DeferredReason); }
        finally { c.MaintenanceLock.Release(); }
        await c.Coordinator.RunExclusiveAsync("restore-configuration", null, async _ =>
        {
            Assert.Equal("backup_or_restore_busy", (await MaintenanceWorker(c).RunCycleAsync()).DeferredReason);
            Assert.IsType<ConflictObjectResult>(c.CreateMaintenanceController().CleanupPosters(c.Service));
            return true;
        });
        Assert.Equal(1, (await MaintenanceWorker(c).RunCycleAsync()).Cleanup.EntitiesDeleted);
    }

    [Fact]
    public async Task AutomaticMaintenance_ExcludesOtherAutomaticAndManualExecutions()
    {
        using var c = new RetentionTestContext();
        AddHistoryEntity(c, "eligible"); EnableAutomaticPurge(c);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        c.Service.HistoryFaultPoint = point =>
        {
            if (point != "before-entity-revalidation") return;
            started.TrySetResult();
            finish.Task.GetAwaiter().GetResult();
        };
        var worker = MaintenanceWorker(c);
        var running = Task.Run(() => worker.RunCycleAsync());
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("maintenance_busy", (await MaintenanceWorker(c).RunCycleAsync()).DeferredReason);
            Assert.IsType<ConflictObjectResult>(c.CreateMaintenanceController().CleanupPosters(c.Service));
            Assert.IsType<ConflictObjectResult>(await c.CreateMaintenanceController().HistoryCleanup(c.Service, new(), default));
            var restore = c.Coordinator.RunExclusiveAsync("restore-configuration", null, _ => Task.FromResult(true));
            Assert.False(restore.IsCompleted);
            finish.TrySetResult();
            Assert.Equal(1, (await running.WaitAsync(TimeSpan.FromSeconds(5))).Cleanup.EntitiesDeleted);
            Assert.True(await restore.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally { finish.TrySetResult(); await running; }
    }

    [Fact]
    public async Task AutomaticMaintenance_ActivePublicationDefersThenRecovers()
    {
        using var c = new RetentionTestContext();
        var entity = AddHistoryEntity(c, "eligible");
        var file = AddHistoryFile(c, "tmdb-402-w500.jpg");
        var store = c.CreateStoreDirectory("rawg-402");
        EnableAutomaticPurge(c);
        using (await c.Releases.PosterLifecycle.EnterPublicationAsync(default))
        {
            var report = await MaintenanceWorker(c).RunCycleAsync();
            Assert.True(report.Cleanup.PublicationBusy);
            Assert.True(report.DeferredItems > 0);
            Assert.True(HistoryExists(c, entity)); Assert.True(File.Exists(file)); Assert.True(Directory.Exists(store));
        }
        var retry = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(1, retry.Cleanup.EntitiesDeleted);
        Assert.Equal(1, retry.Cleanup.PostersDeleted);
        Assert.Equal(1, retry.StoresDeleted);
    }

    [Fact]
    public async Task AutomaticMaintenance_BusyStoreDoesNotBlockUnrelatedCandidates()
    {
        using var c = new RetentionTestContext();
        c.CreateStoreDirectory("rawg-a"); var second = c.CreateStoreDirectory("rawg-b");
        EnableAutomaticPurge(c);
        var gate = c.Posters.GetStoreLock("rawg-a");
        await gate.WaitAsync();
        try
        {
            var report = await MaintenanceWorker(c).RunCycleAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(report.DeferredItems == 1, System.Text.Json.JsonSerializer.Serialize(report));
            Assert.Equal(1, report.StoresDeleted);
            Assert.False(Directory.Exists(second));
        }
        finally { gate.Release(); }
        Assert.Equal(1, (await MaintenanceWorker(c).RunCycleAsync()).StoresDeleted);
    }

    [Fact]
    public async Task AutomaticMaintenance_InterruptionAfterCommitReplaysSafelyAndReleasesLocks()
    {
        using var c = new RetentionTestContext();
        for (var i = 0; i < 15; i++) AddHistoryEntity(c, $"eligible-{i}");
        EnableAutomaticPurge(c);
        using var stop = new CancellationTokenSource();
        c.Service.HistoryFaultPoint = point =>
        {
            if (point == "after-maintenance-entity-batch") { stop.Cancel(); stop.Token.ThrowIfCancellationRequested(); }
        };
        Assert.True((await MaintenanceWorker(c).RunCycleAsync(stop.Token)).Interrupted);
        using (var conn = c.Db.Open()) Assert.Equal(5, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM media_entities"));
        c.Service.HistoryFaultPoint = null;
        Assert.Equal(5, (await MaintenanceWorker(c).RunCycleAsync()).Cleanup.EntitiesDeleted);
        Assert.True(c.MaintenanceLock.TryEnter()); c.MaintenanceLock.Release();
    }

    [Fact]
    public async Task AutomaticMaintenance_BudgetIsCooperativeAndRotatesPriorityOnRestart()
    {
        using var c = new RetentionTestContext();
        var file = AddHistoryFile(c, "tmdb-403-w500.jpg");
        var store = c.CreateStoreDirectory("rawg-403");
        EnableAutomaticPurge(c);
        var clock = new MaintenanceClock();
        c.Service.HistoryFaultPoint = point => { if (point == "before-poster-revalidation") clock.Advance(TimeSpan.FromSeconds(31)); };
        var report = await MaintenanceWorker(c, clock).RunCycleAsync();
        Assert.True(report.BudgetExpired, System.Text.Json.JsonSerializer.Serialize(report));
        Assert.Equal("time_budget", report.DeferredReason);
        Assert.True(File.Exists(file)); Assert.True(Directory.Exists(store));
        Assert.Equal(2, c.Releases.ReadHistoryMaintenance<HistoryMaintenanceState>("cursor")!.NextPhase);
        c.Service.HistoryFaultPoint = null;
        var resumed = await MaintenanceWorker(c, clock).RunCycleAsync();
        Assert.Equal(1, resumed.StoresDeleted); Assert.Equal(1, resumed.Cleanup.PostersDeleted);
    }

    [Fact]
    public async Task AutomaticMaintenance_SchedulesFiveMinutesThenHourlyAndHonorsPersistedNextRun()
    {
        using var c = new RetentionTestContext();
        var clock = new MaintenanceClock();
        var worker = MaintenanceWorker(c, clock);
        Assert.Equal(clock.GetUtcNow() + TimeSpan.FromMinutes(5), worker.InitialRunAt());
        await worker.StartAsync(default);
        try
        {
            // .NET 10 starts ExecuteAsync in the background. Wait for its initial timer
            // before advancing the clock, so the five minutes are measured from startup.
            await clock.WaitForTimerAsync(TimeSpan.FromMinutes(5));
            clock.Advance(TimeSpan.FromMinutes(4));
            Assert.Null(c.Releases.ReadHistoryMaintenance<HistoryMaintenanceReport>("report"));
            clock.Advance(TimeSpan.FromMinutes(1));
            await WaitForMaintenanceReport(c, report => report.StartedAt == clock.GetUtcNow());
            var first = c.Releases.ReadHistoryMaintenance<HistoryMaintenanceReport>("report")!;
            Assert.Equal(first.StartedAt + TimeSpan.FromHours(1), first.NextRunAt);
            Assert.Equal(first.NextRunAt, MaintenanceWorker(c, clock).InitialRunAt());
            await clock.WaitForTimerAsync(TimeSpan.FromHours(1));
            clock.Advance(TimeSpan.FromMinutes(59));
            Assert.Equal(first.StartedAt, c.Releases.ReadHistoryMaintenance<HistoryMaintenanceReport>("report")!.StartedAt);
            clock.Advance(TimeSpan.FromMinutes(1));
            await WaitForMaintenanceReport(c, report => report.StartedAt > first.StartedAt);
        }
        finally { await worker.StopAsync(default); worker.Dispose(); }
    }

    private static async Task WaitForMaintenanceReport(RetentionTestContext c, Func<HistoryMaintenanceReport, bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            if (c.Releases.ReadHistoryMaintenance<HistoryMaintenanceReport>("report") is { } report && predicate(report)) return;
            await Task.Delay(10, timeout.Token);
        }
    }

    private sealed class MaintenanceClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;
        private readonly List<ClockTimer> _timers = [];
        private readonly Channel<TimeSpan> _createdTimers = Channel.CreateUnbounded<TimeSpan>();
        public override DateTimeOffset GetUtcNow() => _now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _now.Ticks;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ClockTimer(this, callback, state);
            lock (_timers) _timers.Add(timer);
            timer.Change(dueTime, period);
            _createdTimers.Writer.TryWrite(dueTime);
            return timer;
        }
        internal async Task WaitForTimerAsync(TimeSpan expected)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (await _createdTimers.Reader.ReadAsync(timeout.Token) != expected)
            {
                // A maintenance cycle can also allocate its own budget timer.
            }
        }

        internal void Advance(TimeSpan amount)
        {
            List<ClockTimer> due;
            lock (_timers)
            {
                _now += amount;
                due = _timers.Where(timer => timer.Due <= _now).ToList();
                foreach (var timer in due) timer.Due = timer.Period == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : _now + timer.Period;
            }
            foreach (var timer in due) timer.Fire();
        }
        private sealed class ClockTimer(MaintenanceClock clock, TimerCallback callback, object? state) : ITimer
        {
            internal DateTimeOffset Due = DateTimeOffset.MaxValue;
            internal TimeSpan Period;
            private bool _disposed;
            internal void Fire() { if (!_disposed) callback(state); }
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (clock._timers)
                {
                    if (_disposed) return false;
                    Period = period;
                    Due = dueTime == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : clock._now + dueTime;
                    return true;
                }
            }
            public void Dispose() { lock (clock._timers) { _disposed = true; clock._timers.Remove(this); } }
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
}
