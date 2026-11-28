namespace Feedarr.Api.Services;

public sealed partial class RetentionService
{
    private void RunMaintenanceArrNegatives(HistoryMaintenanceState state, HistoryMaintenanceReport report,
        Action checkpoint, CancellationToken ct)
    {
        var limit = Math.Min(MaintenanceEntityLimit, MaintenanceLogLimit - report.LogsExamined);
        if (limit <= 0) return;
        var cutoff = report.StartedAt.AddDays(-30).ToUnixTimeSeconds();
        var rows = _releases.ExpiredArrWindow(state.AfterArrNegative, limit, cutoff);
        foreach (var batch in rows.Chunk(10))
        {
            ct.ThrowIfCancellationRequested();
            report.ArrStatusesExamined += batch.Length;
            var eligible = batch.Where(row => row.Eligible).Select(row => row.Id).ToArray();
            report.ArrNegativesEligible += eligible.Length;
            if (!report.DryRun && eligible.Length > 0)
            {
                using var lease = _releases.PosterLifecycle.TryEnterCollection();
                if (lease is null) { report.DeferredItems += eligible.Length; return; }
                HistoryFaultPoint?.Invoke("before-arr-negative-revalidation");
                ct.ThrowIfCancellationRequested();
                var deleted = _releases.DeleteExpiredArrNegatives(eligible, cutoff);
                report.ArrNegativesDeleted += deleted;
                report.DeferredItems += eligible.Length - deleted;
            }

            HistoryFaultPoint?.Invoke("after-maintenance-arr-batch");
            state.AfterArrNegative = batch[^1].Id;
            checkpoint();
        }
        if (rows.Length < limit) { state.AfterArrNegative = 0; checkpoint(); }
    }
}
