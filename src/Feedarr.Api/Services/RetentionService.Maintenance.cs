using Feedarr.Api.Services.Posters;

namespace Feedarr.Api.Services;

public sealed partial class RetentionService
{
    internal const int MaintenanceEntityLimit = 100;
    private const int DerivedStoreGraceDays = 30;
    internal const int MaintenancePosterAttemptLimit = 100;
    internal const int MaintenanceFileWindow = 250; // 250 flat files + 250 stores, at most 500

    internal void RunMaintenanceWindow(HistoryMaintenanceState state, HistoryMaintenanceReport report,
        Action checkpoint, CancellationToken ct)
    {
        const int phaseCount = 6;
        var first = Math.Clamp(state.NextPhase, 0, phaseCount - 1);
        for (var offset = 0; offset < phaseCount; offset++)
        {
            ct.ThrowIfCancellationRequested();
            var phase = (first + offset) % phaseCount;
            // Rotate priority even if this phase is interrupted: slow entities cannot
            // starve physical files, nor a busy store starve other phases.
            state.NextPhase = (phase + 1) % phaseCount;
            checkpoint();
            switch (phase)
            {
                case 0: RunMaintenanceEntities(state, report, checkpoint, ct); break;
                case 1: RunMaintenancePosters(state, report, checkpoint, ct); break;
                case 2: RunMaintenanceStores(state, report, checkpoint, ct); break;
                case 3: RunMaintenanceLogs(state, report, checkpoint, ct); break;
                case 4: RunMaintenanceArrNegatives(state, report, checkpoint, ct); break;
                case 5: RunMaintenanceReleases(state, report, checkpoint, ct); break;
            }
        }
        state.NextPhase = (first + 1) % phaseCount;
        checkpoint();
    }

    private void RunMaintenanceReleases(HistoryMaintenanceState state, HistoryMaintenanceReport report,
        Action checkpoint, CancellationToken ct)
    {
        using var lease = report.ReleaseExpirationDryRun ? null : _releases.PosterLifecycle.TryEnterCollection();
        var result = _releases.ExpireReleaseWindow(state.AfterRelease, report.StartedAt,
            allowDelete: lease is not null, ct);
        report.ReleasesExamined = result.Examined;
        report.ReleasesEligible = result.Eligible;
        report.ReleasesDeleted = result.Deleted;
        report.ReleaseManualCorrections = result.ManualCorrections;
        report.ReleaseUnknownDates = result.UnknownDates;
        if (!report.ReleaseExpirationDryRun && lease is null)
        {
            report.Cleanup.PublicationBusy = true;
            report.DeferredItems += result.Eligible;
            return;
        }

        HistoryFaultPoint?.Invoke("after-maintenance-release-batch");
        state.AfterRelease = result.After;
        checkpoint();
    }

