using System.Text.RegularExpressions;
using Feedarr.Api.Models.Settings;
using Feedarr.Api.Services.Posters;

namespace Feedarr.Api.Services;

public sealed partial class RetentionService
{
    internal const string HistoryConfirmation = "RECLAIM_UNUSED_HISTORY";
    private static readonly Regex OwnedLegacyPoster = new(
        @"^(?:tmdb-[1-9][0-9]*-w500|(?:igdb|rawg)-[1-9][0-9]*-cover|tvmaze-[1-9][0-9]*-(?:original|medium)|(?:fanart|jikan|comicvine|theaudiodb)-[1-9][0-9]*|matching-v3-[0-9a-f]{32}-[0-9a-f]{32})\.(?:jpg|jpeg|png|webp)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex OwnedV3TemporaryPoster = new(
        @"\Amatching-v3-[0-9a-f]{32}-[0-9a-f]{32}\.(?:jpg|png|webp)\.tmp\z",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);
    internal Action<string>? HistoryFaultPoint { get; set; }

    public Task<HistoryCleanupReport> CleanupHistoryAsync(HistoryCleanupRequest request, CancellationToken ct = default)
    {
        if (request.Limit is < 1 or > 100 || request.ScanLimit is < 1 or > 5000 || request.TechnicalLogRetentionDays is < 1 or > 3650)
            throw new ArgumentException("Limit must be 1..100; scanLimit must be 1..5000.");
        if (_posters is null) throw new InvalidOperationException("Poster storage is unavailable.");
        if (request.DryRun) return Task.FromResult(CleanupHistoryCore(request, ct));
        if (request.Confirmation != HistoryConfirmation)
            throw new ArgumentException("Explicit history cleanup confirmation is required.");
        if (_historyCoordinator.GetState().IsBusy)
            throw new InvalidOperationException("Backup/restore operation in progress; retry later.");
        return _historyCoordinator.RunExclusiveAsync("history-cleanup", null,
            token => Task.FromResult(CleanupHistoryCore(request, token)), ct, blockSync: false);
    }

    private bool HistoryRestoreProtected()
        => _historyCoordinator.GetState().Operation == "restore-configuration";

