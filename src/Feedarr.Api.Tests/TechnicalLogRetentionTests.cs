using Dapper;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Services;

namespace Feedarr.Api.Tests;

public sealed partial class RetentionServiceTests
{
    private static long TechnicalLog(RetentionTestContext c, int days = 100, string message = "Sync OK", bool marked = true, string type = "sync")
    {
        using var conn = c.Db.Open();
        return conn.ExecuteScalar<long>("""
            INSERT INTO activity_log(source_id,level,event_type,message,data_json,created_at_ts)
            VALUES(@source,'info',@type,@message,@data,@age) RETURNING id
            """, new { source = c.SourceId, type, message, data = marked ? "{\"retentionClass\":\"technical-sync-v1\"}" : "{}", age = DateTimeOffset.UtcNow.AddDays(-days).ToUnixTimeSeconds() });
    }

    [Fact]
    public async Task TechnicalLogs_DefaultNinetyDaysAndSimulationKeepAllBusinessData()
    {
        using var c = new RetentionTestContext();
        TechnicalLog(c); TechnicalLog(c, days: 89);
        var before = BusinessSnapshot(c);
        var report = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(90, report.TechnicalLogRetentionDays);
        Assert.Equal(2, report.LogsExamined);
        Assert.Equal(1, report.LogsEligible);
        Assert.Equal(0, report.LogsDeleted);
        Assert.Equal(before, BusinessSnapshot(c));
    }

