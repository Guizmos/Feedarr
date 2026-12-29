using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Services.Posters;

namespace Feedarr.Api.Services;

public sealed partial class RetentionService
{
    private readonly ReleaseRepository _releases;
    private readonly PosterFetchService? _posters;
    private readonly IPosterFileStore _fileStore;
    private readonly ILogger<RetentionService> _log;
    private readonly SettingsRepository? _settings;
    private readonly Feedarr.Api.Services.Backup.BackupExecutionCoordinator _historyCoordinator;

    public RetentionService(
        ReleaseRepository releases,
        PosterFetchService? posters,
        IPosterFileStore fileStore,
        ILogger<RetentionService> log,
        Feedarr.Api.Services.Backup.BackupExecutionCoordinator? historyCoordinator = null,
        SettingsRepository? settings = null)
    {
        _releases = releases;
        _posters = posters;
        _fileStore = fileStore;
        _log = log;
        _historyCoordinator = historyCoordinator ?? new();
        _settings = settings;
    }

    public (ReleaseRepository.RetentionResult result, int postersPurged, int failedDeletes) ApplyRetention(
        long sourceId,
        int perCatLimit,
        int globalLimit)
    {
        var result = _releases.ApplyRetention(sourceId, perCatLimit, globalLimit);
        if (_posters is null || result.PosterFiles.Count == 0 && result.StoreDirs.Count == 0)
            return (result, 0, 0);

        // A busy maintenance or restore leaves the candidates to the existing sweep.
        var cleanup = TryRunPosterMaintenance(() =>
        {
            var settings = _settings?.GetMaintenance(new()) ?? new();
            var report = new HistoryCleanupReport { OrphanPosterRetentionDays = settings.OrphanPosterRetentionDays };
            CleanupLegacyPosterFiles(_posters.PostersDirPath, result.PosterFiles, [],
                new(DryRun: false, Limit: MaintenancePosterAttemptLimit, ScanLimit: MaintenanceFileWindow),
                report, DateTimeOffset.UtcNow, CancellationToken.None, lookupReferences: true, audit: false);

            foreach (var dir in result.StoreDirs.Take(MaintenanceFileWindow))
            {
                using var lease = _releases.PosterLifecycle.TryEnterCollection();
                if (lease is null) break;
                if (_posters.CleanupOrphanedStoreDir(dir, tryLock: true).Failed) report.Errors++;
            }
            return report;
        });

        return (result, cleanup.Result?.PostersDeleted ?? 0, cleanup.Result?.Errors ?? 0);
    }
}