    private HistoryCleanupReport CleanupHistoryCore(HistoryCleanupRequest request, CancellationToken ct)
    {
        var settings = _settings?.GetMaintenance(new()) ?? new MaintenanceSettings();
        var report = new HistoryCleanupReport
        {
            DryRun = request.DryRun, WindowAfterPoster = request.AfterPoster, WindowAfterStore = request.AfterStore,
            PublicationBusy = _releases.PosterLifecycle.HasPublications,
            HistoricalEntityRetentionDays = settings.HistoricalEntityRetentionDays,
            OrphanPosterRetentionDays = settings.OrphanPosterRetentionDays
        };
        if (!request.DryRun) _log.LogInformation("Explicit bounded history cleanup started limit={Limit}", request.Limit);
        var now = DateTimeOffset.UtcNow;
        var cutoff = now.AddDays(-report.HistoricalEntityRetentionDays).ToUnixTimeSeconds();
        var logDays = request.TechnicalLogRetentionDays ?? 90;
        var logs = _releases.TechnicalLogWindow(0, MaintenanceLogLimit, now.AddDays(-logDays).ToUnixTimeSeconds());
        report.TechnicalLogsPreview = new(logDays, logs.Count, logs.Count(row => row.Reason == "eligible"),
            logs.GroupBy(row => row.Reason).ToDictionary(group => group.Key, group => (long)group.Count()));
        var reasons = _releases.HistoryEntityCounts(cutoff);
        report.EntityClassification = reasons;
        report.CacheCohorts = _releases.HistoryCacheCohorts();
        report.DerivedStoreClassification = _releases.DerivedStoreCounts(now.AddDays(-DerivedStoreGraceDays).ToUnixTimeSeconds());
        report.EntitiesBefore = reasons.Values.Sum();
        report.EntityCandidates = reasons.GetValueOrDefault("eligible");
        report.ProtectedEntities = report.EntitiesBefore - report.EntityCandidates;
        foreach (var (reason, count) in reasons.Where(row => row.Key != "eligible")) report.ProtectionReasons["entity:" + reason] = count;
        var entities = _releases.HistoryEntityCandidates(cutoff, request.Limit);
        report.EntityBatchCandidates = entities.Count;
        var root = _posters!.PostersDirPath;
        if (Directory.Exists(root) && !PosterPathResolver.IsUnlinkedPath(root))
            throw new IOException("Symlink poster root is not eligible for cleanup.");
        foreach (var file in entities.Select(row => row.PosterFile).Where(file => !string.IsNullOrWhiteSpace(file)).Distinct(StringComparer.OrdinalIgnoreCase))
            if (new PosterPathResolver(root).TryResolvePosterFile(file!, out var path) && !File.Exists(path)) report.MissingPosterFiles++;

        report.RestoreProtected = HistoryRestoreProtected();
        if (!request.DryRun && !report.RestoreProtected)
        {
            foreach (var batch in entities.Chunk(10))
            {
                ct.ThrowIfCancellationRequested();
                using var lease = _releases.PosterLifecycle.TryEnterCollection();
                if (lease is null) { report.PublicationBusy = true; break; }
                if (HistoryRestoreProtected()) { report.RestoreProtected = true; break; }
                HistoryFaultPoint?.Invoke("before-entity-revalidation");
                try { report.EntitiesDeleted += _releases.DeleteHistoryEntities(batch.Select(row => row.Id).ToArray(), cutoff); }
                catch (Exception ex)
                {
                    report.Errors++;
                    _log.LogWarning(ex, "History entity cleanup batch failed; stopping this pass");
                    break;
                }
            }
        }
        var projected = request.DryRun && !report.RestoreProtected ? entities.Select(row => row.Id).ToArray() : [];
        var referenced = _releases.HistoryReferencedPosterFiles(projected);
        if (Directory.Exists(root))
        {
            if (!PosterPathResolver.IsUnlinkedPath(root))
                throw new IOException("Symlink poster root is not eligible for cleanup.");
            var files = HistoryPosterWindow(root, request.AfterPoster, request.ScanLimit, ct);
            CleanupLegacyPosterFiles(root, files.Take(request.ScanLimit), referenced, request, report, now, ct);
            if (files.Length > request.ScanLimit) report.NextPoster = files[request.ScanLimit - 1];
        }
        var storeRefs = _releases.HistoryStoreReferences();
        report.DeclaredStoreReferences = storeRefs.Count;
        var stores = storeRefs.GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Where(group => request.AfterStore is null || string.CompareOrdinal(group.Key, request.AfterStore) > 0)
            .OrderBy(group => group.Key, StringComparer.Ordinal).Take(request.ScanLimit + 1).ToArray();
        var resolver = new PosterStorePathResolver(_posters.PosterStoreDirPath);
        foreach (var store in stores.Take(request.ScanLimit))
        {
            ct.ThrowIfCancellationRequested();
            report.StoresScanned++;
            if (!resolver.TryResolveStoreDir(store.Key, out var full)) { report.Errors++; continue; }
            if (!Directory.Exists(full)) { report.MissingStoreDirectories++; report.MissingStoreReferenceRows += store.Count(); }
        }
        if (stores.Length > request.ScanLimit) report.NextStore = stores[request.ScanLimit - 1].Key;
        report.EntitiesAfter = request.DryRun ? report.EntitiesBefore : _releases.HistoryEntityCounts(cutoff).Values.Sum();
        if (!request.DryRun) _log.LogInformation("History cleanup entities={Entities} posters={Posters} bytes={Bytes} errors={Errors}",
            report.EntitiesDeleted, report.PostersDeleted, report.ReclaimedBytes, report.Errors);
        return report;
    }

    // Shared by explicit history cleanup and the legacy maintenance endpoint.
    // This never deletes entities or clears references to manufacture an orphan.
    internal HistoryCleanupReport CleanupLegacyPosters(CancellationToken ct = default)
    {
        if (_posters is null) throw new InvalidOperationException("Poster storage is unavailable.");
        var root = _posters.PostersDirPath;
        var settings = _settings?.GetMaintenance(new()) ?? new MaintenanceSettings();
        var report = new HistoryCleanupReport
        {
            DryRun = false, RestoreProtected = HistoryRestoreProtected(),
            HistoricalEntityRetentionDays = settings.HistoricalEntityRetentionDays,
            OrphanPosterRetentionDays = settings.OrphanPosterRetentionDays
        };
        if (!Directory.Exists(root)) return report;
        if (!PosterPathResolver.IsUnlinkedPath(root))
            throw new IOException("Symlink poster root is not eligible for cleanup.");
        var referenced = _releases.HistoryReferencedPosterFiles([]);
        CleanupLegacyPosterFiles(root,
            Directory.EnumerateFiles(root, "*", SearchOption.TopDirectoryOnly).Select(Path.GetFileName).OfType<string>(),
            referenced, new(DryRun: false, Limit: int.MaxValue, ScanLimit: int.MaxValue), report, DateTimeOffset.UtcNow, ct, audit: false);
        return report;
    }

