using System.Text.Json;
using Dapper;
using Feedarr.Api.Data;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Feedarr.Api.Tests;

public sealed class ServerMetricsTests
{
    private static Db Setup(StatsTestWorkspace workspace)
    {
        var db = SystemStatsTestFactory.CreateDb(workspace);
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        return db;
    }

    [Fact]
    public void SamplesAreRateBoundedRetainedAndSurviveRepositoryRestart()
    {
        using var workspace = new StatsTestWorkspace(); var db = Setup(workspace);
        var repo = new ServerMetricsRepository(db);
        var now = DateTimeOffset.Parse("2026-11-29T12:00:00Z"); var ts = now.ToUnixTimeSeconds();
        repo.Save(new() { Kind = "process", SampledAt = ts - 91 * 86400L, MemoryBytes = 9 });
        repo.Save(new() { Kind = "process", SampledAt = ts, CpuPercent = null, MemoryBytes = 0 });
        repo.Save(new() { Kind = "process", SampledAt = ts + 1, CpuPercent = 99, MemoryBytes = 100 });
        repo.Save(new() { Kind = "storage", SampledAt = ts, WalBytes = 0, PostersBytes = null });
        repo.Save(new() { Kind = "storage", SampledAt = ts + 60, WalBytes = 999 });
        using var c = db.Open();
        Assert.Equal(2, c.ExecuteScalar<int>("SELECT COUNT(*) FROM server_metric_samples"));
        var read = JsonSerializer.SerializeToElement(new ServerMetricsRepository(db).Read(7, now.AddMinutes(1)));
        var samples = read.GetProperty("current");
        Assert.Equal(JsonValueKind.Null, samples[0].GetProperty("CpuPercent").ValueKind);
        Assert.Equal(0, samples[0].GetProperty("MemoryBytes").GetInt64());
        Assert.Equal(0, samples[1].GetProperty("WalBytes").GetInt64());
        Assert.Equal(JsonValueKind.Null, samples[1].GetProperty("PostersBytes").ValueKind);
    }

    [Theory]
    [InlineData(7, 3600)] [InlineData(30, 10800)] [InlineData(90, 21600)] [InlineData(12, 10800)]
    public void HistoryAggregatesOnlyActualMeasurements(int days, int expectedBucket)
    {
        using var workspace = new StatsTestWorkspace(); var db = Setup(workspace);
        var repo = new ServerMetricsRepository(db); var now = DateTimeOffset.Parse("2026-11-29T12:30:00Z");
        var ts = now.ToUnixTimeSeconds();
        repo.Save(new() { Kind = "process", SampledAt = ts - 600, CpuPercent = null });
        repo.Save(new() { Kind = "process", SampledAt = ts - 300, CpuPercent = 0, MemoryBytes = 100 });
        repo.Save(new() { Kind = "process", SampledAt = ts, CpuPercent = 20, MemoryBytes = 200 });
        var read = JsonSerializer.SerializeToElement(repo.Read(days, now));
        Assert.Equal(expectedBucket, read.GetProperty("bucketSeconds").GetInt32());
        var rows = read.GetProperty("history"); Assert.Equal(1, rows.GetArrayLength());
        Assert.Equal(10, rows[0].GetProperty("cpuPercent").GetDouble());
        Assert.Equal(150, rows[0].GetProperty("memoryBytes").GetDouble());
        Assert.Equal(3, rows[0].GetProperty("samples").GetInt32());
    }

    [Fact]
    public void CpuUsesProcessDeltaAndDoesNotPretendToMeasureContainerQuota()
    {
        Assert.Null(ServerMetricsCollector.CpuPercent(TimeSpan.FromSeconds(10), null, 300));
        Assert.Null(ServerMetricsCollector.CpuPercent(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(5), 0));
        Assert.Null(ServerMetricsCollector.CpuPercent(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), 300));
        Assert.Equal(200, ServerMetricsCollector.CpuPercent(TimeSpan.FromSeconds(610), TimeSpan.FromSeconds(10), 300));
        Assert.Equal(0, ServerMetricsCollector.CpuPercent(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10), 300));
    }

    [Fact]
    public void NinetyDaysOfFiveMinuteSamplesProduceABoundedResponse()
    {
        using var workspace = new StatsTestWorkspace(); var db = Setup(workspace);
        var repo = new ServerMetricsRepository(db);
        var now = DateTimeOffset.Parse("2026-11-29T12:00:00Z");
        using (var c = db.Open())
        {
            c.Execute("""
                WITH RECURSIVE slots(n) AS (VALUES(0) UNION ALL SELECT n+1 FROM slots WHERE n<25919)
                INSERT INTO server_metric_samples(Kind,Bucket,SampledAt,CpuPercent,MemoryBytes)
                SELECT 'process', (@end - n*300)/300, @end - n*300, 10, 100000 FROM slots
                """, new { end = now.ToUnixTimeSeconds() });
        }
        var read = JsonSerializer.SerializeToElement(repo.Read(90, now));
        Assert.InRange(read.GetProperty("history").GetArrayLength(), 360, 361);
        var emptyStorage = read.GetProperty("current").EnumerateArray().Where(row => row.GetProperty("Kind").GetString() == "storage");
        Assert.Empty(emptyStorage);
    }
}
