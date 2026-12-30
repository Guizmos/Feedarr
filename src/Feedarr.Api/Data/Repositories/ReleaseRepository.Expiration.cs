using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Feedarr.Api.Models.Settings;

namespace Feedarr.Api.Data.Repositories;

public sealed partial class ReleaseRepository
{
    internal const int ReleaseExpirationWindow = 100;
    internal const int ExpiredIdentityLimit = 4096;
    internal const int ExpiredIdentityDays = 90;
    private const string ExpiredIdentitiesKey = "release_expiration_identities";

    private class ReleaseDates
    {
        public string Guid { get; set; } = "";
        public long? PublishedAt { get; set; }
        public long? CreatedAt { get; set; }
    }

    private sealed class ExpirationRow : ReleaseDates
    {
        public long Id { get; set; }
        public long SourceId { get; set; }
        public bool ManualCorrection { get; set; }
    }

    internal sealed record ReleaseExpirationResult(int Examined, int Eligible, int Deleted,
        int ManualCorrections, int UnknownDates, long After);

    private static long? ValidReleaseDate(long? timestamp, long now)
        => timestamp > 0 && timestamp <= now ? timestamp : null;

    private static long? ReleaseAgeDate(long? published, long? created, long now)
        => ValidReleaseDate(published, now) ?? ValidReleaseDate(created, now);

    private static long ReleaseCutoff(long now, int days) => now - days * 86_400L;

    private static bool ReleaseExpirationEnabled(MaintenanceSettings settings)
        => settings.AutomaticReleaseExpirationEnabled
            && settings.ReleaseRetentionDays is >= 1 and <= MaintenanceSettings.MaxHistoryRetentionDays;

