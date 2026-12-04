using Feedarr.Api.Data.Repositories;
using Microsoft.Data.Sqlite;
namespace Feedarr.Api.Services.Diagnostics;

public sealed class DiagnosticLogWorker(DiagnosticLogBuffer buffer, ActivityRepository activity, TimeProvider clock) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        long nextPurge = 0;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            do
            {
                var batch = new List<DiagnosticRecord>(50);
                while (batch.Count < 50 && buffer.Reader.TryRead(out var item)) batch.Add(item);
                var now = clock.GetUtcNow().ToUnixTimeSeconds();
                if (batch.Count == 0 && now < nextPurge) continue;
                nextPurge = now + 60;
                try { using var suppression = DiagnosticLogBuffer.Suppress(); activity.WriteDiagnostics(batch, now); }
                catch (Exception ex)
                {
                    buffer.StorageFailure(batch.Count);
                    if (ex is SqliteException or IOException or UnauthorizedAccessException)
                        activity.ReportWriteFailure(ex);
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
