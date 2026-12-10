using Dapper;
using Microsoft.Data.Sqlite;

namespace Feedarr.Api.Data.Repositories;

public sealed partial class ReleaseRepository
{
    internal sealed class DerivedStoreResource
    {
        public long Id { get; set; }
        public string PosterFile { get; set; } = "";
        public string PosterStoreDir { get; set; } = "";
    }

    private static List<(string Table, string Column)> AdditionalStoreOwners(SqliteConnection conn, SqliteTransaction tx)
    {
        var owners = new List<(string, string)>();
        foreach (var table in conn.Query<string>("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'", transaction: tx))
        {
            if (table is "media_entities" or "releases") continue;
            var columns = conn.Query($"PRAGMA table_info({HistoryQuote(table)})", transaction: tx).Select(row => (string)row.name);
            foreach (var column in columns.Where(name =>
                name.Equals("poster_store_dir", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("store_dir", StringComparison.OrdinalIgnoreCase)))
                owners.Add((table, column));
        }
        return owners;
    }

    private static string OtherPersistentStoreOwners(SqliteConnection conn, SqliteTransaction tx)
    {
        var owners = AdditionalStoreOwners(conn, tx);
        // Include refcount projections and future conventional owners conservatively.
        return owners.Count == 0 ? "0" : string.Join(" OR ", owners.Select(owner =>
            $"EXISTS(SELECT 1 FROM {HistoryQuote(owner.Table)} reference WHERE reference.{HistoryQuote(owner.Column)} COLLATE NOCASE=me.poster_store_dir)"));
    }

    // Identity/snapshot/manual/dependency rules come from A2. Only a derived store
    // can be detached; the authoritative image and every proof column stay intact.
    private static string DerivedStoreClassification(SqliteConnection conn, SqliteTransaction tx, bool window = false)
        => HistoryClassification(conn, tx, window) + $"""
            , derived_resources AS (
              SELECT c.Id,c.PosterFile,me.poster_store_dir AS PosterStoreDir,c.Reason,
                CASE
                  WHEN c.Reason NOT IN ('eligible','grace_period') THEN 0
                  WHEN {HistoryEntityAgeUnknown} OR {HistoryEntityLatestTimestamp}>@storeCutoff THEN 0
                  ELSE 1
                END AS EligibleAtStoreCutoff,
                CASE
                  WHEN c.Reason NOT IN ('eligible','arr_association','request_identity','p4_provenance','grace_period') THEN c.Reason
                  WHEN {HistoryUnknownData(conn, tx)} THEN 'unknown_data'
                  WHEN {HistoryExtraDependencies(conn, tx)} THEN 'other_dependency'
                  WHEN {HistoryManualMetadata} THEN 'manual_metadata'
                  WHEN {OtherPersistentStoreOwners(conn, tx)} THEN 'other_store_owner'
                  WHEN COALESCE(me.poster_store_dir,'')='' THEN 'no_store_reference'
                  WHEN me.ext_snapshot_version IS NOT 1 OR me.ext_provider IS NOT 'tmdb'
                    OR me.tmdb_id IS NULL OR me.tmdb_id<=0 OR me.ext_provider_id IS NOT CAST(me.tmdb_id AS TEXT)
                    OR me.tmdb_media_type IS NULL OR me.tmdb_media_type NOT IN ('movie','tv')
                    OR me.unified_category NOT IN ('Film','Serie','Emission','Animation','Spectacle')
                    OR (me.unified_category='Film' AND me.tmdb_media_type<>'movie')
                    OR (me.unified_category IN ('Serie','Emission') AND me.tmdb_media_type<>'tv') THEN 'unverified_identity'
                  WHEN me.poster_key IS NOT ('tmdb:'||me.tmdb_media_type||':'||me.tmdb_id)
                    OR me.poster_store_dir IS NOT ('tmdb-'||me.tmdb_media_type||'-'||me.tmdb_id) THEN 'unverified_store_namespace'
                  WHEN me.poster_file IS NULL
                    OR length(me.poster_file)<>length('tmdb-'||me.tmdb_media_type||'-'||me.tmdb_id||'-v2-')+36
                    OR substr(me.poster_file,1,length('tmdb-'||me.tmdb_media_type||'-'||me.tmdb_id||'-v2-'))<>'tmdb-'||me.tmdb_media_type||'-'||me.tmdb_id||'-v2-'
                    OR substr(me.poster_file,-4)<>'.jpg'
                    OR substr(me.poster_file,-36,32) GLOB '*[^0-9a-f]*' THEN 'unverified_image_provenance'
                  WHEN me.orphaned_at_ts IS NULL OR me.orphaned_at_ts<=0 OR me.created_at_ts<=0 OR me.updated_at_ts<=0
                    OR COALESCE(me.poster_updated_at_ts,0)<=0 OR COALESCE(me.ext_updated_at_ts,0)<=0
                    OR max(me.orphaned_at_ts,me.created_at_ts,me.updated_at_ts,me.poster_updated_at_ts,me.ext_updated_at_ts)>@storeCutoff THEN 'grace_period'
                  ELSE 'eligible'
                END AS ResourceReason
              FROM classified c JOIN media_entities me ON me.id=c.Id
            )
            """;

    internal Dictionary<string, long> DerivedStoreCounts(long cutoff)
    {
        using var conn = OpenHistoryRead();
        using var tx = conn.BeginTransaction(deferred: true);
        return conn.Query<(string Reason, long Count)>(DerivedStoreClassification(conn, tx) +
            "SELECT ResourceReason,COUNT(*) FROM derived_resources GROUP BY ResourceReason", new { cutoff, storeCutoff = cutoff }, tx)
            .ToDictionary(row => row.Reason, row => row.Count);
    }

    internal bool DetachDerivedStore(long id, long cutoff, Func<DerivedStoreResource, bool> validateSource)
    {
        using var conn = _db.Open();
        conn.Execute("PRAGMA busy_timeout=500;");
        using var tx = conn.BeginTransaction(deferred: false);
        var current = conn.QuerySingleOrDefault<DerivedStoreResource>(DerivedStoreClassification(conn, tx) +
            "SELECT Id,PosterFile,PosterStoreDir FROM derived_resources WHERE Id=@id AND ResourceReason='eligible'", new { id, cutoff, storeCutoff = cutoff }, tx);
        if (current is null || !validateSource(current)) return false;
        conn.Execute("UPDATE media_entities SET poster_store_dir=NULL WHERE id=@id", new { id }, tx);
        // No identity, snapshot, timestamp, original poster or cache row is changed.
        tx.Commit();
        return true;
    }

    internal bool CanRestoreDerivedStore(long releaseId, string file, string store)
    {
        using var conn = OpenHistoryRead();
        return conn.ExecuteScalar<bool>("""
            SELECT EXISTS(SELECT 1 FROM releases r JOIN media_entities me ON me.id=r.entity_id
              WHERE r.id=@releaseId AND me.retention_origin='automatic'
                AND me.manual_match_provider IS NULL AND me.manual_match_type IS NULL AND me.manual_match_id IS NULL
                AND COALESCE(r.title_manual_override,0)=0 AND COALESCE(r.poster_store_dir,'')=''
                AND r.unified_category=me.unified_category
                AND (r.tmdb_id IS NULL OR r.tmdb_id=me.tmdb_id)
                AND (r.tmdb_media_type IS NULL OR r.tmdb_media_type=me.tmdb_media_type)
                AND (r.tvdb_id IS NULL OR me.tvdb_id IS NULL OR r.tvdb_id=me.tvdb_id)
                AND (r.ext_provider IS NULL OR r.ext_provider=me.ext_provider)
                AND (r.ext_provider_id IS NULL OR r.ext_provider_id=me.ext_provider_id)
                AND COALESCE(me.poster_store_dir,'')='' AND COALESCE(r.poster_file,me.poster_file)=@file
                AND me.poster_file=@file AND me.ext_snapshot_version=1 AND me.ext_provider='tmdb'
                AND me.tmdb_id>0 AND me.tmdb_media_type IN ('movie','tv')
                AND me.ext_provider_id=CAST(me.tmdb_id AS TEXT)
                AND me.poster_key='tmdb:'||me.tmdb_media_type||':'||me.tmdb_id
                AND @store='tmdb-'||me.tmdb_media_type||'-'||me.tmdb_id)
            """, new { releaseId, file, store });
    }
}
