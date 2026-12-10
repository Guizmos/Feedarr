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
        var (postersPurged, failedPosterDeletes) = CleanupOrphanPosters(result.PosterFiles);
        var (storeDirsPurged, failedStoreDeletes) = CleanupOrphanStoreDirs(result.StoreDirs);
        if (storeDirsPurged > 0 || failedStoreDeletes > 0)
        {
            _log.LogInformation(
                "Poster store retention cleanup completed storeDirsPurged={StoreDirsPurged} failedStoreDeletes={FailedStoreDeletes}",
                storeDirsPurged,
                failedStoreDeletes);
        }

        return (result, postersPurged, failedPosterDeletes + failedStoreDeletes);
    }

    private (int purged, int failedDeletes) CleanupOrphanPosters(IEnumerable<string> posterFiles)
    {
        if (posterFiles is null) return (0, 0);
        if (_posters is null) return (0, 0);
        var unique = posterFiles
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (unique.Count == 0) return (0, 0);

        var pathResolver = new PosterPathResolver(_posters.PostersDirPath);
        var purged = 0;
        var failedDeletes = 0;
        var referencedPosters = _releases.GetReferencedPosterFiles(unique);

        foreach (var file in unique)
        {
            if (referencedPosters.Contains(file)) continue;

            if (!pathResolver.TryResolvePosterFile(file, out var full))
            {
                failedDeletes++;
                _log.LogWarning("Poster delete skipped for unsafe file={File}", file);
                continue;
            }

            try
            {
                using var lease = _releases.PosterLifecycle.TryEnterCollection();
                if (lease is null) continue;
                if (_releases.DeleteHistoryPosterIfUnreferenced(file, () =>
                {
                    if (_fileStore.Exists(full)) _fileStore.Delete(full);
                    if (_fileStore.Exists(full)) throw new IOException("Poster still exists after deletion");
                })) purged++;
            }
            catch (Exception ex)
            {
                failedDeletes++;
                _log.LogWarning(ex, "Poster delete failed file={File}", file);
            }
        }

        return (purged, failedDeletes);
    }

    private (int purged, int failedDeletes) CleanupOrphanStoreDirs(IEnumerable<string> candidateStoreDirs)
    {
        if (candidateStoreDirs is null) return (0, 0);
        if (_posters is null) return (0, 0);

        var unique = candidateStoreDirs
            .Where(dir => !string.IsNullOrWhiteSpace(dir))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (unique.Count == 0) return (0, 0);

        var purged = 0;
        var failedDeletes = 0;
        foreach (var dir in _releases.GetOrphanedStoreDirs(unique))
        {
            var result = _posters.CleanupOrphanedStoreDir(dir);
            if (result.Deleted) purged++;
            if (result.Failed) failedDeletes++;
        }

        return (purged, failedDeletes);
    }
}
