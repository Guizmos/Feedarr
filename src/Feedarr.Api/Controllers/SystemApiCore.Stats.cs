using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Dapper;
using Feedarr.Api.Data.Repositories;
using System.Diagnostics;
using System.Data;
using Feedarr.Api.Helpers;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Categories;
using Microsoft.Extensions.Caching.Memory;

namespace Feedarr.Api.Controllers;

public sealed partial class SystemApiCore
{
    // GET /api/system/stats/summary - Lightweight data for dashboard tabs
    [EnableRateLimiting("stats-heavy")]
    [HttpGet("stats/summary")]
    public async Task<IActionResult> StatsSummary(CancellationToken ct)
    {
        const string cacheKey = "system:stats:summary:v1";
        if (_cache.TryGetValue<object>(cacheKey, out var cached) && cached is not null)
            return Ok(cached);

        ct.ThrowIfCancellationRequested();

        using var conn = _db.Open();

        using var summaryCounts = await conn.QueryMultipleAsync(new CommandDefinition(
            """
            SELECT COUNT(1) FROM sources WHERE enabled = 1;
            SELECT COUNT(1) AS releasesCount,
                   COUNT(CASE WHEN COALESCE(releases.poster_file, me.poster_file) IS NULL
                                OR COALESCE(releases.poster_file, me.poster_file) = '' THEN 1 END) AS missingPoster
            FROM releases
            JOIN sources s ON s.id = releases.source_id AND s.enabled = 1
            LEFT JOIN media_entities me ON me.id = releases.entity_id;
            """, cancellationToken: ct));
        var activeIndexers = summaryCounts.ReadSingle<int>();
        var (releasesCount, missingPoster) = summaryCounts.ReadSingle<(int, int)>();

        var providerStatsByKey = _providerStats.SnapshotByProvider();
        var indexerStats = _providerStats.IndexerSnapshot();

        var totalCalls = providerStatsByKey.Values.Sum(v => v.Calls);
        var totalFailures = providerStatsByKey.Values.Sum(v => v.Failures);

        var matchingPercent = releasesCount > 0
            ? (int)Math.Round(((releasesCount - missingPoster) / (double)releasesCount) * 100)
            : 0;

        var payload = new
        {
            version = GetAppVersion(),
            uptimeSeconds = (long)(DateTimeOffset.UtcNow - _startedAt).TotalSeconds,
            activeIndexers,
            totalQueries = indexerStats.Queries,
            totalCalls,
            totalFailures,
            releasesCount,
            matchingPercent = Math.Max(0, Math.Min(100, matchingPercent))
        };

        _cache.Set(cacheKey, payload, StatsCacheDuration);
        return Ok(payload);
    }

