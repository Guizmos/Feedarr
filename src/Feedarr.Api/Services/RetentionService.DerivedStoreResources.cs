namespace Feedarr.Api.Services;

public sealed partial class RetentionService
{
    private void TryEvictDerivedStore(long id, string? file, string? store, long cutoff,
        HistoryMaintenanceReport report, CancellationToken ct)
    {
        if (_posters is null || file is null || store is null) return;
        using var collection = _releases.PosterLifecycle.TryEnterCollection();
        if (collection is null)
        {
            report.Cleanup.PublicationBusy = true;
            report.DeferredItems++;
            AddHistoryReason(report.Cleanup, "resource:active_publication");
            return;
        }
        using var storeLease = _posters.TryEnterDerivedStore(store);
        if (storeLease is null)
        {
            report.DeferredItems++;
            AddHistoryReason(report.Cleanup, "resource:store_busy");
            return;
        }
        try
        {
            string? sourceProtection = null;
            bool Validate(Feedarr.Api.Data.Repositories.ReleaseRepository.DerivedStoreResource current)
            {
                ct.ThrowIfCancellationRequested();
                // The lock applies to the observed store; never detach a replacement.
                if (current.PosterFile != file || current.PosterStoreDir != store) return false;
                sourceProtection = _posters.ValidateDerivedStoreSource(file, store, cutoff, ct);
                return sourceProtection is null;
            }
            if (report.DerivedStoreEvictionDryRun)
            {
                sourceProtection = _posters.ValidateDerivedStoreSource(file, store, cutoff, ct);
                if (sourceProtection is null)
                {
                    report.Cleanup.DerivedStoresReconstructible++;
                    AddHistoryReason(report.Cleanup, "resource:reconstructible_store");
                }
            }
            else
            {
                HistoryFaultPoint?.Invoke("before-resource-revalidation");
                ct.ThrowIfCancellationRequested();
                if (_releases.DetachDerivedStore(id, cutoff, Validate))
                {
                    report.Cleanup.DerivedStoresReconstructible++;
                    report.Cleanup.DerivedStoresDetached++;
                    // Commit only. Existing progressive GC will revalidate all owners
                    // and delete the directory later; crashes need no deletion journal.
                    HistoryFaultPoint?.Invoke("after-resource-detach");
                }
                else if (sourceProtection is null) AddHistoryReason(report.Cleanup, "resource:changed_before_detach");
            }
            if (sourceProtection is not null) AddHistoryReason(report.Cleanup, "resource:" + sourceProtection);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        { report.Cleanup.Errors++; report.DeferredItems++; }
    }
}