    private void CleanupLegacyPosterFiles(string root, IEnumerable<string> files, HashSet<string> referenced,
        HistoryCleanupRequest request, HistoryCleanupReport report, DateTimeOffset now, CancellationToken ct,
        bool lookupReferences = false, bool audit = true)
    {
        var resolver = new PosterPathResolver(root);
        var cutoffUtc = now.UtcDateTime.AddDays(-report.OrphanPosterRetentionDays);
        var temporaryAttempts = 0;
        foreach (var file in files.Take(request.ScanLimit))
        {
            ct.ThrowIfCancellationRequested();
            report.PostersScanned++;
            if (!resolver.TryResolvePosterFile(file, out var full))
            { report.ProtectedPosters++; AddHistoryReason(report, "poster:unsafe_path"); continue; }
            var protectedReason = "";
            var ownedTemporary = OwnedV3TemporaryPoster.IsMatch(file);
            try
            {
                var info = new FileInfo(full);
                if (!info.Exists) { report.MissingPosterFiles++; continue; }
                if (!PosterPathResolver.IsUnlinkedPath(full, root)) protectedReason = "symlink";
                else if (info.Length <= 0 && !ownedTemporary) protectedReason = "empty_or_nonregular_file";
                else if (!ownedTemporary && !OwnedLegacyPoster.IsMatch(file)) protectedReason = "unknown_or_manual_file";
                else if (referenced.Contains(file) || (lookupReferences && _releases.HistoryPosterReferenced(file))) protectedReason = "database_reference";
                else if (info.LastWriteTimeUtc > cutoffUtc) protectedReason = "file_grace_period";
                else if (report.RestoreProtected) protectedReason = "pending_restore";
                if (protectedReason.Length > 0)
                {
                    report.ProtectedPosters++;
                    AddHistoryReason(report, "poster:" + protectedReason);
                    continue;
                }
                report.PosterCandidates++;
                report.EstimatedRecoverableBytes += info.Length;
                if (request.DryRun) continue;
                if (report.PosterDeleteAttempts >= request.Limit || ownedTemporary && temporaryAttempts >= 100)
                { AddHistoryReason(report, "poster:attempt_limit"); continue; }
                report.PosterDeleteAttempts++;
                if (ownedTemporary) temporaryAttempts++;
                using var lease = _releases.PosterLifecycle.TryEnterCollection();
                if (lease is null) { report.PublicationBusy = true; report.ProtectedPosters++; AddHistoryReason(report, "poster:active_publication"); continue; }
                if (HistoryRestoreProtected()) { report.RestoreProtected = true; report.ProtectedPosters++; AddHistoryReason(report, "poster:pending_restore"); continue; }
                HistoryFaultPoint?.Invoke("before-poster-revalidation");
                ct.ThrowIfCancellationRequested();
                // Re-read filesystem age and references after acquiring the publication lease.
                info.Refresh();
                if (!info.Exists) { report.MissingPosterFiles++; continue; }
                if (!PosterPathResolver.IsUnlinkedPath(full, root) ||
                    (info.Length <= 0 && !ownedTemporary) || info.LastWriteTimeUtc > cutoffUtc)
                { report.ProtectedPosters++; AddHistoryReason(report, "poster:changed_before_delete"); continue; }
                var bytes = info.Length;
                if (_releases.DeleteHistoryPosterIfUnreferenced(file, () =>
                {
                    ct.ThrowIfCancellationRequested();
                    _fileStore.Delete(full);
                    if (_fileStore.Exists(full)) throw new IOException("Legacy poster still exists after deletion.");
                }, audit: audit))
                { report.PostersDeleted++; report.ReclaimedBytes += bytes; }
                else { report.ProtectedPosters++; AddHistoryReason(report, "poster:referenced_before_delete"); }
            }
            catch (OperationCanceledException) { throw; }
            catch (FileNotFoundException) { report.MissingPosterFiles++; }
            catch (DirectoryNotFoundException) { report.MissingPosterFiles++; }
            catch (Exception ex)
            {
                report.Errors++;
                if (!request.DryRun && audit) _log.LogWarning(ex, "History poster cleanup failed");
            }
        }
    }

    private static string[] HistoryPosterWindow(string root, string? after, int limit, CancellationToken ct)
        => HistoryPathWindow(root, after, limit, directories: false, ct);

    private static string[] HistoryPathWindow(string root, string? after, int limit, bool directories, CancellationToken ct, Action? nameVisited = null)
    {
        // Only names are enumerated globally; metadata/content and retained memory
        // are bounded to this ordered window. Cancellation is checked for every name.
        var names = new SortedSet<string>(StringComparer.Ordinal);
        var paths = directories ? Directory.EnumerateDirectories(root) : Directory.EnumerateFiles(root);
        foreach (var path in paths)
        {
            nameVisited?.Invoke();
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            if (after is not null && string.CompareOrdinal(name, after) <= 0) continue;
            names.Add(name);
            if (names.Count > limit + 1) names.Remove(names.Max!);
        }
        return names.ToArray();
    }

    private static void AddHistoryReason(HistoryCleanupReport report, string reason)
        => report.ProtectionReasons[reason] = report.ProtectionReasons.GetValueOrDefault(reason) + 1;
}