    // GET /api/system/stats/feedarr - Feedarr overview tab
    [EnableRateLimiting("stats-heavy")]
    [HttpGet("stats/feedarr")]
    public async Task<IActionResult> StatsFeedarr([FromQuery] int days = 30, CancellationToken ct = default)
    {
        days = days switch { 7 => 7, 90 => 90, _ => 30 };
        var cacheKey = $"system:stats:feedarr:v2:{days}";
        if (_cache.TryGetValue<object>(cacheKey, out var cached) && cached is not null)
            return Ok(cached);

        var sw = Stopwatch.StartNew();
        using var conn = _db.Open();

        var storage = await _storageCache.GetSnapshotAsync(ct);
        var dbSizeMb    = Math.Round(storage.DatabaseBytes / 1024d / 1024d, 2);
        var localPosters = storage.PostersTopLevelCount;

        var sinceTs = DateTimeOffset.UtcNow.AddDays(-days).ToUnixTimeSeconds();

        // Single round-trip for all scalar counts + the releases-per-day series.
        // QueryMultiple avoids 4 separate SQLite connections / statement round-trips.
        using var multi = conn.QueryMultiple(
            @"SELECT COALESCE(NULLIF(TRIM(r.unified_category), ''), '') as CategoryKey,
                     COUNT(*) as Count,
                     SUM(CASE WHEN COALESCE(r.poster_file, me.poster_file) IS NOT NULL
                               AND COALESCE(r.poster_file, me.poster_file) <> '' THEN 1 ELSE 0 END) as WithPoster
                FROM releases r
                JOIN sources s ON s.id = r.source_id AND s.enabled = 1
                LEFT JOIN media_entities me ON me.id=r.entity_id
                GROUP BY COALESCE(NULLIF(TRIM(r.unified_category), ''), '');
              SELECT COUNT(DISTINCT COALESCE(releases.poster_file, me.poster_file))
                FROM releases
                JOIN sources s ON s.id = releases.source_id AND s.enabled = 1
                LEFT JOIN media_entities me ON me.id = releases.entity_id
                WHERE COALESCE(releases.poster_file, me.poster_file) IS NOT NULL
                  AND COALESCE(releases.poster_file, me.poster_file) != '';
              SELECT COUNT(1) FROM release_arr_status WHERE in_sonarr = 1;
              SELECT COUNT(1) FROM release_arr_status WHERE in_radarr = 1;
              SELECT date(created_at_ts, 'unixepoch') as date, COUNT(*) as count
                FROM releases
                WHERE created_at_ts > @sinceTs
                GROUP BY date
                ORDER BY date;",
            new { sinceTs });

        var coverageByCategory = multi.Read<PosterCategoryCoverage>().ToList();
        var releasesCount = coverageByCategory.Sum(row => row.Count);
        var missingPosters = coverageByCategory.Sum(row => row.Count - row.WithPoster);
        var distinctPosterFiles = multi.ReadSingle<int>();
        var sonarrMatchCount  = multi.ReadSingle<int>();
        var radarrMatchCount  = multi.ReadSingle<int>();
        var releasesPerDay    = multi.Read<(string date, int count)>()
                                    .Select(r => new { date = r.date, count = r.count })
                                    .ToList();

        var matchingEvidence = StatsRepository.ReadMatchingEvidence(conn);
        var capturedAt = DateTimeOffset.UtcNow;
        var dailyActivity = StatsDashboardProjection.DailyActivity(
            releasesPerDay.Select(row => (row.date, row.count)), days, capturedAt);

        sw.Stop();
        _log.LogInformation(
            "StatsFeedarr DB batch completed in {ElapsedMs}ms (days={Days}, releases={Releases})",
            sw.ElapsedMilliseconds, days, releasesCount);

        // Poster reuse stats
        var releasesWithPoster = releasesCount - missingPosters;
        var matchingPercent = releasesCount > 0
            ? (int)Math.Round(((double)releasesWithPoster / releasesCount) * 100)
            : 0;
        var posterReuseRatio = distinctPosterFiles > 0
            ? Math.Round((double)releasesWithPoster / distinctPosterFiles, 1)
            : 0.0;

        // Storage breakdown (cached)
        var databaseBytes = storage.DatabaseBytes;
        var postersBytes = storage.PostersBytes;
        var backupsBytes = storage.BackupsBytes;

        // Arr apps stats (single query, no N+1)
        var arrApps = conn.Query<ArrAppStatsRow>(
            """
            SELECT
                a.id as Id,
                a.name as Name,
                a.type as Type,
                a.is_enabled as IsEnabled,
                COALESCE(li.library_count, 0) as LibraryCount,
                s.last_sync_at as LastSyncAt,
                COALESCE(s.last_sync_count, 0) as LastSyncCount,
                s.last_error as LastError
            FROM arr_applications a
            LEFT JOIN (
                SELECT app_id, COUNT(*) as library_count
                FROM arr_library_items
                GROUP BY app_id
            ) li ON li.app_id = a.id
            LEFT JOIN arr_sync_status s ON s.app_id = a.id
            ORDER BY a.type, a.name;
            """
        ).Select(row => new
        {
            id = row.Id,
            name = row.Name,
            type = row.Type,
            enabled = row.IsEnabled == 1,
            libraryCount = row.LibraryCount,
            lastSyncAt = row.LastSyncAt,
            lastSyncCount = row.LastSyncCount,
            lastError = row.LastError,
            displayCount = row.Type switch
            {
                "sonarr" => sonarrMatchCount,
                "radarr" => radarrMatchCount,
                "overseerr" => Math.Max(0, row.LastSyncCount),
                "jellyseerr" => Math.Max(0, row.LastSyncCount),
                "seer" => Math.Max(0, row.LastSyncCount),
                _ => 0
            },
            countMode = row.Type is "sonarr" or "radarr" ? "matches" : "requests"
        }).ToList();

        var payload = new
        {
            version = GetAppVersion(),
            uptimeSeconds = (long)(DateTimeOffset.UtcNow - _startedAt).TotalSeconds,
            dbSizeMB = dbSizeMb,
            localPosters,
            releasesCount,
            missingPosters,
            releasesWithPoster,
            matchingPercent,
            distinctPosterFiles,
            posterReuseRatio,
            coverageByCategory,
            matchingEvidence,
            dailyActivity,
            capturedAt,
            activityScope = "retained-releases-by-created-date-utc",
            providerCounterScope = "persisted-cumulative-engine-unspecified",
            releasesPerDay,
            sonarrMatchedCount = sonarrMatchCount,
            radarrMatchedCount = radarrMatchCount,
            storage = new { databaseBytes, postersBytes, backupsBytes },
            arrApps
        };

        _cache.Set(cacheKey, payload, StatsCacheDuration);
        return Ok(payload);
    }

