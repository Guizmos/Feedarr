using Dapper;

namespace Feedarr.Api.Data.Repositories;

public sealed class ServerMetricSample
{
    public string Kind { get; set; } = "process";
    public long Bucket { get; set; }
    public long SampledAt { get; set; }
    public double? CpuPercent { get; set; }
    public long? MemoryBytes { get; set; }
    public long? DatabaseBytes { get; set; }
    public long? WalBytes { get; set; }
    public long? ReusableBytes { get; set; }
    public long? FreePages { get; set; }
    public long? DiskFreeBytes { get; set; }
    public long? PostersBytes { get; set; }
    public long? PostersMeasuredAt { get; set; }
}

public sealed class ServerMetricsRepository(Db db)
{
    public void Save(ServerMetricSample sample)
    {
        if (sample.Kind is not ("process" or "storage")) throw new ArgumentException("Unknown metric scope");
        sample.Bucket = sample.SampledAt / (sample.Kind == "process" ? 300 : 3600);
        using var conn = db.Open();
        conn.Execute("PRAGMA busy_timeout=250");
        using var tx = conn.BeginTransaction();
        conn.Execute("""
            INSERT OR IGNORE INTO server_metric_samples
            (Kind,Bucket,SampledAt,CpuPercent,MemoryBytes,DatabaseBytes,WalBytes,ReusableBytes,FreePages,DiskFreeBytes,PostersBytes,PostersMeasuredAt)
            VALUES (@Kind,@Bucket,@SampledAt,@CpuPercent,@MemoryBytes,@DatabaseBytes,@WalBytes,@ReusableBytes,@FreePages,@DiskFreeBytes,@PostersBytes,@PostersMeasuredAt)
            """, sample, tx);
        // Indexed range deletion; hard time bound, also after restarts. No VACUUM.
        conn.Execute("DELETE FROM server_metric_samples WHERE SampledAt < @cutoff", new { cutoff = sample.SampledAt - 90L * 86400 }, tx);
        tx.Commit();
    }

    public object Read(int days, DateTimeOffset now)
    {
        days = days is 7 or 90 ? days : 30;
        var bucketSeconds = days == 7 ? 3600 : days == 30 ? 10800 : 21600;
        var cutoff = now.AddDays(-days).ToUnixTimeSeconds();
        using var conn = db.Open();
        // NULL remains unknown. Return means, not synthetic zero-filled buckets.
        var history = conn.Query("""
            SELECT Kind AS kind, (SampledAt / @bucketSeconds) * @bucketSeconds AS timestamp,
                   COUNT(*) AS samples, MIN(SampledAt) AS firstSampleAt, MAX(SampledAt) AS lastSampleAt,
                   AVG(CpuPercent) AS cpuPercent, AVG(MemoryBytes) AS memoryBytes,
                   AVG(DatabaseBytes) AS databaseBytes, AVG(WalBytes) AS walBytes,
                   AVG(ReusableBytes) AS reusableBytes, AVG(FreePages) AS freePages,
                   AVG(DiskFreeBytes) AS diskFreeBytes, AVG(PostersBytes) AS postersBytes,
                   MAX(PostersMeasuredAt) AS postersMeasuredAt
            FROM server_metric_samples WHERE SampledAt >= @cutoff AND SampledAt <= @end
            GROUP BY Kind, SampledAt / @bucketSeconds ORDER BY timestamp
            """, new { bucketSeconds, cutoff, end = now.ToUnixTimeSeconds() }).ToArray();
        var current = conn.Query<ServerMetricSample>("""
            SELECT * FROM server_metric_samples WHERE SampledAt >= @cutoff AND SampledAt <= @end
            AND (Kind, Bucket) IN (SELECT Kind, MAX(Bucket) FROM server_metric_samples WHERE SampledAt >= @cutoff AND SampledAt <= @end GROUP BY Kind)
            """, new { cutoff = now.AddDays(-90).ToUnixTimeSeconds(), end = now.ToUnixTimeSeconds() }).ToArray();
        return new { days, bucketSeconds, retentionDays = 90, processIntervalSeconds = 300, storageIntervalSeconds = 3600, current, history };
    }
}
