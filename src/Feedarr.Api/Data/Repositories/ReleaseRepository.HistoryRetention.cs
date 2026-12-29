using Dapper;
using Feedarr.Api.Services.Posters;
using Microsoft.Data.Sqlite;

namespace Feedarr.Api.Data.Repositories;

public sealed partial class ReleaseRepository
{
    internal PosterLifecycleGate PosterLifecycle => PosterLifecycleGate.ForDatabase(_db.DbPath);
    internal string HistoryDatabasePath => _db.DbPath;
    internal sealed record HistoryEntity(long Id, string? PosterFile);
    internal sealed class HistoryClassifiedEntity
    {
        public long Id { get; set; }
        public string? PosterFile { get; set; }
        public string Reason { get; set; } = "unknown_data";
        public bool EligibleAtStoreCutoff { get; set; }
        public string ResourceReason { get; set; } = "unknown_data";
        public string? PosterStoreDir { get; set; }
    }

    internal void ProtectManualEntity(long releaseId)
    {
        using var conn = _db.Open();
        conn.Execute("UPDATE media_entities SET retention_origin='manual' WHERE id=(SELECT entity_id FROM releases WHERE id=@releaseId)", new { releaseId });
    }

    // No create mode, migrations, writes, or Db.Open() filesystem side effects in a dry-run.
    internal SqliteConnection OpenHistoryRead()
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = _db.DbPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        try { conn.Open(); return conn; }
        catch { conn.Dispose(); throw; }
    }

    private static string HistoryQuote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
    private static readonly HashSet<string> HistoryKnownEntityColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "unified_category", "title_clean", "year", "poster_file", "poster_updated_at_ts", "created_at_ts", "updated_at_ts",
        "tmdb_id", "tmdb_media_type", "tvdb_id", "imdb_id", "ext_snapshot_version", "ext_provider", "ext_provider_id", "ext_title", "ext_overview", "ext_tagline", "ext_genres",
        "ext_release_date", "ext_runtime_minutes", "ext_rating", "ext_votes", "ext_updated_at_ts", "ext_directors", "ext_writers", "ext_cast",
        "request_tmdb_id", "request_tmdb_status", "request_tmdb_updated_at_ts", "poster_key", "poster_store_dir", "retention_origin", "orphaned_at_ts",
        "manual_match_provider", "manual_match_type", "manual_match_id", "match_revision"
    };

    private const string HistoryManualMetadata = """
        lower(COALESCE(me.poster_file,'')) LIKE '%-manual%'
        OR EXISTS(SELECT 1 FROM poster_matches pm WHERE lower(COALESCE(pm.match_source,'')) LIKE '%manual%'
          AND ((pm.poster_file COLLATE NOCASE=me.poster_file)
            OR (pm.normalized_title=me.title_clean AND pm.year IS me.year)))
        """;

    private static string HistoryUnknownData(SqliteConnection conn, SqliteTransaction tx)
    {
        var unknownData = conn.Query("PRAGMA table_info(media_entities)", transaction: tx)
            .Select(row => (string)row.name).Where(name => !HistoryKnownEntityColumns.Contains(name))
            .Select(name => $"(me.{HistoryQuote(name)} IS NOT NULL AND me.{HistoryQuote(name)} IS NOT '')").ToList();
        return unknownData.Count > 0 ? string.Join(" OR ", unknownData) : "0";
    }

    private static string HistoryExtraDependencies(SqliteConnection conn, SqliteTransaction tx)
    {
        var extraReferences = new HashSet<string>();
        foreach (var table in conn.Query<string>("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'", transaction: tx))
        {
            if (table is "releases" or "media_entity_arr_status" or "media_entities") continue;
            var columns = conn.Query($"PRAGMA table_info({HistoryQuote(table)})", transaction: tx).Select(row => (string)row.name);
            foreach (var column in columns.Where(name => name is "entity_id" or "media_entity_id"))
                extraReferences.Add($"EXISTS(SELECT 1 FROM {HistoryQuote(table)} dep WHERE dep.{HistoryQuote(column)}=me.id)");
            foreach (var fk in conn.Query($"PRAGMA foreign_key_list({HistoryQuote(table)})", transaction: tx))
                if (string.Equals((string)fk.table, "media_entities", StringComparison.OrdinalIgnoreCase))
                    extraReferences.Add($"EXISTS(SELECT 1 FROM {HistoryQuote(table)} dep WHERE dep.{HistoryQuote((string)fk.from)}=me.id)");
        }
        return extraReferences.Count > 0 ? string.Join(" OR ", extraReferences) : "0";
    }

    private const string HistoryEntityAgeUnknown = """
        me.orphaned_at_ts IS NULL OR me.orphaned_at_ts<=0 OR me.created_at_ts<=0 OR me.updated_at_ts<=0
        """;
    private const string HistoryEntityLatestTimestamp = """
        max(me.orphaned_at_ts,me.created_at_ts,me.updated_at_ts,
            COALESCE(me.poster_updated_at_ts,0),COALESCE(me.ext_updated_at_ts,0))
        """;

    private static string HistoryClassification(SqliteConnection conn, SqliteTransaction tx, bool window = false)
    {
        var unknown = HistoryUnknownData(conn, tx);
        var extra = HistoryExtraDependencies(conn, tx);
        var negativeArr = HistoryExpiredArrNegative(conn, tx);
        return $"""
            WITH classified AS (
              SELECT me.id AS Id, me.poster_file AS PosterFile,
                CASE
                  WHEN EXISTS(SELECT 1 FROM releases r WHERE r.entity_id=me.id) THEN 'release'
                  WHEN me.retention_origin='manual' THEN 'manual_correction'
                  WHEN me.retention_origin <> 'automatic' THEN 'unknown_provenance'
                  WHEN me.manual_match_provider IS NOT NULL OR me.manual_match_type IS NOT NULL
                    OR me.manual_match_id IS NOT NULL THEN 'manual_match'
                  WHEN EXISTS(SELECT 1 FROM local_identity_reuse lir WHERE lir.donor_entity_id=me.id)
                    THEN 'p4_provenance'
                  WHEN EXISTS(SELECT 1 FROM media_entity_arr_status a WHERE a.entity_id=me.id AND NOT ({negativeArr})) THEN 'arr_association'
                  WHEN {extra} THEN 'other_dependency'
                  WHEN me.request_tmdb_id IS NOT NULL OR COALESCE(me.request_tmdb_status,'')<>''
                    OR me.request_tmdb_updated_at_ts IS NOT NULL THEN 'request_identity'
                  WHEN {HistoryManualMetadata} THEN 'manual_metadata'
                  WHEN {unknown} THEN 'unknown_data'
                  WHEN {HistoryEntityAgeUnknown}
                    OR {HistoryEntityLatestTimestamp}>@cutoff THEN 'grace_period'
                  ELSE 'eligible'
                END AS Reason
              FROM {(window ? "(SELECT * FROM media_entities WHERE id>@after ORDER BY id LIMIT @limit)" : "media_entities")} me
            )
            """;
    }

    internal Dictionary<string, long> HistoryEntityCounts(long cutoff)
    {
        using var conn = OpenHistoryRead();
        using var tx = conn.BeginTransaction(deferred: true);
        return conn.Query<(string Reason, long Count)>(HistoryClassification(conn, tx) +
            "SELECT Reason,COUNT(*) FROM classified GROUP BY Reason", new { cutoff }, tx).ToDictionary(row => row.Reason, row => row.Count);
    }

    internal List<HistoryEntity> HistoryEntityCandidates(long cutoff, int limit)
    {
        using var conn = OpenHistoryRead();
        using var tx = conn.BeginTransaction(deferred: true);
        return conn.Query<HistoryEntity>(HistoryClassification(conn, tx) +
            "SELECT Id,PosterFile FROM classified WHERE Reason='eligible' ORDER BY Id LIMIT @limit", new { cutoff, limit }, tx).AsList();
    }

    internal List<HistoryClassifiedEntity> HistoryEntityWindow(long cutoff, long storeCutoff, long after, int limit)
    {
        using var conn = OpenHistoryRead();
        using var tx = conn.BeginTransaction(deferred: true);
        return conn.Query<HistoryClassifiedEntity>(DerivedStoreClassification(conn, tx, window: true) +
            "SELECT Id,PosterFile,PosterStoreDir,Reason,ResourceReason,EligibleAtStoreCutoff FROM derived_resources ORDER BY Id", new { cutoff, storeCutoff, after, limit }, tx).AsList();
    }

    // Bounded operational state, deliberately outside configuration backup allowlists.
    internal T? ReadHistoryMaintenance<T>(string suffix) where T : class
    {
        using var conn = OpenHistoryRead();
        var json = conn.ExecuteScalar<string?>("SELECT value_json FROM app_settings WHERE key=@key", new { key = "history_maintenance_" + suffix });
        if (json is null) return null;
        // Corrupt state must stop maintenance, never silently enable deletion or reset progress.
        return System.Text.Json.JsonSerializer.Deserialize<T>(json) ?? throw new InvalidDataException("Invalid maintenance state.");
    }

    internal void SaveHistoryMaintenance<T>(string suffix, T state)
    {
        using var conn = _db.Open();
        conn.Execute("PRAGMA busy_timeout=500;");
        conn.Execute("""
            INSERT INTO app_settings(key,value_json,updated_at_ts) VALUES(@key,@json,unixepoch())
            ON CONFLICT(key) DO UPDATE SET value_json=excluded.value_json,updated_at_ts=excluded.updated_at_ts
            """, new { key = "history_maintenance_" + suffix, json = System.Text.Json.JsonSerializer.Serialize(state) });
    }

    internal int DeleteHistoryEntities(long[] ids, long cutoff, bool audit = true)
    {
        if (ids.Length == 0) return 0;
        using var conn = _db.Open();
        conn.Execute("PRAGMA busy_timeout=500;");
        using var tx = conn.BeginTransaction(deferred: false);
        var current = conn.Query<long>(HistoryClassification(conn, tx) +
            "SELECT Id FROM classified WHERE Reason='eligible' AND Id IN @ids", new { ids, cutoff }, tx).ToArray();
        if (current.Length > 0)
            conn.Execute("DELETE FROM media_entity_arr_status WHERE entity_id IN @current", new { current }, tx);
        var count = current.Length == 0 ? 0 : conn.Execute("DELETE FROM media_entities WHERE id IN @current", new { current }, tx);
        if (count > 0 && audit)
            HistoryActivity(conn, tx, "Unused entities reclaimed", count);
        tx.Commit();
        if (count > 0 && audit) _badgeSignal?.NotifyLogsChanged();
        return count;
    }

    // Observation only: no TTL, eligibility or deletion is inferred from these cohorts.
    // A provider label alone is not provenance proof. Require a matching verified,
    // explicitly automatic typed TMDB entity; other historical formats stay unknown.
    internal const string HistoryCacheClassification = """
        WITH parsed AS (
          SELECT pm.*, CASE WHEN json_valid(ids_json) THEN ids_json ELSE '{}' END AS safe_ids
          FROM poster_matches pm
        ), evidence AS (
          SELECT pm.*,
            EXISTS(SELECT 1 FROM media_entities me WHERE
              (json_type(pm.safe_ids,'$.TmdbId')='integer'
                AND json_extract(pm.safe_ids,'$.TmdbId')>0 AND me.tmdb_id=json_extract(pm.safe_ids,'$.TmdbId')
                AND me.tmdb_media_type IN ('movie','tv') AND me.tmdb_media_type=json_extract(pm.safe_ids,'$.TmdbMediaType'))
              OR (json_type(pm.safe_ids,'$.TvmazeId')='integer'
                AND json_extract(pm.safe_ids,'$.TvmazeId')>0 AND me.ext_provider='tvmaze'
                AND me.ext_provider_id=CAST(json_extract(pm.safe_ids,'$.TvmazeId') AS TEXT))
              OR (json_type(pm.safe_ids,'$.IgdbId')='integer'
                AND json_extract(pm.safe_ids,'$.IgdbId')>0 AND me.ext_provider='igdb'
                AND me.ext_provider_id=CAST(json_extract(pm.safe_ids,'$.IgdbId') AS TEXT))
            ) AS IdentityEvidence
          FROM parsed pm
        ), classified_cache AS (
          SELECT pm.fingerprint,
            CASE
              WHEN lower(COALESCE(pm.match_source,'')) LIKE '%manual%'
                OR lower(COALESCE(pm.poster_file,'')) LIKE '%-manual%' THEN 'manual'
              WHEN lower(pm.match_source)='tmdb' AND pm.IdentityEvidence
                AND EXISTS(SELECT 1 FROM media_entities me
                  WHERE me.retention_origin='automatic' AND me.ext_snapshot_version=1
                    AND me.manual_match_provider IS NULL AND me.manual_match_type IS NULL AND me.manual_match_id IS NULL
                    AND lower(COALESCE(me.poster_file,'')) NOT LIKE '%-manual%'
                    AND me.ext_provider='tmdb'
                    AND me.tmdb_id=json_extract(pm.safe_ids,'$.TmdbId')
                    AND me.ext_provider_id=CAST(me.tmdb_id AS TEXT)
                    AND me.tmdb_media_type IN ('movie','tv')
                    AND me.tmdb_media_type=json_extract(pm.safe_ids,'$.TmdbMediaType'))
                THEN 'automatic_demonstrated'
              ELSE 'unknown'
            END AS Provenance,
            CASE WHEN COALESCE(pm.poster_file,'')<>'' THEN 1 ELSE 0 END AS PosterFileDeclared,
            CASE WHEN {physical} THEN 1 ELSE 0 END AS PersistentPosterOwner,
            pm.IdentityEvidence AS EntityIdentityEvidence
          FROM evidence pm
        )
        SELECT Provenance,PosterFileDeclared,PersistentPosterOwner,EntityIdentityEvidence,COUNT(*) AS Count
        FROM classified_cache
        GROUP BY Provenance,PosterFileDeclared,PersistentPosterOwner,EntityIdentityEvidence
        ORDER BY Provenance,PosterFileDeclared,PersistentPosterOwner,EntityIdentityEvidence
        """;

    internal List<Feedarr.Api.Services.HistoryCacheCohort> HistoryCacheCohorts()
    {
        using var conn = OpenHistoryRead();
        using var tx = conn.BeginTransaction(deferred: true);
        // Use the same persistent poster-file owners as the collectors, excluding
        // the cache itself: cache-only physical dependencies remain visible separately.
        var owners = new List<string>();
        foreach (var table in conn.Query<string>("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'", transaction: tx).ToArray())
        {
            if (table == "poster_matches") continue;
            if (conn.Query($"PRAGMA table_info({HistoryQuote(table)})", transaction: tx).Any(row => (string)row.name == "poster_file"))
                owners.Add($"EXISTS(SELECT 1 FROM {HistoryQuote(table)} owner WHERE COALESCE(pm.poster_file,'')<>'' AND owner.poster_file COLLATE NOCASE=pm.poster_file)");
        }
        var sql = HistoryCacheClassification.Replace("{physical}", owners.Count == 0 ? "0" : string.Join(" OR ", owners));
        return conn.Query<Feedarr.Api.Services.HistoryCacheCohort>(sql, transaction: tx).AsList();
    }

    internal List<string> HistoryStoreReferences()
    {
        using var conn = OpenHistoryRead();
        return conn.Query<string>("""
            SELECT poster_store_dir FROM releases WHERE COALESCE(poster_store_dir,'')<>''
            UNION ALL SELECT poster_store_dir FROM media_entities WHERE COALESCE(poster_store_dir,'')<>''
            """).AsList();
    }

    internal HashSet<string> HistoryReferencedPosterFiles(long[] excluded)
    {
        using var conn = OpenHistoryRead();
        using var tx = conn.BeginTransaction(deferred: true);
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var table in conn.Query<string>("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'", transaction: tx).ToArray())
        {
            if (!conn.Query($"PRAGMA table_info({HistoryQuote(table)})", transaction: tx).Any(row => (string)row.name == "poster_file")) continue;
            var exclusion = table == "media_entities" && excluded.Length > 0 ? " AND id NOT IN @excluded" : "";
            foreach (var file in conn.Query<string>($"SELECT poster_file FROM {HistoryQuote(table)} WHERE COALESCE(poster_file,'')<>''{exclusion}", new { excluded }, tx))
                files.Add(file);
        }
        return files;
    }

    internal bool HistoryPosterReferenced(string file, long[]? projectedDeletedEntities = null)
    {
        using var conn = OpenHistoryRead();
        return HistoryPosterReferenced(conn, null, file, projectedDeletedEntities ?? []);
    }

    private static bool HistoryPosterReferenced(SqliteConnection conn, SqliteTransaction? tx, string file, long[] excluded)
    {
        // Cache entries (including unknown/manual matches) are not discarded to reclaim space.
        foreach (var table in conn.Query<string>("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'", transaction: tx).ToArray())
        {
            if (!conn.Query($"PRAGMA table_info({HistoryQuote(table)})", transaction: tx).Any(row => (string)row.name == "poster_file")) continue;
            var exclusion = table == "media_entities" && excluded.Length > 0 ? " AND id NOT IN @excluded" : "";
            if (conn.ExecuteScalar<long>($"SELECT EXISTS(SELECT 1 FROM {HistoryQuote(table)} WHERE poster_file COLLATE NOCASE=@file{exclusion})",
                new { file, excluded }, tx) != 0) return true;
        }
        return false;
    }

    private static void HistoryActivity(SqliteConnection conn, SqliteTransaction tx, string message, int count)
        => conn.Execute("""
            INSERT INTO activity_log(source_id,level,event_type,message,data_json,created_at_ts)
            VALUES(NULL,'info','history_cleanup',@message,@data,unixepoch())
            """, new { message, data = System.Text.Json.JsonSerializer.Serialize(new { count }) }, tx);

    internal bool DeleteHistoryPosterIfUnreferenced(string file, Action delete, bool audit = false)
        => DeleteHistoryPosterIfUnreferenced(file, () => { delete(); return true; }, audit, out _);

    internal bool DeleteHistoryPosterIfUnreferenced(string file, Func<bool> delete, bool audit, out bool referenced)
    {
        using var conn = _db.Open();
        conn.Execute("PRAGMA busy_timeout=500;");
        using var tx = conn.BeginTransaction(deferred: false);
        referenced = HistoryPosterReferenced(conn, tx, file, []);
        if (referenced || !delete()) return false;
        if (audit) HistoryActivity(conn, tx, "Unreferenced legacy poster reclaimed", 1);
        tx.Commit();
        if (audit) _badgeSignal?.NotifyLogsChanged();
        return true;
    }
}