    // GET /api/system/stats/indexers - Indexers tab
    // Cursor mode:  ?limit=N&cursor=<token>&direction=next|prev  (keyset, O(log n))
    // Offset mode:  ?limit=N&offset=M  (legacy, kept for compat)
    [EnableRateLimiting("stats-heavy")]
    [HttpGet("stats/indexers")]
    public IActionResult StatsIndexers(
        [FromQuery] int limit = 100,
        [FromQuery] string? cursor = null,
        [FromQuery] string direction = "next",
        [FromQuery] int offset = 0)
    {
        limit = Math.Clamp(limit, 1, 500);

        // ── Validate cursor early ─────────────────────────────────────────────
        IndexerCategoryCursor? decoded = null;
        var cursorMode = !string.IsNullOrWhiteSpace(cursor);
        if (cursorMode)
        {
            if (!CursorHelper.TryDecode<IndexerCategoryCursor>(cursor, out decoded) || decoded is null)
                return BadRequest(new { error = "Cursor invalide : impossible de décoder le jeton." });
        }

        var isPrev   = string.Equals(direction, "prev", StringComparison.OrdinalIgnoreCase);
        var cacheKey = cursorMode
            ? $"system:stats:indexers:v4:mode=cursor:l{limit}:c{cursor}:d{direction}"
            : $"system:stats:indexers:v4:mode=offset:l{limit}:o{Math.Max(0, offset)}";

        if (_cache.TryGetValue<object>(cacheKey, out var cached) && cached is not null)
            return Ok(cached);

        using var conn = _db.Open();

        // Single round-trip for the two scalar counts.
        using var indexerCounts = conn.QueryMultiple(
            "SELECT COUNT(1) FROM sources WHERE enabled=1;" +
            "SELECT COUNT(1) FROM sources;");
        var activeIndexers = indexerCounts.ReadSingle<int>();
        var totalIndexers  = indexerCounts.ReadSingle<int>();
        var indexerStats   = _providerStats.IndexerSnapshot();
        var sourceRows     = GetSourceStatsRows(conn);

        var indexerStatsBySource = sourceRows
            .Where(r => r.Enabled == 1)
            .Select(r => new { id = r.Id, name = r.Name, color = r.Color, releaseCount = r.ReleaseCount, lastStatus = r.LastStatus })
            .OrderByDescending(r => r.releaseCount)
            .ToList();

        var avgResponseMsBySourceId = conn.Query<(long sourceId, double avgMs)>(
            """
            SELECT a.source_id as sourceId,
                   AVG(CAST(json_extract(a.data_json, '$.elapsedMs') AS REAL)) as avgMs
            FROM activity_log a
            JOIN sources s ON s.id = a.source_id
            WHERE a.source_id IS NOT NULL
              AND lower(a.event_type) = 'sync'
              AND a.data_json IS NOT NULL
              AND json_valid(a.data_json) = 1
              AND json_extract(a.data_json, '$.elapsedMs') IS NOT NULL
              AND s.enabled = 1
            GROUP BY a.source_id
            """
        ).ToDictionary(k => k.sourceId, v => v.avgMs);

        var indexerResponseMsBySource = sourceRows
            .Where(r => r.Enabled == 1)
            .Select(r => new
            {
                id = r.Id, name = r.Name,
                avgMs = (int)Math.Round(avgResponseMsBySourceId.TryGetValue(r.Id, out var ms) ? ms : 0d)
            })
            .OrderByDescending(r => r.avgMs)
            .ThenBy(r => r.name)
            .ToList();

        var indexerDetails = sourceRows
            .Select(r => new
            {
                id = r.Id, name = r.Name, color = r.Color, enabled = r.Enabled == 1,
                syncElapsedMs = avgResponseMsBySourceId.TryGetValue(r.Id, out var elapsed) ? (double?)Math.Round(elapsed) : null,
                releaseCount = r.ReleaseCount, lastSyncAtTs = r.LastSyncAtTs,
                lastStatus = r.LastStatus, lastError = r.LastError, lastItemCount = r.LastItemCount
            })
            .OrderByDescending(r => r.releaseCount)
            .ToList();

        // ── releasesByCategoryByIndexer (cursor or offset) ────────────────────
        List<(long sourceId, string sourceName, string unifiedCategory, int categoryId, int count)> catRows;

        if (cursorMode && decoded is not null)
        {
            // Stable sort: s.name ASC, count DESC, s.id ASC, unifiedCategory ASC
            var havingClause = isPrev
                ? """
                  HAVING (
                      s.name < @sourceName
                      OR (s.name = @sourceName AND COUNT(*) > @count)
                      OR (s.name = @sourceName AND COUNT(*) = @count AND s.id < @sourceId)
                      OR (s.name = @sourceName AND COUNT(*) = @count AND s.id = @sourceId
                          AND COALESCE(NULLIF(TRIM(r.unified_category),''),'Autre') < @unifiedCategory)
                  )
                  """
                : """
                  HAVING (
                      s.name > @sourceName
                      OR (s.name = @sourceName AND COUNT(*) < @count)
                      OR (s.name = @sourceName AND COUNT(*) = @count AND s.id > @sourceId)
                      OR (s.name = @sourceName AND COUNT(*) = @count AND s.id = @sourceId
                          AND COALESCE(NULLIF(TRIM(r.unified_category),''),'Autre') > @unifiedCategory)
                  )
                  """;
            var orderClause = isPrev
                ? "ORDER BY s.name DESC, COUNT(*) ASC, s.id DESC, COALESCE(NULLIF(TRIM(r.unified_category),''),'Autre') DESC"
                : "ORDER BY s.name ASC, COUNT(*) DESC, s.id ASC, COALESCE(NULLIF(TRIM(r.unified_category),''),'Autre') ASC";

            catRows = conn.Query<(long, string, string, int, int)>(
                $"""
                SELECT s.id as sourceId,
                       s.name as sourceName,
                       COALESCE(NULLIF(TRIM(r.unified_category),''),'Autre') as unifiedCategory,
                       MAX(r.category_id) as categoryId,
                       COUNT(*) as count
                FROM releases r
                JOIN sources s ON r.source_id = s.id
                WHERE s.enabled = 1
                GROUP BY s.id, s.name, COALESCE(NULLIF(TRIM(r.unified_category),''),'Autre')
                {havingClause}
                {orderClause}
                LIMIT @fetchLimit
                """,
                new
                {
                    sourceName      = decoded.SourceName,
                    count           = decoded.Count,
                    sourceId        = decoded.SourceId,
                    unifiedCategory = decoded.UnifiedCategory,
                    fetchLimit      = limit + 1,
                }
            ).ToList();
        }
        else
        {
            offset = Math.Max(0, offset);
            catRows = conn.Query<(long, string, string, int, int)>(
                """
                SELECT s.id as sourceId,
                       s.name as sourceName,
                       COALESCE(NULLIF(TRIM(r.unified_category),''),'Autre') as unifiedCategory,
                       MAX(r.category_id) as categoryId,
                       COUNT(*) as count
                FROM releases r
                JOIN sources s ON r.source_id = s.id
                WHERE s.enabled = 1
                GROUP BY s.id, s.name, COALESCE(NULLIF(TRIM(r.unified_category),''),'Autre')
                ORDER BY s.name ASC, count DESC, s.id ASC,
                         COALESCE(NULLIF(TRIM(r.unified_category),''),'Autre') ASC
                LIMIT @limit OFFSET @offset
                """,
                new { limit, offset }
            ).ToList();
        }

        var hasMore = cursorMode && catRows.Count > limit;
        if (hasMore) catRows.RemoveAt(catRows.Count - 1);
        if (cursorMode && isPrev) catRows.Reverse();

        var releasesByCategoryByIndexer = catRows.Select(r => new
        {
            sourceId = r.sourceId, sourceName = r.sourceName,
            unifiedCategory = r.unifiedCategory, categoryId = r.categoryId, count = r.count
        }).ToList();

        // ── Build pagination metadata ──────────────────────────────────────────
        object paginationMeta;
        if (cursorMode)
        {
            string? nextCursor = null, prevCursor = null;
            if (catRows.Count > 0)
            {
                var first = catRows[0];
                var last  = catRows[^1];
                nextCursor = CursorHelper.Encode(new IndexerCategoryCursor(last.sourceName,  last.count,  last.sourceId,  last.unifiedCategory));
                prevCursor = CursorHelper.Encode(new IndexerCategoryCursor(first.sourceName, first.count, first.sourceId, first.unifiedCategory));
            }
            paginationMeta = new
            {
                mode = "cursor", limit,
                nextCursor = isPrev ? nextCursor : (hasMore ? nextCursor : null),
                prevCursor = isPrev ? (hasMore ? prevCursor : null) : prevCursor,
                hasMore,
            };
        }
        else
        {
            paginationMeta = new { mode = "offset", limit, offset };
        }

        var payload = new
        {
            activeIndexers, totalIndexers,
            queries = indexerStats.Queries, failures = indexerStats.Failures,
            syncJobs = indexerStats.SyncJobs, syncFailures = indexerStats.SyncFailures,
            indexerStatsBySource, indexerResponseMsBySource, releasesByCategoryByIndexer, indexerDetails,
            pagination = paginationMeta,
        };

        _cache.Set(cacheKey, payload, StatsCacheDuration);
        return Ok(payload);
    }