    private void RunMaintenanceEntities(HistoryMaintenanceState state, HistoryMaintenanceReport report,
        Action checkpoint, CancellationToken ct)
    {
        var cutoff = report.StartedAt.AddDays(-report.Cleanup.HistoricalEntityRetentionDays).ToUnixTimeSeconds();
        var storeCutoff = report.StartedAt.AddDays(-DerivedStoreGraceDays).ToUnixTimeSeconds();
        var rows = _releases.HistoryEntityWindow(cutoff, storeCutoff, state.AfterEntity, MaintenanceEntityLimit);
        foreach (var batch in rows.Chunk(10))
        {
            ct.ThrowIfCancellationRequested();
            var eligible = batch.Where(row => row.Reason == "eligible").Select(row => row.Id).ToArray();
            foreach (var row in batch)
            {
                report.EntitiesExamined++;
                var counts = report.Cleanup.EntityClassification;
                counts[row.Reason] = counts.GetValueOrDefault(row.Reason) + 1;
                if (row.Reason != "eligible") AddHistoryReason(report.Cleanup, "entity:" + row.Reason);
            }
            report.Cleanup.EntityCandidates += eligible.Length;
            report.Cleanup.EntityBatchCandidates += eligible.Length;
            if (!report.DryRun && eligible.Length > 0)
            {
                using var lease = _releases.PosterLifecycle.TryEnterCollection();
                if (lease is null)
                {
                    report.Cleanup.PublicationBusy = true;
                    report.DeferredItems += eligible.Length;
                    AddHistoryReason(report.Cleanup, "entity:active_publication");
                }
                else
                {
                    HistoryFaultPoint?.Invoke("before-entity-revalidation");
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var deleted = _releases.DeleteHistoryEntities(eligible, cutoff, audit: false);
                        report.Cleanup.EntitiesDeleted += deleted;
                        report.DeferredItems += eligible.Length - deleted;
                        if (deleted < eligible.Length) AddHistoryReason(report.Cleanup, "entity:changed_before_delete");
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    { report.Cleanup.Errors++; report.DeferredItems += eligible.Length; }
                }
            }
            // Resource eviction shares this entity window and its checkpoint/budget.
            foreach (var row in batch)
            {
                ct.ThrowIfCancellationRequested();
                var resourceCounts = report.Cleanup.DerivedStoreClassification;
                resourceCounts[row.ResourceReason] = resourceCounts.GetValueOrDefault(row.ResourceReason) + 1;
                // Preserve the original store eviction cohort independently of the
                // configured entity grace period. Skip an entity deleted in this pass.
                if (row.Reason == "eligible" || row.EligibleAtStoreCutoff || row.ResourceReason != "eligible") continue;
                if (report.PhysicalCandidatesExamined >= MaintenanceFileWindow * 2)
                {
                    report.DeferredItems++;
                    AddHistoryReason(report.Cleanup, "resource:physical_candidate_limit");
                    continue;
                }
                report.DerivedStoreResourcesExamined++;
                TryEvictDerivedStore(row.Id, row.PosterFile, row.PosterStoreDir, storeCutoff, report, ct);
            }
            // Commit-before-checkpoint: a crash can replay a completed unit safely.
            HistoryFaultPoint?.Invoke("after-maintenance-entity-batch");
            state.AfterEntity = batch[^1].Id;
            checkpoint();
        }
        if (rows.Count < MaintenanceEntityLimit) { state.AfterEntity = 0; checkpoint(); }
        report.Cleanup.EntitiesBefore = report.EntitiesExamined;
        report.Cleanup.EntitiesAfter = report.EntitiesExamined - report.Cleanup.EntitiesDeleted;
        report.Cleanup.ProtectedEntities = report.EntitiesExamined - report.Cleanup.EntityCandidates;
    }

    private void RunMaintenancePosters(HistoryMaintenanceState state, HistoryMaintenanceReport report,
        Action checkpoint, CancellationToken ct)
    {
        if (_posters is null) return;
        var root = _posters.PostersDirPath;
        if (!Directory.Exists(root)) { state.AfterPoster = null; checkpoint(); return; }
        if (!PosterPathResolver.IsUnlinkedPath(root)) throw new IOException("Symlink poster root is not eligible for cleanup.");
        var limit = Math.Min(MaintenanceFileWindow, MaintenanceFileWindow * 2 - report.PhysicalCandidatesExamined);
        if (limit <= 0) return;
        var files = MaintenancePathWindow(root, state.AfterPoster, limit, directories: false, report, ct);
        var visited = 0;
        foreach (var file in files.Take(limit))
        {
            ct.ThrowIfCancellationRequested();
            if (!report.DryRun && report.Cleanup.PosterDeleteAttempts >= MaintenancePosterAttemptLimit)
            {
                report.Cleanup.PosterAttemptLimitDeferrals = Math.Min(files.Length, limit) - visited;
                report.DeferredItems += report.Cleanup.PosterAttemptLimitDeferrals;
                return;
            }
            visited++;
            var deleted = report.Cleanup.PostersDeleted;
            var eligible = report.Cleanup.PosterCandidates;
            CleanupLegacyPosterFiles(root, [file], [], new(DryRun: report.DryRun, Limit: MaintenancePosterAttemptLimit, ScanLimit: 1),
                report.Cleanup, report.StartedAt, ct, lookupReferences: true, audit: false);
            if (!report.DryRun && report.Cleanup.PosterCandidates > eligible && report.Cleanup.PostersDeleted == deleted)
                report.DeferredItems++;
            HistoryFaultPoint?.Invoke("after-maintenance-poster");
            state.AfterPoster = file;
            checkpoint();
        }
        if (files.Length <= limit) { state.AfterPoster = null; checkpoint(); }
    }

