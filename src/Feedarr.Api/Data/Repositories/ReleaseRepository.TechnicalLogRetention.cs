using Dapper;
using Microsoft.Data.Sqlite;

namespace Feedarr.Api.Data.Repositories;

public sealed partial class ReleaseRepository
{
    internal sealed class ClassifiedTechnicalLog
    {
        public long Id { get; set; }
        public string Reason { get; set; } = "unknown_provenance";
    }

    private static string TechnicalLogClassification(SqliteConnection conn, SqliteTransaction tx, bool window)
    {
        var known = new HashSet<string> { "id", "source_id", "level", "event_type", "message", "data_json", "created_at_ts" };
        var unknown = conn.Query("PRAGMA table_info(activity_log)", transaction: tx).Select(row => (string)row.name)
            .Where(name => !known.Contains(name)).Select(name => $"(al.{HistoryQuote(name)} IS NOT NULL AND al.{HistoryQuote(name)} IS NOT '')").ToArray();
        var dependencies = new HashSet<string>();
        foreach (var table in conn.Query<string>("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'", transaction: tx).ToArray())
        {
            if (table == "activity_log") continue;
            foreach (var col in conn.Query($"PRAGMA table_info({HistoryQuote(table)})", transaction: tx).Select(row => (string)row.name).Where(name => name is "activity_id" or "activity_log_id"))
                dependencies.Add($"EXISTS(SELECT 1 FROM {HistoryQuote(table)} dep WHERE dep.{HistoryQuote(col)}=al.id)");
            foreach (var fk in conn.Query($"PRAGMA foreign_key_list({HistoryQuote(table)})", transaction: tx))
                if (string.Equals((string)fk.table, "activity_log", StringComparison.OrdinalIgnoreCase))
                    dependencies.Add($"EXISTS(SELECT 1 FROM {HistoryQuote(table)} dep WHERE dep.{HistoryQuote((string)fk.from)}=al.id)");
        }
        return $"""
            WITH classified_logs AS (
              SELECT al.id AS Id,
                CASE
                  WHEN {(unknown.Length == 0 ? "0" : string.Join(" OR ", unknown))} THEN 'unknown_data'
                  WHEN {(dependencies.Count == 0 ? "0" : string.Join(" OR ", dependencies))} THEN 'business_dependency'
                  WHEN lower(COALESCE(al.message,'')||' '||COALESCE(al.data_json,'')) LIKE '%manual%'
                    OR lower(COALESCE(al.message,'')||' '||COALESCE(al.data_json,'')) LIKE '%manuel%'
                    OR lower(COALESCE(al.message,'')||' '||COALESCE(al.data_json,'')) LIKE '%correct%'
                    OR lower(COALESCE(al.message,'')||' '||COALESCE(al.data_json,'')) LIKE '%override%'
                    OR lower(COALESCE(al.message,'')||' '||COALESCE(al.data_json,'')) LIKE '%renam%' THEN 'manual_or_durable_trace'
                  WHEN al.event_type IS NOT 'sync' OR al.source_id IS NULL OR al.level NOT IN ('info','warn','error')
                    OR json_extract(CASE WHEN json_valid(al.data_json) THEN al.data_json ELSE json_object() END,'$.retentionClass') IS NOT 'technical-sync-v1' THEN 'unknown_provenance'
                  WHEN al.created_at_ts<=0 OR al.created_at_ts>@cutoff THEN 'grace_period'
                  ELSE 'eligible'
                END AS Reason
              FROM {(window ? "(SELECT * FROM activity_log WHERE id>@after ORDER BY id LIMIT @limit)" : "activity_log")} al
            )
            """;
    }

    internal List<ClassifiedTechnicalLog> TechnicalLogWindow(long after, int limit, long cutoff)
    {
        using var conn = OpenHistoryRead();
        using var tx = conn.BeginTransaction(deferred: true);
        return conn.Query<ClassifiedTechnicalLog>(TechnicalLogClassification(conn, tx, window: true) +
            "SELECT Id,Reason FROM classified_logs ORDER BY Id", new { after, limit, cutoff }, tx).AsList();
    }

    internal int DeleteTechnicalLogs(long[] ids, long cutoff)
    {
        using var conn = _db.Open();
        conn.Execute("PRAGMA busy_timeout=500;");
        using var tx = conn.BeginTransaction(deferred: false);
        var current = conn.Query<long>(TechnicalLogClassification(conn, tx, window: false) +
            "SELECT Id FROM classified_logs WHERE Id IN @ids AND Reason='eligible'", new { ids, cutoff }, tx).ToArray();
        var deleted = current.Length == 0 ? 0 : conn.Execute("DELETE FROM activity_log WHERE id IN @current", new { current }, tx);
        tx.Commit();
        return deleted;
    }
}