    // GET /api/system/stats/providers - Providers tab
    // Cursor mode:  ?limit=N&cursor=<token>&direction=next|prev  (keyset, O(log n))
    // Offset mode:  ?limit=N&offset=M  (legacy, kept for compat)
    [EnableRateLimiting("stats-heavy")]
    [HttpGet("stats/providers")]
    public IActionResult StatsProviders(
        [FromQuery] int limit = 100,
        [FromQuery] string? cursor = null,
        [FromQuery] string direction = "next",
        [FromQuery] int offset = 0)
    {
        limit = Math.Clamp(limit, 1, 500);

        // ── Cursor mode ───────────────────────────────────────────────────────
        if (!string.IsNullOrWhiteSpace(cursor))
        {
            if (!CursorHelper.TryDecode<ProviderCursor>(cursor, out var decoded) || decoded is null)
                return BadRequest(new { error = "Cursor invalide : impossible de décoder le jeton." });

            var isPrev = string.Equals(direction, "prev", StringComparison.OrdinalIgnoreCase);
            var cacheKey = $"system:stats:providers:v4:mode=cursor:l{limit}:c{cursor}:d{direction}";

            if (_cache.TryGetValue<object>(cacheKey, out var cached) && cached is not null)
                return Ok(cached);

            using var conn = _db.Open();
            var stats = _providerStats.SnapshotByProvider();
            var basePayload = ToProviderStatsPayload(stats);

            // Keyset WHERE condition and ORDER BY depend on direction
            var havingClause = isPrev
                ? "HAVING COUNT(1) > @matchedCount OR (COUNT(1) = @matchedCount AND providerKey < @providerKey)"
                : "HAVING COUNT(1) < @matchedCount OR (COUNT(1) = @matchedCount AND providerKey > @providerKey)";
            var orderClause = isPrev
                ? "ORDER BY COUNT(1) ASC, providerKey DESC"
                : "ORDER BY COUNT(1) DESC, providerKey ASC";

            var rows = conn.Query<(string ProviderKey, long MatchedCount)>(
                $"""
                SELECT providerKey, COUNT(1) as matchedCount
                FROM (
                    SELECT LOWER(TRIM(COALESCE(
                        NULLIF(me.ext_provider, ''),
                        NULLIF(r.ext_provider, ''),
                        NULLIF(r.poster_provider, '')
                    ))) as providerKey
                    FROM releases r
                    LEFT JOIN media_entities me ON me.id = r.entity_id
                ) x
                WHERE providerKey IS NOT NULL AND providerKey <> ''
                GROUP BY providerKey
                {havingClause}
                {orderClause}
                LIMIT @fetchLimit
                """,
                new { matchedCount = decoded.MatchedCount, providerKey = decoded.ProviderKey, fetchLimit = limit + 1 }
            ).ToList();

            var hasMore = rows.Count > limit;
            if (hasMore) rows.RemoveAt(rows.Count - 1);

            if (isPrev)
            {
                rows.Reverse();   // restore original DESC order
                // After reversing: items[0] was last fetched → prevCursor; items[^1] was first fetched → nextCursor
            }

            string? nextCursor = null, prevCursor = null;
            if (rows.Count > 0)
            {
                var first = rows[0];
                var last  = rows[^1];
                nextCursor = CursorHelper.Encode(new ProviderCursor(last.MatchedCount,  last.ProviderKey));
                prevCursor = CursorHelper.Encode(new ProviderCursor(first.MatchedCount, first.ProviderKey));
            }

            // In cursor mode, return list (preserves server-side order) instead of dict
            var matchingList = rows.Select(r => new { providerKey = r.ProviderKey, matchedCount = r.MatchedCount }).ToList();
            basePayload["_matchingByProvider"] = matchingList;
            basePayload["_pagination"] = new
            {
                mode = "cursor",
                limit,
                nextCursor = isPrev ? nextCursor : (hasMore ? nextCursor : null),
                prevCursor = isPrev ? (hasMore ? prevCursor : null) : prevCursor,
                hasMore,
            };

            _cache.Set(cacheKey, (object)basePayload, StatsCacheDuration);
            return Ok(basePayload);
        }

        // ── Offset mode (legacy fallback) ─────────────────────────────────────
        offset = Math.Max(0, offset);
        var offsetCacheKey = $"system:stats:providers:v4:mode=offset:l{limit}:o{offset}";
        if (_cache.TryGetValue<object>(offsetCacheKey, out var cachedOffset) && cachedOffset is not null)
            return Ok(cachedOffset);

        using var connOffset = _db.Open();
        var statsOffset = _providerStats.SnapshotByProvider();
        var offsetPayload = ToProviderStatsPayload(statsOffset);

        var matchingByProvider = connOffset.Query<(string ProviderKey, long MatchedCount)>(
            """
            SELECT providerKey, COUNT(1) as matchedCount
            FROM (
                SELECT LOWER(TRIM(COALESCE(
                    NULLIF(me.ext_provider, ''),
                    NULLIF(r.ext_provider, ''),
                    NULLIF(r.poster_provider, '')
                ))) as providerKey
                FROM releases r
                LEFT JOIN media_entities me ON me.id = r.entity_id
            ) x
            WHERE providerKey IS NOT NULL AND providerKey <> ''
            GROUP BY providerKey
            ORDER BY matchedCount DESC, providerKey ASC
            LIMIT @limit OFFSET @offset
            """,
            new { limit, offset }
        ).ToDictionary(
            x => x.ProviderKey,
            x => x.MatchedCount,
            StringComparer.OrdinalIgnoreCase);

        offsetPayload["_matchingByProvider"] = matchingByProvider;
        offsetPayload["_pagination"] = new { mode = "offset", limit, offset };
        _cache.Set(offsetCacheKey, (object)offsetPayload, StatsCacheDuration);
        return Ok(offsetPayload);
    }

