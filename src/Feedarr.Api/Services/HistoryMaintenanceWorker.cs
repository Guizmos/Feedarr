using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models.Settings;
using Feedarr.Api.Services.Backup;

namespace Feedarr.Api.Services;

public sealed class HistoryMaintenanceWorker : BackgroundService
{
    internal static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    internal static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);
    private readonly ReleaseRepository _releases;
    private readonly SettingsRepository _settings;
    private readonly RetentionService _retention;
    private readonly MaintenanceLockService _maintenance;
    private readonly BackupExecutionCoordinator _operations;
    private readonly ILogger<HistoryMaintenanceWorker> _log;
    private readonly TimeProvider _time;
    private readonly object _statusLock = new();
    private DateTimeOffset? _nextRun;
    private HistoryMaintenanceReport? _lastReport;

    public HistoryMaintenanceWorker(ReleaseRepository releases, SettingsRepository settings, RetentionService retention,
        MaintenanceLockService maintenance, BackupExecutionCoordinator operations,
        ILogger<HistoryMaintenanceWorker> log, TimeProvider? timeProvider = null)
    {
        _releases = releases;
        _settings = settings;
        _retention = retention;
        _maintenance = maintenance;
        _operations = operations;
        _log = log;
        _time = timeProvider ?? TimeProvider.System;
    }

    public object GetStatus()
    {
        DateTimeOffset? next;
        HistoryMaintenanceReport? last;
        lock (_statusLock) { next = _nextRun; last = _lastReport; }
        var settings = _settings.GetMaintenance(new());
        return new
        {
            automaticReleaseExpirationEnabled = settings.AutomaticReleaseExpirationEnabled,
            releaseRetentionDays = settings.ReleaseRetentionDays,
            automaticHistoryPurgeEnabled = settings.AutomaticHistoryPurgeEnabled,
            automaticDerivedStoreEvictionEnabled = settings.AutomaticDerivedStoreEvictionEnabled,
            technicalLogRetentionDays = settings.TechnicalLogRetentionDays,
            historicalEntityRetentionDays = settings.HistoricalEntityRetentionDays,
            orphanPosterRetentionDays = settings.OrphanPosterRetentionDays,
            logLimit = RetentionService.MaintenanceLogLimit,
            sqlite = _releases.ReadSqliteStorage(),
            initialDelaySeconds = InitialDelay.TotalSeconds,
            intervalSeconds = Interval.TotalSeconds,
            budgetSeconds = Budget.TotalSeconds,
            entityLimit = RetentionService.MaintenanceEntityLimit,
            posterAndStoreLimit = RetentionService.MaintenanceFileWindow * 2,
            nextRunAt = next,
            progress = _releases.ReadHistoryMaintenance<HistoryMaintenanceState>("cursor"),
            lastReport = last ?? _releases.ReadHistoryMaintenance<HistoryMaintenanceReport>("report")
        };
    }

    internal DateTimeOffset InitialRunAt()
    {
        var earliest = _time.GetUtcNow() + InitialDelay;
        var previous = _releases.ReadHistoryMaintenance<HistoryMaintenanceReport>("report");
        return previous?.NextRunAt > earliest ? previous.NextRunAt : earliest;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // No source/sync dependency. State is read after application migrations finish.
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                DateTimeOffset due;
                lock (_statusLock) { _nextRun ??= InitialRunAt(); due = _nextRun.Value; }
                var delay = due - _time.GetUtcNow();
                if (delay > TimeSpan.Zero) await Task.Delay(delay, _time, stoppingToken).ConfigureAwait(false);
                await RunCycleAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                // State corruption/persistence failure fails closed and retries hourly.
                lock (_statusLock) _nextRun = _time.GetUtcNow() + Interval;
                _log.LogWarning(ex, "History maintenance unavailable; retry scheduled");
            }
        }
    }

    internal async Task<HistoryMaintenanceReport> RunCycleAsync(CancellationToken stoppingToken = default)
    {
        var start = _time.GetUtcNow();
        var stamp = _time.GetTimestamp();
        var settings = _settings.GetMaintenance(new MaintenanceSettings());
        var dryRun = !settings.AutomaticHistoryPurgeEnabled;
        var report = new HistoryMaintenanceReport
        {
            StartedAt = start, NextRunAt = start + Interval, DryRun = dryRun,
            ReleaseExpirationDryRun = !settings.AutomaticReleaseExpirationEnabled,
            ReleaseRetentionDays = settings.ReleaseRetentionDays,
            TechnicalLogRetentionDays = settings.TechnicalLogRetentionDays,
            DerivedStoreEvictionDryRun = dryRun || !settings.AutomaticDerivedStoreEvictionEnabled,
            Cleanup = new HistoryCleanupReport
            {
                DryRun = dryRun,
                HistoricalEntityRetentionDays = settings.HistoricalEntityRetentionDays,
                OrphanPosterRetentionDays = settings.OrphanPosterRetentionDays,
                Scope = "Entity and file/store counts cover this bounded automatic window only; no global cache scan."
            }
        };
        lock (_statusLock) _nextRun = report.NextRunAt;
        using var deadline = new CancellationTokenSource(Budget, _time);
        using var ct = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, deadline.Token);
        var entered = _maintenance.TryEnter();
        try
        {
            if (!entered) report.DeferredReason = "maintenance_busy";
            else
            {
                _retention.HistoryFaultPoint?.Invoke("before-maintenance-operation-gate");
                var run = await _operations.TryRunExclusiveAsync("automatic-history-maintenance", token =>
                {
                    // Restore can have reset opt-ins since the initial status read.
                    // Read them again while restore is excluded by this very lease.
                    var current = _settings.GetMaintenance(new MaintenanceSettings());
                    report.DryRun = !current.AutomaticHistoryPurgeEnabled;
                    report.DerivedStoreEvictionDryRun = report.DryRun || !current.AutomaticDerivedStoreEvictionEnabled;
                    report.ReleaseExpirationDryRun = !current.AutomaticReleaseExpirationEnabled;
                    report.ReleaseRetentionDays = current.ReleaseRetentionDays;
                    report.TechnicalLogRetentionDays = current.TechnicalLogRetentionDays;
                    report.Cleanup = new HistoryCleanupReport
                    {
                        DryRun = report.DryRun,
                        HistoricalEntityRetentionDays = current.HistoricalEntityRetentionDays,
                        OrphanPosterRetentionDays = current.OrphanPosterRetentionDays,
                        Scope = "Entity and file/store counts cover this bounded automatic window only; no global cache scan."
                    };
                    var state = _releases.ReadHistoryMaintenance<HistoryMaintenanceState>("cursor") ?? new();
                    _retention.RunMaintenanceWindow(state, report,
                        () => _releases.SaveHistoryMaintenance("cursor", state), token);
                    return Task.FromResult(true);
                }, ct.Token).ConfigureAwait(false);
                if (!run.Entered) report.DeferredReason = "backup_or_restore_busy";
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested || stoppingToken.IsCancellationRequested)
        {
            report.BudgetExpired = deadline.IsCancellationRequested;
            report.Interrupted = stoppingToken.IsCancellationRequested;
            report.DeferredReason = report.BudgetExpired ? "time_budget" : "interrupted";
        }
        catch (Exception ex)
        {
            report.Cleanup.Errors++;
            report.DeferredReason = "cycle_error";
            _log.LogWarning(ex, "History maintenance cycle failed; checkpoints retained startedAt={StartedAt} entitiesExamined={EntitiesExamined} logsExamined={LogsExamined} errors={Errors}",
                report.StartedAt, report.EntitiesExamined, report.LogsExamined, report.Cleanup.Errors);
        }
        finally
        {
            if (entered) _maintenance.Release();
            report.Cleanup.EntitiesBefore = report.EntitiesExamined;
            report.Cleanup.EntitiesAfter = report.EntitiesExamined - report.Cleanup.EntitiesDeleted;
            report.Cleanup.ProtectedEntities = report.EntitiesExamined - report.Cleanup.EntityCandidates;
            report.CompletedAt = _time.GetUtcNow();
            report.DurationMs = _time.GetElapsedTime(stamp).TotalMilliseconds;
            lock (_statusLock) _lastReport = report;
        }
        // Separate from cursors: reporting a deferred attempt cannot overwrite a
        // manual run's progress. Two bounded operational rows, no activity_log events.
        _releases.SaveHistoryMaintenance("report", report);
        _log.LogInformation("History maintenance completed dryRun={DryRun} entities={Entities} posters={Posters} stores={Stores} errors={Errors} deferred={Deferred} elapsedMs={ElapsedMs}",
            report.DryRun, report.EntitiesExamined, report.Cleanup.PostersScanned, report.Cleanup.StoresScanned,
            report.Cleanup.Errors, report.DeferredReason, report.DurationMs);
        return report;
    }
}
