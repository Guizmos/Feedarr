using Dapper;

namespace Feedarr.Api.Data.Repositories;

public sealed class MediaEntityArrStatusRepository
{
    private readonly Db _db;

    public MediaEntityArrStatusRepository(Db db)
    {
        _db = db;
    }

    public List<MediaEntityArrStatusRow> GetByEntityIds(IEnumerable<long> entityIds)
    {
        if (entityIds is null) return new List<MediaEntityArrStatusRow>();
        var ids = entityIds.Distinct().ToArray();
        if (ids.Length == 0) return new List<MediaEntityArrStatusRow>();

        using var conn = _db.Open();
        return conn.Query<MediaEntityArrStatusRow>(
            """
            SELECT
              entity_id as EntityId,
              in_sonarr as InSonarr,
              in_radarr as InRadarr,
              sonarr_url as SonarrUrl,
              radarr_url as RadarrUrl,
              checked_at_ts as CheckedAtTs,
              match_method as MatchMethod,
              sonarr_item_id as SonarrItemId,
              radarr_item_id as RadarrItemId
            FROM media_entity_arr_status
            WHERE entity_id IN @ids;
            """,
            new { ids }
        ).AsList();
    }

    internal List<MediaEntityArrStatusRow> UpsertMany(List<MediaEntityArrStatusRow> rows)
    {
        if (rows.Count == 0) return [];

        using var conn = _db.Open();
        using var tx = conn.BeginTransaction();

        // Preserve the latest stored side atomically when that library was unavailable.
        // Return the merged observation so the immediate API response matches the database.
        const string upsert = """
            INSERT INTO media_entity_arr_status (
              entity_id,
              in_sonarr,
              in_radarr,
              sonarr_url,
              radarr_url,
              checked_at_ts,
              match_method,
              sonarr_item_id,
              radarr_item_id
            )
            VALUES (
              @EntityId,
              @InSonarr,
              @InRadarr,
              @SonarrUrl,
              @RadarrUrl,
              @CheckedAtTs,
              @MatchMethod,
              @SonarrItemId,
              @RadarrItemId
            )
            ON CONFLICT(entity_id) DO UPDATE SET
              in_sonarr = CASE WHEN @PreserveSonarr THEN media_entity_arr_status.in_sonarr ELSE excluded.in_sonarr END,
              in_radarr = CASE WHEN @PreserveRadarr THEN media_entity_arr_status.in_radarr ELSE excluded.in_radarr END,
              sonarr_url = CASE WHEN @PreserveSonarr THEN media_entity_arr_status.sonarr_url ELSE excluded.sonarr_url END,
              radarr_url = CASE WHEN @PreserveRadarr THEN media_entity_arr_status.radarr_url ELSE excluded.radarr_url END,
              checked_at_ts = excluded.checked_at_ts,
              match_method = excluded.match_method,
              sonarr_item_id = CASE WHEN @PreserveSonarr THEN media_entity_arr_status.sonarr_item_id ELSE excluded.sonarr_item_id END,
              radarr_item_id = CASE WHEN @PreserveRadarr THEN media_entity_arr_status.radarr_item_id ELSE excluded.radarr_item_id END
            RETURNING entity_id AS EntityId, in_sonarr AS InSonarr, in_radarr AS InRadarr,
              sonarr_url AS SonarrUrl, radarr_url AS RadarrUrl, checked_at_ts AS CheckedAtTs,
              match_method AS MatchMethod, sonarr_item_id AS SonarrItemId, radarr_item_id AS RadarrItemId;
            """;
        var written = rows.Select(row => conn.QuerySingle<MediaEntityArrStatusRow>(upsert, row, tx)).ToList();
        tx.Commit();
        return written;
    }

    public List<long> GetEntityIdsNeedingRefresh(long minCheckedAtTs, int limit)
    {
        var lim = Math.Clamp(limit <= 0 ? 500 : limit, 1, 2000);
        using var conn = _db.Open();
        return conn.Query<long>(
            """
            SELECT me.id
            FROM media_entities me
            LEFT JOIN media_entity_arr_status s
              ON s.entity_id = me.id
            WHERE (s.entity_id IS NULL OR s.checked_at_ts < @minTs)
              AND (EXISTS(SELECT 1 FROM releases r WHERE r.entity_id=me.id)
                OR me.request_tmdb_id IS NOT NULL OR COALESCE(me.request_tmdb_status,'')<>''
                OR me.request_tmdb_updated_at_ts IS NOT NULL)
            ORDER BY me.updated_at_ts DESC, me.id DESC
            LIMIT @lim;
            """,
            new { minTs = minCheckedAtTs, lim }
        ).ToList();
    }
}

public sealed class MediaEntityArrStatusRow
{
    public long EntityId { get; set; }
    public bool InSonarr { get; set; }
    public bool InRadarr { get; set; }
    public string? SonarrUrl { get; set; }
    public string? RadarrUrl { get; set; }
    public long CheckedAtTs { get; set; }
    public string? MatchMethod { get; set; }
    public int? SonarrItemId { get; set; }
    public int? RadarrItemId { get; set; }
    public bool PreserveSonarr { get; set; }
    public bool PreserveRadarr { get; set; }
}