    // GET /api/system/stats/releases - Releases tab
    [EnableRateLimiting("stats-heavy")]
    [HttpGet("stats/releases")]
    public IActionResult StatsReleases()
    {
        const string cacheKey = "system:stats:releases:v2";
        if (_cache.TryGetValue<object>(cacheKey, out var cached) && cached is not null)
            return Ok(cached);

        using var conn = _db.Open();

        var releasesCount = conn.ExecuteScalar<int>(
            "SELECT COUNT(1) FROM releases JOIN sources s ON s.id = releases.source_id AND s.enabled = 1;");
        var withPoster = conn.ExecuteScalar<int>(
            """
            SELECT COUNT(1)
            FROM releases
            JOIN sources s ON s.id = releases.source_id AND s.enabled = 1
            LEFT JOIN media_entities me ON me.id = releases.entity_id
            WHERE COALESCE(releases.poster_file, me.poster_file) IS NOT NULL
              AND COALESCE(releases.poster_file, me.poster_file) != '';
            """);
        var missingPoster = releasesCount - withPoster;

        var releasesByCategory = conn.Query<(string unifiedCategory, int count)>(
            """
            SELECT TRIM(unified_category) as unifiedCategory, COUNT(*) as count
            FROM releases
            JOIN sources s ON s.id = releases.source_id AND s.enabled = 1
            WHERE unified_category IS NOT NULL
              AND TRIM(unified_category) <> ''
            GROUP BY TRIM(unified_category)
            ORDER BY count DESC
            LIMIT 15
            """
        ).Select(r =>
        {
            var key = (r.unifiedCategory ?? string.Empty).Trim();
            return new
            {
                key,
                label = ToUnifiedCategoryLabel(key),
                count = r.count
            };
        }).ToList();

        var sizeDistribution = conn.Query<(string range, int count)>(
            @"SELECT
                CASE
                  WHEN size_bytes IS NULL OR size_bytes <= 0 THEN 'Inconnu'
                  WHEN size_bytes < 1073741824 THEN '< 1 Go'
                  WHEN size_bytes < 5368709120 THEN '1-5 Go'
                  WHEN size_bytes < 16106127360 THEN '5-15 Go'
                  WHEN size_bytes < 53687091200 THEN '15-50 Go'
                  ELSE '> 50 Go'
                END as range,
                COUNT(*) as count
              FROM releases
              GROUP BY range
              ORDER BY MIN(COALESCE(size_bytes, 0))"
        ).Select(r => new { range = r.range, count = r.count }).ToList();

        var seedersDistribution = conn.Query<(string range, int count)>(
            @"SELECT
                CASE
                  WHEN seeders IS NULL THEN 'Inconnu'
                  WHEN seeders = 0 THEN '0'
                  WHEN seeders <= 10 THEN '1-10'
                  WHEN seeders <= 50 THEN '11-50'
                  WHEN seeders <= 200 THEN '51-200'
                  ELSE '200+'
                END as range,
                COUNT(*) as count
              FROM releases
              GROUP BY range
              ORDER BY MIN(COALESCE(seeders, -1))"
        ).Select(r => new { range = r.range, count = r.count }).ToList();

        var topGrabbed = conn.Query<(string title, int grabs, int? seeders, long? sizeBytes, string? unifiedCategory, long sourceId, string sourceName, string? sourceColor)>(
            @"SELECT r.title, r.grabs, r.seeders, r.size_bytes as sizeBytes, r.unified_category as unifiedCategory,
                     r.source_id as sourceId, s.name as sourceName, s.color as sourceColor
              FROM releases r LEFT JOIN sources s ON s.id=r.source_id
              WHERE r.grabs IS NOT NULL AND r.grabs > 0
              ORDER BY r.grabs DESC
              LIMIT 20"
        ).Select(r =>
        {
            var key = (r.unifiedCategory ?? string.Empty).Trim();
            return new
            {
                title = r.title,
                sourceId = r.sourceId, sourceName = r.sourceName, sourceColor = r.sourceColor,
                grabs = r.grabs,
                seeders = r.seeders ?? 0,
                seedersKnown = r.seeders.HasValue,
                sizeBytes = r.sizeBytes ?? 0,
                sizeKnown = r.sizeBytes.HasValue,
                categoryKey = key,
                categoryLabel = ToUnifiedCategoryLabel(key)
            };
        }).ToList();

        var payload = new
        {
            releasesCount, withPoster, missingPoster,
            releasesByCategory, sizeDistribution, seedersDistribution, topGrabbed
        };

        _cache.Set(cacheKey, payload, StatsCacheDuration);
        return Ok(payload);
    }