    private static string ExpiredIdentity(long sourceId, string guid)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"{sourceId}:{guid}"))));

    private static Dictionary<string, long> ReadExpiredIdentities(IDbConnection conn, IDbTransaction tx)
    {
        var json = conn.ExecuteScalar<string?>("SELECT value_json FROM app_settings WHERE key=@key",
            new { key = ExpiredIdentitiesKey }, tx);
        return json is null ? new() : JsonSerializer.Deserialize<Dictionary<string, long>>(json)
            ?? throw new InvalidDataException("Invalid expired release identities.");
    }

    private static void FilterExpiredRssRows(IDbConnection conn, IDbTransaction tx,
        long sourceId, List<UpsertRow> rows, long now)
    {
        if (rows.Count == 0) return;
        var settings = SettingsRepository.ReadMaintenance(conn, tx);
        if (!ReleaseExpirationEnabled(settings)) return;

        var cutoff = ReleaseCutoff(now, settings.ReleaseRetentionDays);
        var expiredIdentities = ReadExpiredIdentities(conn, tx);
        var previousDates = new Dictionary<string, ReleaseDates>(StringComparer.Ordinal);
        foreach (var guids in rows.Select(row => row.Guid).Distinct(StringComparer.Ordinal).Chunk(400))
        {
            foreach (var previous in conn.Query<ReleaseDates>("""
                SELECT guid AS Guid,
                    CASE WHEN typeof(published_at_ts)='integer' THEN published_at_ts END AS PublishedAt,
                    CASE WHEN typeof(created_at_ts)='integer' THEN created_at_ts END AS CreatedAt
                FROM releases WHERE source_id=@sourceId AND guid IN @guids
                """, new { sourceId, guids }, tx))
                previousDates.Add(previous.Guid, previous);
        }

        rows.RemoveAll(row =>
        {
            if (expiredIdentities.Count != 0 &&
                expiredIdentities.GetValueOrDefault(ExpiredIdentity(sourceId, row.Guid)) > now)
                return true;

            var incoming = ValidReleaseDate(row.PublishedAtTs, now);
            if (incoming <= cutoff) return true;
            previousDates.TryGetValue(row.Guid, out var previous);
            if (ReleaseAgeDate(previous?.PublishedAt, previous?.CreatedAt, now) <= cutoff) return true;
            // Keep the earliest valid publication across feed updates. A new
            // undated item starts aging at its first observation, stored by the upsert.
            var known = ValidReleaseDate(previous?.PublishedAt, now);
            row.PublishedAtTs = known is not null && (incoming is null || known < incoming) ? known : incoming;
            var ageDate = ReleaseAgeDate(row.PublishedAtTs, previous is null ? now : previous.CreatedAt, now);
            return ageDate is null || ageDate <= cutoff;
        });
    }

    internal ReleaseExpirationResult ExpireReleaseWindow(long after, DateTimeOffset startedAt, bool allowDelete, CancellationToken ct)
    {
        using var conn = _db.Open();
        conn.Execute("PRAGMA busy_timeout=500;");
        using var tx = conn.BeginTransaction(deferred: true);
        var settings = SettingsRepository.ReadMaintenance(conn, tx);
        var enabled = ReleaseExpirationEnabled(settings);

        var rows = conn.Query<ExpirationRow>("""
            SELECT r.id AS Id, r.source_id AS SourceId, r.guid AS Guid,
                CASE WHEN typeof(r.published_at_ts)='integer' THEN r.published_at_ts END AS PublishedAt,
                CASE WHEN typeof(r.created_at_ts)='integer' THEN r.created_at_ts END AS CreatedAt,
                (COALESCE(r.title_manual_override,0) <> 0 OR COALESCE(r.poster_size='manual',0)
                 OR lower(COALESCE(r.poster_file,'')) LIKE '%-manual%'
                 OR COALESCE(me.retention_origin='manual',0)
                 OR lower(COALESCE(me.poster_file,'')) LIKE '%-manual%'
                 OR me.manual_match_provider IS NOT NULL OR me.manual_match_type IS NOT NULL
                 OR me.manual_match_id IS NOT NULL
                 OR EXISTS(SELECT 1 FROM poster_matches pm
                    WHERE pm.poster_file COLLATE NOCASE IN (r.poster_file, me.poster_file)
                    AND lower(COALESCE(pm.match_source,'')) LIKE '%manual%')) AS ManualCorrection
            FROM releases r LEFT JOIN media_entities me ON me.id=r.entity_id
            WHERE r.id > @after ORDER BY r.id LIMIT @limit
            """, new { after, limit = ReleaseExpirationWindow }, tx).AsList();

        var now = startedAt.ToUnixTimeSeconds();
        var cutoff = ReleaseCutoff(now, settings.ReleaseRetentionDays is >= 1 and <= MaintenanceSettings.MaxHistoryRetentionDays
            ? settings.ReleaseRetentionDays : MaintenanceSettings.DefaultHistoryRetentionDays);
        var eligible = new List<ExpirationRow>();
        var unknown = 0;
        var manual = 0;
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            var ageDate = ReleaseAgeDate(row.PublishedAt, row.CreatedAt, now);
            if (ageDate is null) unknown++;
            else if (ageDate <= cutoff)
            {
                if (row.ManualCorrection) manual++;
                else eligible.Add(row);
            }
        }

        var deleted = 0;
        if (allowDelete && enabled && eligible.Count > 0)
        {
            // A concurrent write after the snapshot makes the SQLite write upgrade
            // fail rather than deleting from stale eligibility or settings.
            ct.ThrowIfCancellationRequested();
            var ids = eligible.Select(row => row.Id).ToArray();
            DeleteReleaseArrStatus(conn, tx, ids);
            DeleteReleases(conn, tx, ids);
            var identities = ReadExpiredIdentities(conn, tx);
            foreach (var row in eligible)
                identities[ExpiredIdentity(row.SourceId, row.Guid)] = now + ExpiredIdentityDays * 86_400L;
            var retained = identities.Where(entry => entry.Value > now)
                .OrderByDescending(entry => entry.Value)
                .Take(ExpiredIdentityLimit)
                .ToDictionary();
            conn.Execute("""
                INSERT INTO app_settings(key,value_json,updated_at_ts) VALUES(@key,@json,@now)
                ON CONFLICT(key) DO UPDATE SET value_json=excluded.value_json,updated_at_ts=excluded.updated_at_ts
                """, new { key = ExpiredIdentitiesKey, json = JsonSerializer.Serialize(retained), now }, tx);
            deleted = ids.Length;
        }

        tx.Commit();
        if (deleted > 0) _badgeSignal?.Notify("releases");
        return new(rows.Count, eligible.Count, deleted, manual, unknown,
            rows.Count < ReleaseExpirationWindow ? 0 : rows[^1].Id);
    }
}
