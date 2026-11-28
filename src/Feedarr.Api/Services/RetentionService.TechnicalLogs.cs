namespace Feedarr.Api.Services;

public sealed partial class RetentionService
{
    internal const int MaintenanceLogLimit = 500;

    private void RunMaintenanceLogs(HistoryMaintenanceState state, HistoryMaintenanceReport report, Action checkpoint, CancellationToken ct)
    {
        var cutoff = report.StartedAt.AddDays(-report.TechnicalLogRetentionDays).ToUnixTimeSeconds();
        var limit = MaintenanceLogLimit - report.ArrStatusesExamined;
        var rows = _releases.TechnicalLogWindow(state.AfterLog, limit, cutoff);
        foreach (var batch in rows.Chunk(50))
        {
            ct.ThrowIfCancellationRequested();
            foreach (var row in batch)
            {
                report.LogsExamined++;
                report.TechnicalLogClassification[row.Reason] = report.TechnicalLogClassification.GetValueOrDefault(row.Reason) + 1;
            }
            var eligible = batch.Where(row => row.Reason == "eligible").Select(row => row.Id).ToArray();
            report.LogsEligible += eligible.Length;
            if (!report.DryRun && eligible.Length > 0)
            {
                HistoryFaultPoint?.Invoke("before-log-revalidation");
                ct.ThrowIfCancellationRequested();
                try
                {
                    var deleted = _releases.DeleteTechnicalLogs(eligible, cutoff);
                    report.LogsDeleted += deleted;
                    report.DeferredItems += eligible.Length - deleted;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                { report.Cleanup.Errors++; report.DeferredItems += eligible.Length; }
            }
            HistoryFaultPoint?.Invoke("after-maintenance-log-batch");
            state.AfterLog = batch[^1].Id;
            checkpoint();
        }
        if (rows.Count < limit) { state.AfterLog = 0; checkpoint(); }
    }
}
