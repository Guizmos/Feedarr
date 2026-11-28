using Dapper;
using Microsoft.Data.Sqlite;

namespace Feedarr.Api.Data.Repositories;

public sealed partial class ReleaseRepository
{
    private static string HistoryExpiredArrNegative(SqliteConnection conn, SqliteTransaction tx)
    {
        // An unfamiliar schema may carry durable data or inbound references.
        string[] known = ["entity_id", "in_sonarr", "in_radarr", "sonarr_url", "radarr_url",
            "checked_at_ts", "match_method", "sonarr_item_id", "radarr_item_id"];
        var fields = conn.Query("PRAGMA table_info(media_entity_arr_status)", transaction: tx)
            .Select(row => (string)row.name);
        if (!fields.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(known)) return "0";

        foreach (var table in conn.Query<string>("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'", transaction: tx))
        {
            if (table != "media_entity_arr_status" &&
                conn.Query($"PRAGMA table_info({HistoryQuote(table)})", transaction: tx)
                    .Any(row => string.Equals((string)row.name, "media_entity_arr_status_id", StringComparison.OrdinalIgnoreCase)))
                return "0";
            if (conn.Query($"PRAGMA foreign_key_list({HistoryQuote(table)})", transaction: tx)
                .Any(row => string.Equals((string)row.table, "media_entity_arr_status", StringComparison.OrdinalIgnoreCase)))
                return "0";
        }

        return """
            a.in_sonarr IS 0 AND a.in_radarr IS 0
            AND a.sonarr_item_id IS NULL AND a.radarr_item_id IS NULL
            AND a.sonarr_url IS NULL AND a.radarr_url IS NULL
            AND a.match_method IS 'none' AND typeof(a.checked_at_ts)='integer'
            AND a.checked_at_ts>0 AND a.checked_at_ts<@cutoff
            """;
    }

    private static string ExpirableArrRows(SqliteConnection conn, SqliteTransaction tx) => $"""
        SELECT a.entity_id FROM media_entity_arr_status a
        JOIN media_entities me ON me.id=a.entity_id
        WHERE ({HistoryExpiredArrNegative(conn, tx)})
          AND NOT EXISTS(SELECT 1 FROM releases r WHERE r.entity_id=me.id)
          AND me.request_tmdb_id IS NULL AND COALESCE(me.request_tmdb_status,'')=''
          AND me.request_tmdb_updated_at_ts IS NULL
          AND me.retention_origin IS NOT 'manual'
          AND me.manual_match_provider IS NULL AND me.manual_match_type IS NULL AND me.manual_match_id IS NULL
          AND NOT ({HistoryManualMetadata})
          AND NOT EXISTS(SELECT 1 FROM local_identity_reuse p4 WHERE p4.donor_entity_id=me.id)
          AND NOT ({HistoryExtraDependencies(conn, tx)})
          AND NOT ({HistoryUnknownData(conn, tx)})
        """;

    internal sealed class ArrRetentionCandidate
    {
        public long Id { get; set; }
        public bool Eligible { get; set; }
    }

    internal ArrRetentionCandidate[] ExpiredArrWindow(long after, int limit, long cutoff)
    {
        using var conn = OpenHistoryRead();
        using var tx = conn.BeginTransaction(deferred: true);
        return conn.Query<ArrRetentionCandidate>($"""
            SELECT candidate.entity_id AS Id, CASE WHEN EXISTS(
                {ExpirableArrRows(conn, tx)} AND a.entity_id=candidate.entity_id
            ) THEN 1 ELSE 0 END AS Eligible
            FROM (SELECT entity_id FROM media_entity_arr_status WHERE entity_id>@after
                  ORDER BY entity_id LIMIT @limit) candidate
            ORDER BY candidate.entity_id
            """, new { after, limit, cutoff }, tx).ToArray();
    }

    internal int DeleteExpiredArrNegatives(long[] ids, long cutoff)
    {
        using var conn = _db.Open();
        conn.Execute("PRAGMA busy_timeout=500;");
        using var tx = conn.BeginTransaction(deferred: false);
        var count = conn.Execute("DELETE FROM media_entity_arr_status WHERE entity_id IN (" +
            ExpirableArrRows(conn, tx) + " AND a.entity_id IN @ids)", new { ids, cutoff }, tx);
        tx.Commit();
        return count;
    }
}
