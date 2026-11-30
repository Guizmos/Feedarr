using System.Diagnostics;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Services.Backup;

namespace Feedarr.Api.Services;

/// <summary>Bounded process telemetry and constant-cost storage metadata; never walks directories.</summary>
public sealed class ServerMetricsCollector(ServerMetricsRepository metrics, ReleaseRepository releases,
    StorageUsageCacheService storage, BackupExecutionCoordinator operations, ILogger<ServerMetricsCollector> log) : BackgroundService
{
    private TimeSpan? _lastCpu;
    private long? _lastStamp;
    private long? _storageHour;

    internal static double? CpuPercent(TimeSpan cpu, TimeSpan? previousCpu, double elapsedSeconds)
        => previousCpu.HasValue && elapsedSeconds > 0 && cpu >= previousCpu.Value
            ? (cpu - previousCpu.Value).TotalSeconds / elapsedSeconds * 100 : null;

    internal void Collect(DateTimeOffset now)
    {
        using var lease = operations.TryEnterSyncActivity("server-telemetry");
        if (lease is null)
        {
            _lastCpu = null;
            _lastStamp = null;
            _storageHour = null;
            return;
        }
        var ts = now.ToUnixTimeSeconds();
        using var process = Process.GetCurrentProcess();
        var stamp = Stopwatch.GetTimestamp();
        var cpu = process.TotalProcessorTime;
        var percent = CpuPercent(cpu, _lastCpu, _lastStamp.HasValue ? Stopwatch.GetElapsedTime(_lastStamp.Value, stamp).TotalSeconds : 0);
        _lastCpu = cpu;
        _lastStamp = stamp;
        metrics.Save(new() { Kind = "process", SampledAt = ts, CpuPercent = percent, MemoryBytes = process.WorkingSet64 });
        if (_storageHour == ts / 3600) return;
        var sample = new ServerMetricSample { Kind = "storage", SampledAt = ts };
        try
        {
            var sqlite = releases.ReadSqliteStorage();
            sample.DatabaseBytes = sqlite.DatabaseBytes;
            sample.WalBytes = sqlite.WalBytes;
            sample.ReusableBytes = sqlite.ReusableBytes;
            sample.FreePages = sqlite.FreelistCount;
        }
        catch (Exception ex) { log.LogDebug(ex, "SQLite telemetry unavailable"); }
        try
        {
            // Use the longest matching mounted volume, never the entire host's disk usage.
            var path = Path.GetFullPath(storage.DataDirAbs);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var drive = DriveInfo.GetDrives().Where(d => path.StartsWith(d.RootDirectory.FullName.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, comparison)
                    || string.Equals(path, d.RootDirectory.FullName.TrimEnd(Path.DirectorySeparatorChar), comparison))
                .OrderByDescending(d => d.RootDirectory.FullName.Length).FirstOrDefault();
            sample.DiskFreeBytes = drive?.AvailableFreeSpace;
        }
        catch (Exception ex) { log.LogDebug(ex, "Data-volume free-space telemetry unavailable"); }
        // Read only the already materialized observation, without scheduling a scan.
        var observation = storage.GetLastObservation();
        if (observation is not null && observation.Snapshot.PostersMeasurementAvailable
            && now - observation.MeasuredAt <= TimeSpan.FromHours(1) && now >= observation.MeasuredAt)
        {
            sample.PostersBytes = observation.Snapshot.PostersBytes;
            sample.PostersMeasuredAt = observation.MeasuredAt.ToUnixTimeSeconds();
        }
        metrics.Save(sample);
        _storageHour = ts / 3600;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        do
        {
            try { Collect(DateTimeOffset.UtcNow); }
            catch (Exception ex) { log.LogWarning(ex, "Server telemetry sample skipped"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