    private static string ToUnifiedCategoryLabel(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return "Autre";

        if (UnifiedCategoryMappings.TryParse(key, out var parsed))
            return UnifiedCategoryMappings.ToLabel(parsed);

        if (UnifiedCategoryMappings.TryParseKey(key, out var parsedFromKey))
            return UnifiedCategoryMappings.ToLabel(parsedFromKey);

        return key;
    }

    // GET /api/system/stats - Extended statistics for dashboard (legacy)
    [EnableRateLimiting("stats-heavy")]
    [HttpGet("stats")]
    public async Task<IActionResult> Stats(CancellationToken ct)
    {
        const string cacheKey = "system:stats:legacy:v1";
        if (_cache.TryGetValue<object>(cacheKey, out var cached) && cached is not null)
            return Ok(cached);

        ct.ThrowIfCancellationRequested();

        using var conn = _db.Open();

        // Basic counts — single round-trip via QueryMultiple.
        using var legacyCounts = conn.QueryMultiple(
            "SELECT COUNT(1) FROM sources WHERE enabled=1;" +
            "SELECT COUNT(1) FROM sources;" +
            "SELECT COUNT(1) FROM releases;");
        var activeIndexers = legacyCounts.ReadSingle<int>();
        var totalIndexers  = legacyCounts.ReadSingle<int>();
        var releasesCount  = legacyCounts.ReadSingle<int>();

        var storage = await _storageCache.GetSnapshotAsync(ct);
        var dbSizeMb = Math.Round(storage.DatabaseBytes / 1024d / 1024d, 2);
        var localPosters = storage.PostersTopLevelCount;

        // Provider stats
        var providerStats = _providerStats.SnapshotByProvider();
        var indexerStats = _providerStats.IndexerSnapshot();

        // Releases by category (for charts)
        var releasesByCategory = conn.Query<(int categoryId, int count)>(
            @"SELECT category_id, COUNT(*) as count
              FROM releases
              WHERE category_id IS NOT NULL
              GROUP BY category_id
              ORDER BY count DESC
              LIMIT 10"
        ).Select(r => new { categoryId = r.categoryId, count = r.count }).ToList();

        // Indexer stats by source (for charts)
        var sourceRows = GetSourceStatsRows(conn);
        var indexerStatsBySource = sourceRows
            .Where(r => r.Enabled == 1)
            .Select(r => new
            {
                id = r.Id,
                name = r.Name,
                releaseCount = r.ReleaseCount,
                lastStatus = r.LastStatus
            })
            .OrderByDescending(r => r.releaseCount)
            .ToList();

        // Releases by category by indexer (for stacked bar chart)
        var releasesByCategoryByIndexer = conn.Query<(long sourceId, string sourceName, int categoryId, int count)>(
            @"SELECT s.id as sourceId, s.name as sourceName, r.category_id as categoryId, COUNT(*) as count
              FROM releases r
              JOIN sources s ON r.source_id = s.id
              WHERE s.enabled = 1 AND r.category_id IS NOT NULL
              GROUP BY s.id, s.name, r.category_id
              ORDER BY s.name, count DESC"
        ).Select(r => new {
            sourceId = r.sourceId,
            sourceName = r.sourceName,
            categoryId = r.categoryId,
            count = r.count
        }).ToList();

        var payload = new
        {
            // Summary cards
            activeIndexers,
            totalIndexers,
            totalQueries = indexerStats.Queries,
            totalSyncJobs = indexerStats.SyncJobs,
            dbSizeMB = dbSizeMb,
            localPosters,
            releasesCount,

            // Provider stats
            providers = ToProviderStatsPayload(providerStats),

            // Indexer stats
            indexers = new
            {
                queries = indexerStats.Queries,
                failures = indexerStats.Failures,
                syncJobs = indexerStats.SyncJobs,
                syncFailures = indexerStats.SyncFailures
            },

            // Chart data
            releasesByCategory,
            indexerStatsBySource,
            releasesByCategoryByIndexer
        };

        _cache.Set(cacheKey, payload, StatsCacheDuration);
        return Ok(payload);
    }

    private static Dictionary<string, object> ToProviderStatsPayload(IReadOnlyDictionary<string, ProviderStats> statsByProvider)
    {
        return statsByProvider.ToDictionary(
            kvp => kvp.Key,
            kvp => (object)new
            {
                calls = kvp.Value.Calls,
                failures = kvp.Value.Failures,
                avgMs = kvp.Value.AvgMs
            },
            StringComparer.OrdinalIgnoreCase);
    }

    private static List<SourceStatsRow> GetSourceStatsRows(IDbConnection conn)
    {
        return conn.Query<SourceStatsRow>(
            """
            SELECT s.id as Id,
                   s.name as Name,
                   s.color as Color,
                   s.enabled as Enabled,
                   s.last_sync_at_ts as LastSyncAtTs,
                   COALESCE(s.last_status, '') as LastStatus,
                   s.last_error as LastError,
                   COALESCE(s.last_item_count, 0) as LastItemCount,
                   COALESCE(rc.cnt, 0) as ReleaseCount
            FROM sources s
            LEFT JOIN (
                SELECT source_id, COUNT(1) as cnt
                FROM releases
                GROUP BY source_id
            ) rc ON rc.source_id = s.id;
            """
        ).ToList();
    }

}