    private void RunMaintenanceStores(HistoryMaintenanceState state, HistoryMaintenanceReport report,
        Action checkpoint, CancellationToken ct)
    {
        if (_posters is null) return;
        var root = _posters.PosterStoreDirPath;
        if (!Directory.Exists(root)) { state.AfterStore = null; checkpoint(); return; }
        if (!PosterPathResolver.IsUnlinkedPath(root, _posters.PostersDirPath))
            throw new IOException("Symlink store root is not eligible for cleanup.");
        var limit = Math.Min(MaintenanceFileWindow, MaintenanceFileWindow * 2 - report.PhysicalCandidatesExamined);
        if (limit <= 0) return;
        var stores = MaintenancePathWindow(root, state.AfterStore, limit, directories: true, report, ct);
        foreach (var store in stores.Take(limit))
        {
            ct.ThrowIfCancellationRequested();
            report.Cleanup.StoresScanned++;
            using (var lease = _releases.PosterLifecycle.TryEnterCollection())
            {
                if (lease is null)
                {
                    report.Cleanup.PublicationBusy = true;
                    report.DeferredItems++;
                    AddHistoryReason(report.Cleanup, "store:active_publication");
                }
                else
                {
                    var result = _posters.CleanupOrphanedStoreDir(store, measureBytes: !report.DryRun,
                        ct, dryRun: report.DryRun, quiet: true, tryLock: true);
                    if (result.Eligible) report.StoresEligible++;
                    if (result.Deleted) { report.StoresDeleted++; report.Cleanup.ReclaimedBytes += result.FreedBytes; }
                    if (result.Missing) report.Cleanup.MissingStoreDirectories++;
                    if (result.Failed)
                    {
                        if (result.Eligible) report.Cleanup.StoreDeleteFailures++;
                        report.Cleanup.Errors++;
                        report.DeferredItems++;
                    }
                    if (result.ProtectionReason is { } reason)
                    {
                        AddHistoryReason(report.Cleanup, "store:" + reason);
                        if (reason == "store_busy") report.DeferredItems++;
                    }
                }
            }
            HistoryFaultPoint?.Invoke("after-maintenance-store");
            state.AfterStore = store;
            checkpoint();
        }
        if (stores.Length <= limit) { state.AfterStore = null; checkpoint(); }
    }

    private static string[] MaintenancePathWindow(string root, string? after, int limit, bool directories,
        HistoryMaintenanceReport report, CancellationToken ct)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        try { return HistoryPathWindow(root, after, limit, directories, ct, () => report.DirectoryNamesEnumerated++); }
        finally { report.DirectoryEnumerationMs += timer.Elapsed.TotalMilliseconds; }
    }

    // Called only while the manual controller owns the shared maintenance lock.
    // Shares the automatic store cursor; no second full-store scan remains.
    internal HistoryMaintenanceReport CleanupProgressiveStores()
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var report = new HistoryMaintenanceReport
        { DryRun = false, StartedAt = DateTimeOffset.UtcNow, Cleanup = new HistoryCleanupReport { DryRun = false } };
        var state = _releases.ReadHistoryMaintenance<HistoryMaintenanceState>("cursor") ?? new();
        try { RunMaintenanceStores(state, report, () => _releases.SaveHistoryMaintenance("cursor", state), budget.Token); }
        catch (OperationCanceledException) when (budget.IsCancellationRequested) { report.BudgetExpired = true; }
        return report;
    }

    internal (bool Entered, T? Result) TryRunPosterMaintenance<T>(Func<T> action)
        => _historyCoordinator.TryRunExclusiveAsync("poster-cleanup", _ => Task.FromResult(action())).GetAwaiter().GetResult();
}