    [Fact]
    public async Task TechnicalLogs_RecognizedTechnicalOnly_ManualUnknownDependenciesAndRecentAreProtected()
    {
        using var c = new RetentionTestContext();
        var eligible = TechnicalLog(c);
        var manual = TechnicalLog(c, message: "Manual correction for release");
        var legacy = TechnicalLog(c, marked: false);
        var otherType = TechnicalLog(c, type: "poster_fetch");
        var fresh = TechnicalLog(c, days: 10);
        var dependency = TechnicalLog(c);
        using var conn = c.Db.Open();
        conn.Execute("CREATE TABLE trace_bookmarks(activity_log_id INTEGER REFERENCES activity_log(id)); INSERT INTO trace_bookmarks VALUES(@dependency)", new { dependency });
        EnableAutomaticPurge(c);
        var report = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(1, report.LogsDeleted);
        Assert.Equal(1, report.TechnicalLogClassification["manual_or_durable_trace"]);
        Assert.Equal(1, report.TechnicalLogClassification["business_dependency"]);
        Assert.Equal(0, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM activity_log WHERE id=@eligible", new { eligible }));
        Assert.Equal(5, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM activity_log WHERE id IN @ids", new { ids = new[] { manual, legacy, otherType, fresh, dependency } }));
    }

    [Fact]
    public async Task TechnicalLogs_UnknownColumnAndLateCorrectionAreRevalidated()
    {
        using var c = new RetentionTestContext();
        var unknown = TechnicalLog(c);
        var late = TechnicalLog(c);
        using var conn = c.Db.Open();
        conn.Execute("ALTER TABLE activity_log ADD COLUMN future_proof TEXT; UPDATE activity_log SET future_proof='preserve' WHERE id=@unknown", new { unknown });
        EnableAutomaticPurge(c);
        c.Service.HistoryFaultPoint = point =>
        {
            if (point == "before-log-revalidation") conn.Execute("UPDATE activity_log SET message='Correction manuelle' WHERE id=@late", new { late });
        };
        var report = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(0, report.LogsDeleted);
        Assert.Equal(1, report.TechnicalLogClassification["unknown_data"]);
        Assert.Equal(2, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM activity_log"));
    }

    [Fact]
    public async Task TechnicalLogs_AdvancePastProtectedPrefixAndResumeAfterInterruption()
    {
        using var c = new RetentionTestContext();
        using var conn = c.Db.Open();
        conn.Execute("""
            WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x+1 FROM n WHERE x<500)
            INSERT INTO activity_log(level,event_type,message,created_at_ts) SELECT 'info','manual','Keep',1 FROM n
            """);
        for (var i = 0; i < 75; i++) TechnicalLog(c);
        EnableAutomaticPurge(c);
        var first = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(500, first.LogsExamined); Assert.Equal(0, first.LogsDeleted);
        using var stop = new CancellationTokenSource();
        c.Service.HistoryFaultPoint = point => { if (point == "after-maintenance-log-batch") { stop.Cancel(); stop.Token.ThrowIfCancellationRequested(); } };
        Assert.True((await MaintenanceWorker(c).RunCycleAsync(stop.Token)).Interrupted);
        Assert.Equal(525, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM activity_log"));
        c.Service.HistoryFaultPoint = null;
        Assert.Equal(25, (await MaintenanceWorker(c).RunCycleAsync()).LogsDeleted);
        Assert.Equal(500, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM activity_log"));
    }

    [Fact]
    public async Task TechnicalLogs_ConfigurableRetentionAndCooperativeBudget()
    {
        using var c = new RetentionTestContext();
        TechnicalLog(c, days: 100);
        var settings = c.Settings.GetMaintenance(new());
        settings.TechnicalLogRetentionDays = 180; settings.AutomaticHistoryPurgeEnabled = true;
        c.Settings.SaveMaintenance(settings);
        Assert.Equal(0, (await MaintenanceWorker(c).RunCycleAsync()).LogsDeleted);
        settings.TechnicalLogRetentionDays = 30; c.Settings.SaveMaintenance(settings);
        var clock = new MaintenanceClock();
        c.Service.HistoryFaultPoint = point => { if (point == "before-log-revalidation") clock.Advance(TimeSpan.FromSeconds(31)); };
        var report = await MaintenanceWorker(c, clock).RunCycleAsync();
        Assert.True(report.BudgetExpired); Assert.Equal(0, report.LogsDeleted);
        c.Service.HistoryFaultPoint = null;
        Assert.Equal(1, (await MaintenanceWorker(c).RunCycleAsync()).LogsDeleted);
    }

    [Fact]
    public async Task Maintenance_LongTermGrowthKeepsDurableTracesAndBoundsEveryCycle()
    {
        using var c = new RetentionTestContext();
        using var conn = c.Db.Open();
        // Eight years of synthetic technical activity; durable traces are separate.
        conn.Execute("""
            WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x+1 FROM n WHERE x<3200)
            INSERT INTO activity_log(source_id,level,event_type,message,data_json,created_at_ts)
            SELECT @source,'info','sync','Sync OK','{"retentionClass":"technical-sync-v1"}',unixepoch()-86400*(100+x%2800) FROM n;
            WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x+1 FROM n WHERE x<80)
            INSERT INTO activity_log(source_id,level,event_type,message,created_at_ts)
            SELECT @source,'info','manual','Historical correction',1 FROM n;
            """, new { source = c.SourceId });
        EnableAutomaticPurge(c);
        var deleted = 0;
        for (var i = 0; i < 10; i++)
        {
            var cycle = await MaintenanceWorker(c).RunCycleAsync();
            Assert.InRange(cycle.LogsExamined, 0, 500);
            Assert.InRange(cycle.PhysicalCandidatesExamined, 0, 500);
            Assert.InRange(cycle.EntitiesExamined, 0, 100);
            deleted += cycle.LogsDeleted;
        }
        Assert.Equal(3200, deleted);
        Assert.Equal(80, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM activity_log"));
        Assert.Equal(2, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM app_settings WHERE key LIKE 'history_maintenance_%'"));
    }

    [Fact]
    public void SqliteStorage_MetricsAreReadOnlyAndReusableBytesAreLogical()
    {
        using var c = new RetentionTestContext();
        using (var conn = c.Db.Open())
        {
            conn.Execute("CREATE TABLE metric_fixture(payload TEXT); INSERT INTO metric_fixture SELECT hex(randomblob(200000)); DELETE FROM metric_fixture;");
        }
        var before = HistorySnapshot(Path.GetDirectoryName(c.Db.DbPath)!);
        var metrics = c.Releases.ReadSqliteStorage();
        Assert.True(metrics.PageCount > 0); Assert.True(metrics.PageSize > 0);
        Assert.True(metrics.FreelistCount > 0);
        Assert.Equal(metrics.FreelistCount * metrics.PageSize, metrics.ReusableBytes);
        Assert.Equal(new FileInfo(c.Db.DbPath).Length, metrics.DatabaseBytes);
        Assert.Equal(before.OrderBy(row => row.Key), HistorySnapshot(Path.GetDirectoryName(c.Db.DbPath)!).OrderBy(row => row.Key));
    }

    [Fact]
    public void TechnicalSyncWriter_MarksTechnicalRowsWithoutLosingExistingData()
    {
        using var c = new RetentionTestContext();
        c.Activity.AddTechnicalSync(c.SourceId, "info", "Sync OK", "{\"elapsedMs\":42}");
        using var conn = c.Db.Open();
        var json = Assert.IsType<string>(conn.ExecuteScalar<string>("SELECT data_json FROM activity_log"));
        using var data = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(42, data.RootElement.GetProperty("elapsedMs").GetInt32());
        Assert.Equal("technical-sync-v1", data.RootElement.GetProperty("retentionClass").GetString());
    }    [Fact]
    public async Task Maintenance_RereadsRestoreResetOptInsUnderOperationGate()
    {
        using var c = new RetentionTestContext();
        var entity = AddHistoryEntity(c, "preserve after restore");
        TechnicalLog(c);
        EnableAutomaticPurge(c);
        c.Service.HistoryFaultPoint = point =>
        {
            if (point == "before-maintenance-operation-gate") c.Settings.SaveMaintenance(new());
        };
        var report = await MaintenanceWorker(c).RunCycleAsync();
        Assert.True(report.DryRun);
        Assert.Equal(0, report.LogsDeleted + report.Cleanup.EntitiesDeleted);
        Assert.True(HistoryExists(c, entity));
    }

    [Fact]
    public async Task Maintenance_ReportsDirectoryEnumerationCostWithoutExpandingCandidateWindow()
    {
        using var c = new RetentionTestContext();
        for (var i = 0; i < 1000; i++) c.CreatePosterFile($"unknown-{i:D4}.jpg");
        var report = await MaintenanceWorker(c).RunCycleAsync();
        Assert.Equal(1000, report.DirectoryNamesEnumerated);
        Assert.Equal(250, report.Cleanup.PostersScanned);
        Assert.Equal(250, report.PhysicalCandidatesExamined);
        Assert.True(report.DirectoryEnumerationMs >= 0);
        Assert.Equal(0, report.Cleanup.PostersDeleted);
    }

    [Fact]
    public async Task ManualHistoryDryRun_PreviewsLogsWithoutAdvancingStateOrChangingBytes()
    {
        using var c = new RetentionTestContext();
        TechnicalLog(c);
        var before = HistorySnapshot(Path.GetDirectoryName(c.Db.DbPath)!);
        var result = await c.Service.CleanupHistoryAsync(new());
        Assert.NotNull(result.TechnicalLogsPreview);
        Assert.Equal(90, result.TechnicalLogsPreview.RetentionDays);
        Assert.Equal(1, result.TechnicalLogsPreview.Eligible);
        Assert.Equal(before.OrderBy(row => row.Key), HistorySnapshot(Path.GetDirectoryName(c.Db.DbPath)!).OrderBy(row => row.Key));
    }

    [Fact]
    public void NasReadonlyDiagnostics_RunOnFixtureWithoutChangingDatabaseBytes()
    {
        using var c = new RetentionTestContext();
        TechnicalLog(c);
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "docs", "diagnostics", "sqlite-maintenance-readonly.sql")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        var sql = File.ReadAllText(Path.Combine(directory.FullName, "docs", "diagnostics", "sqlite-maintenance-readonly.sql"));
        var before = HistorySnapshot(Path.GetDirectoryName(c.Db.DbPath)!);
        using (var conn = c.Releases.OpenHistoryRead())
        using (var grid = conn.QueryMultiple(sql))
        {
            var results = 0;
            while (!grid.IsConsumed) { grid.Read().AsList(); results++; }
            Assert.True(results >= 10);
        }
        Assert.Equal(before.OrderBy(row => row.Key), HistorySnapshot(Path.GetDirectoryName(c.Db.DbPath)!).OrderBy(row => row.Key));
    }


}
