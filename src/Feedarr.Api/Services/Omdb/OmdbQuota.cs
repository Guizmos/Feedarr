using Dapper;
using Feedarr.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace Feedarr.Api.Services.Omdb;

public sealed class OmdbQuotaOptions
{
    internal const string Section = "App:Omdb";
    public int Budget { get; set; } = 800;
    public int ManualReserve { get; set; } = 100;
}

public sealed record OmdbQuotaSnapshot(
    int Budget, int ManualReserve, int Used, int Remaining, int AutomaticRemaining, DateTimeOffset? SuspendedUntil);

public sealed class OmdbQuota(Db db, IOptions<OmdbQuotaOptions> options, TimeProvider time)
{
    internal OmdbStatus? Reserve(bool manual, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var conn = db.Open();
        using var tx = conn.BeginTransaction(deferred: false);
        var now = time.GetUtcNow();
        var snapshot = Read(conn, tx, now);
        if (snapshot.SuspendedUntil.HasValue) return OmdbStatus.ProviderQuota;
        if ((manual ? snapshot.Remaining : snapshot.AutomaticRemaining) == 0) return OmdbStatus.LocalBudget;

        ct.ThrowIfCancellationRequested();
        conn.Execute("""
            DELETE FROM omdb_requests WHERE sent_at_ms <= @cutoff;
            INSERT INTO omdb_requests (sent_at_ms, manual) VALUES (@now, @manual);
            """, new { cutoff = now.AddDays(-1).ToUnixTimeMilliseconds(), now = now.ToUnixTimeMilliseconds(), manual }, tx);
        tx.Commit();
        return null;
    }

    internal void Suspend(DateTimeOffset? retryAfter = null)
    {
        var until = time.GetUtcNow().AddDays(1);
        if (retryAfter > until) until = retryAfter.Value;
        using var conn = db.Open();
        conn.Execute("""
            INSERT INTO omdb_suspension (id, until_ms) VALUES (1, @until)
            ON CONFLICT(id) DO UPDATE SET until_ms = MAX(omdb_suspension.until_ms, excluded.until_ms);
            """, new { until = until.ToUnixTimeMilliseconds() });
    }

    public OmdbQuotaSnapshot Snapshot()
    {
        using var conn = db.Open();
        using var tx = conn.BeginTransaction(deferred: true);
        return Read(conn, tx, time.GetUtcNow());
    }

    private OmdbQuotaSnapshot Read(SqliteConnection conn, SqliteTransaction tx, DateTimeOffset now)
    {
        var usage = conn.QuerySingle<(int Total, int Automatic)>("""
            SELECT COUNT(*), COUNT(CASE WHEN manual = 0 THEN 1 END)
            FROM omdb_requests WHERE sent_at_ms > @cutoff;
            """, new { cutoff = now.AddDays(-1).ToUnixTimeMilliseconds() }, tx);
        var until = conn.ExecuteScalar<long?>("SELECT until_ms FROM omdb_suspension WHERE id = 1;", transaction: tx);
        var cfg = options.Value;
        var remaining = Math.Max(0, cfg.Budget - usage.Total);
        var automatic = Math.Min(remaining, Math.Max(0, cfg.Budget - cfg.ManualReserve - usage.Automatic));
        return new(cfg.Budget, cfg.ManualReserve, usage.Total, remaining, until > now.ToUnixTimeMilliseconds() ? 0 : automatic,
            until > now.ToUnixTimeMilliseconds() ? DateTimeOffset.FromUnixTimeMilliseconds(until.Value) : null);
    }
}
