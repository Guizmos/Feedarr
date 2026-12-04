using Feedarr.Api.Models.Settings;
using Feedarr.Api.Services.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Dapper;
using Feedarr.Api.Data;
using Feedarr.Api.Models.Badges;
using System.Dynamic;
using System.Text.Json;

namespace Feedarr.Api.Data.Repositories;

public sealed class ActivityRepository
{
    private const string LogsScope = "(event_type IS NULL OR lower(event_type) <> 'sync')";
    private const string NormalizedLevel = "lower(trim(level))";
    private static readonly string[] InfoLevels = ["info", "information"];
    private static readonly string[] WarnLevels = ["warn", "warning"];
    private static readonly string[] ErrorLevels = ["error", "critical", "fatal"];

    private readonly Db _db;
    private readonly Feedarr.Api.Services.RuntimeLogLevel? _levels;
    private readonly Feedarr.Api.Services.BadgeSignal _signal;

    private readonly ILogger<ActivityRepository> _logger;
    private long _nextWriteWarning;

    public ActivityRepository(Db db, Feedarr.Api.Services.BadgeSignal signal,
        Feedarr.Api.Services.RuntimeLogLevel? levels = null, ILogger<ActivityRepository>? logger = null)
    {
        _db = db;
        _levels = levels;
        _logger = logger ?? NullLogger<ActivityRepository>.Instance;
        _signal = signal;
    }

    // Separate retention contract: neither general retention nor sync history is involved.
    public void WriteDiagnostics(IReadOnlyList<Feedarr.Api.Services.Diagnostics.DiagnosticRecord> batch, long now)
    {
        if (batch.Count > 50) throw new ArgumentOutOfRangeException(nameof(batch));
        using var conn = _db.Open();
        conn.DefaultTimeout = 1;
        conn.Execute("PRAGMA busy_timeout=100;");
        using var tx = conn.BeginTransaction();
        var changed = conn.Execute("DELETE FROM activity_log WHERE id IN (SELECT id FROM activity_log WHERE event_type='diagnostic' AND created_at_ts < @cutoff ORDER BY created_at_ts,id LIMIT 250)", new { cutoff = now - 7 * 86400 }, tx);
        var count = conn.ExecuteScalar<int>("SELECT count(*) FROM activity_log WHERE event_type='diagnostic'", transaction: tx);
        var remove = Math.Min(250, Math.Max(0, count + batch.Count - 10000));
        if (remove > 0) changed += conn.Execute("DELETE FROM activity_log WHERE id IN (SELECT id FROM activity_log WHERE event_type='diagnostic' ORDER BY created_at_ts,id LIMIT @remove)", new { remove }, tx);
        if (count - remove + batch.Count <= 10000)
            foreach (var item in batch)
                if (item.Timestamp >= now - 7 * 86400)
                    changed += conn.Execute("INSERT INTO activity_log(level,event_type,message,data_json,created_at_ts) VALUES(@Level,'diagnostic',@Message,@Data,@Timestamp)", item, tx);
        tx.Commit();
        if (changed > 0) _signal.NotifyLogsChanged();
    }

    private static class DefaultCollection
    {
        internal static readonly LoggingCollectionPolicy Policy = new(new LoggingSettings());
    }

    // Nullable value type so conditional access skips message and payload construction on rejection.
    internal ActivityWrite? BeginEvent(string eventId, LogLevel level, string eventType)
    {
        if (string.Equals(eventType, "sync", StringComparison.OrdinalIgnoreCase) ||
            !(_levels?.ShouldCollectDirect(eventId, level) ?? DefaultCollection.Policy.ShouldCollectDirect(eventId, level)))
            return null;

        var storedLevel = level switch
        {
            LogLevel.Trace => "trace",
            LogLevel.Debug => "debug",
            LogLevel.Information => "info",
            LogLevel.Warning => "warn",
            LogLevel.Error => "error",
            LogLevel.Critical => "critical",
            _ => throw new ArgumentOutOfRangeException(nameof(level))
        };
        return new ActivityWrite(this, storedLevel, eventType);
    }

    internal readonly struct ActivityWrite(ActivityRepository repository, string level, string eventType)
    {
        internal void Write(long? sourceId, string message, string? dataJson = null)
            => repository.Insert(sourceId, level, eventType, message, dataJson, history: false);

        internal void WriteData<T>(long? sourceId, string message, T data)
            => Write(sourceId, message, JsonSerializer.Serialize(data));
    }

    public void Add(long? sourceId, string level, string eventType, string message, string? dataJson = null)
    {
        // Sync is the durable history contract, not a technical log-level filter.
        var history = string.Equals(eventType, "sync", StringComparison.OrdinalIgnoreCase);
        if (_levels is not null && !history &&
            !_levels.IsEnabled(Feedarr.Api.Services.RuntimeLogLevel.Parse(level))) return;
        Insert(sourceId, level, eventType, message, dataJson, history);
    }

    private void Insert(long? sourceId, string level, string eventType, string message, string? dataJson, bool history)
    {
        int inserted;
        try
        {
            using var conn = _db.Open();
            inserted = conn.Execute(
                """
                INSERT INTO activity_log(source_id, level, event_type, message, data_json, created_at_ts)
                VALUES (@sid, @level, @etype, @msg, @data, @ts);
                """,
                new { sid = sourceId, level, etype = eventType, msg = message, data = dataJson, ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
        }
        catch (Exception ex) when (!history && ex is (SqliteException or IOException or UnauthorizedAccessException))
        {
            ReportWriteFailure(ex);
            return;
        }

        if (!history && inserted > 0) _signal.NotifyLogsChanged();
    }

    internal void ReportWriteFailure(Exception error)
    {
        var now = Environment.TickCount64;
        var next = Volatile.Read(ref _nextWriteWarning);
        if (now < next || Interlocked.CompareExchange(ref _nextWriteWarning, now + 60_000, next) != next)
            return;

        using var suppression = DiagnosticLogBuffer.Suppress();
        try
        {
            _logger.LogError("Activity log storage unavailable. Log entries may be dropped. failureType={FailureType} sqliteCode={SqliteCode}",
                error.GetType().Name, (error as SqliteException)?.SqliteErrorCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failing fallback sink must not turn a dropped log into a business failure.
        }
    }

    // Only sync producers may mark proven technical events. Historical/unmarked
    // rows and every other event family remain durable by default.
    internal void AddTechnicalSync(long sourceId, string level, string message, string? dataJson = null)
    {
        System.Text.Json.Nodes.JsonObject? data;
        try { data = dataJson is null ? new() : System.Text.Json.Nodes.JsonNode.Parse(dataJson) as System.Text.Json.Nodes.JsonObject; }
        catch (JsonException) { data = null; }
        if (data is null) { Add(sourceId, level, "sync", message, dataJson); return; }
        data["retentionClass"] = "technical-sync-v1";
        Add(sourceId, level, "sync", message, data.ToJsonString());
    }

    public IEnumerable<dynamic> List(int limit = 100, long? sourceId = null, string? eventType = null, string? level = null, string? scope = null)
    {
        using var conn = _db.Open();
        limit = Math.Clamp(limit, 1, 500);

        var where = new List<string>();
        var args = new DynamicParameters();
        args.Add("lim", limit);

        if (string.Equals(scope, "logs", StringComparison.OrdinalIgnoreCase))
            where.Add(LogsScope);
        else if (string.Equals(scope, "history", StringComparison.OrdinalIgnoreCase))
            where.Add("lower(event_type) = 'sync'");

        if (sourceId is not null)
        {
            where.Add("source_id = @sid");
            args.Add("sid", sourceId.Value);
        }

        if (!string.IsNullOrWhiteSpace(eventType))
        {
            where.Add("lower(event_type) = lower(@etype)");
            args.Add("etype", eventType.Trim());
        }

        if (!string.IsNullOrWhiteSpace(level))
        {
            where.Add("level = @lvl");
            args.Add("lvl", level.Trim());
        }

        var whereSql = where.Count > 0 ? $"WHERE {string.Join(" AND ", where)}" : "";

        var sql = $"""
            SELECT id,
                   source_id as sourceId,
                   level,
                   event_type as eventType,
                   message,
                   data_json as dataJson,
                   created_at_ts as createdAt
            FROM activity_log
            {whereSql}
            ORDER BY created_at_ts DESC
            LIMIT @lim;
            """;

        var rows = conn.Query<ActivityLogRow>(sql, args).ToList();
        EnrichSyncCategories(conn, rows);
        return rows.Select(MapToDynamic).ToList();
    }

    public object ListLogsPage(int page = 1, int pageSize = 15, string? eventType = null, string? level = null, string? search = null)
    {
        pageSize = Math.Clamp(pageSize, 1, 200);
        var where = new List<string> { LogsScope };
        var args = new DynamicParameters();
        if (!string.IsNullOrWhiteSpace(eventType))
        {
            where.Add("lower(event_type) = lower(@eventType)"); args.Add("eventType", eventType.Trim());
        }
        if (!string.IsNullOrWhiteSpace(level))
        {
            var key = level.Trim().ToLowerInvariant();
            var aliases = key switch
            {
                _ when InfoLevels.Contains(key) => InfoLevels,
                _ when WarnLevels.Contains(key) => WarnLevels,
                _ when ErrorLevels.Contains(key) => ErrorLevels,
                _ => new[] { key }
            };
            where.Add($"{NormalizedLevel} IN @levels"); args.Add("levels", aliases);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            if (term.Length > 200) term = term[..200];
            args.Add("search", "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%");
            where.Add("(message LIKE @search ESCAPE '\\' OR data_json LIKE @search ESCAPE '\\' OR event_type LIKE @search ESCAPE '\\' OR CAST(id AS TEXT) LIKE @search ESCAPE '\\' OR CAST(source_id AS TEXT) LIKE @search ESCAPE '\\')");
        }
        using var conn = _db.Open();
        using var transaction = conn.BeginTransaction(deferred: true);
        var condition = string.Join(" AND ", where);
        var total = conn.ExecuteScalar<long>($"SELECT count(*) FROM activity_log WHERE {condition}", args, transaction);
        var totalPages = Math.Max(1L, (total + pageSize - 1) / pageSize);
        var currentPage = (int)Math.Min(Math.Max(1, page), Math.Min(int.MaxValue, totalPages));
        args.Add("limit", pageSize); args.Add("offset", (long)(currentPage - 1) * pageSize);
        var rows = conn.Query<ActivityLogRow>($"""
            SELECT id, source_id AS sourceId, level, event_type AS eventType, message,
                   data_json AS dataJson, created_at_ts AS createdAt
            FROM activity_log WHERE {condition}
            ORDER BY created_at_ts DESC, id DESC LIMIT @limit OFFSET @offset
            """, args, transaction).ToList();
        var watermark = ReadActivityWatermark(conn, transaction);
        transaction.Commit();
        return new { items = rows.Select(MapToDynamic).ToList(), total, page = currentPage, pageSize, activityGeneration = watermark.Generation, activityThroughId = watermark.Sequence };
    }

    public void PurgeAll() => PurgeEntries("all", null);

    public void PurgeHistory() => PurgeEntries("history", null);

    public void PurgeLogs() => PurgeEntries("logs", null);

    public int PurgeOlderThan(int days, string? scope)
        => PurgeEntries(scope?.Trim().ToLowerInvariant(), DateTimeOffset.UtcNow.AddDays(-Math.Max(1, days)).ToUnixTimeSeconds());

    private int PurgeEntries(string? scope, long? cutoff)
    {
        using var conn = _db.Open();
        var dateFilter = cutoff.HasValue ? "created_at_ts < @cutoff" : "1=1";
        var args = new { cutoff };
        if (scope == "history")
            return conn.Execute($"DELETE FROM activity_log WHERE {dateFilter} AND lower(event_type) = 'sync';", args);

        if (scope == "logs")
        {
            var logs = conn.Execute($"DELETE FROM activity_log WHERE {dateFilter} AND {LogsScope};", args);
            if (logs > 0) _signal.NotifyLogsChanged();
            return logs;
        }

        using var tx = conn.BeginTransaction();
        var affectsLogs = conn.ExecuteScalar<bool>(
            $"SELECT EXISTS(SELECT 1 FROM activity_log WHERE {dateFilter} AND {LogsScope});", args, tx);
        var deleted = cutoff.HasValue
            ? conn.Execute($"DELETE FROM activity_log WHERE {dateFilter};", args, tx)
            : conn.Execute("DELETE FROM activity_log;", transaction: tx);
        tx.Commit();
        if (affectsLogs) _signal.NotifyLogsChanged();
        return deleted;
    }

    public int GetCount()
    {
        using var conn = _db.Open();
        return conn.ExecuteScalar<int>("SELECT COUNT(1) FROM activity_log;");
    }

    public BadgeActivitySummary GetBadgeSummary(
        long sinceTs,
        bool includeInfo,
        bool includeWarn,
        bool includeError,
        bool includeDebug = false,
        bool includeTrace = false,
        long? sinceId = null,
        string? generation = null)
    {
        var levels = new List<string>();
        if (includeInfo) levels.AddRange(InfoLevels);
        if (includeWarn) levels.AddRange(WarnLevels);
        if (includeError) levels.AddRange(ErrorLevels);
        if (includeDebug) levels.Add("debug");
        if (includeTrace) levels.Add("trace");

        using var conn = _db.Open();
        using var transaction = conn.BeginTransaction(deferred: true);
        var watermark = ReadActivityWatermark(conn, transaction);
        var throughId = Math.Max(0, sinceId ?? 0);
        if (sinceId.HasValue)
        {
            if ((!string.IsNullOrEmpty(generation) && generation != watermark.Generation) || throughId > watermark.Sequence)
                throughId = watermark.Sequence;
            else if (string.IsNullOrEmpty(generation) && sinceTs > 0)
                throughId = conn.ExecuteScalar<long>(
                    $"SELECT COALESCE(MIN(id) - 1, @sequence) FROM activity_log WHERE {LogsScope} AND created_at_ts >= @sinceTs;",
                    new { sinceTs, sequence = watermark.Sequence }, transaction);
        }

        var unreadBoundary = sinceId.HasValue ? "id > @throughId" : "created_at_ts > @sinceTs";
        var summary = conn.QuerySingle<(long LastTs, long LatestId, int UnreadCount, int Severity)>(
            $"""
            SELECT
              COALESCE((SELECT MAX(created_at_ts) FROM activity_log WHERE {LogsScope}), 0),
              COALESCE((SELECT MAX(id) FROM activity_log WHERE {LogsScope}), 0),
              COUNT(*),
              COALESCE(MAX(CASE
                WHEN {NormalizedLevel} IN @errors THEN 2
                WHEN {NormalizedLevel} IN @warnings THEN 1
                ELSE 0
              END), 0)
            FROM activity_log
            WHERE {unreadBoundary} AND {LogsScope} AND {NormalizedLevel} IN @levels;
            """,
            new { sinceTs = Math.Max(0L, sinceTs), throughId, levels, errors = ErrorLevels, warnings = WarnLevels }, transaction);
        transaction.Commit();

        var tone = summary.Severity switch { 2 => "error", 1 => "warn", _ => "info" };
        return new BadgeActivitySummary(summary.LastTs, summary.UnreadCount, tone, watermark.Generation, summary.LatestId, throughId, watermark.Sequence);
    }

    private static (string Generation, long Sequence) ReadActivityWatermark(
        System.Data.IDbConnection conn, System.Data.IDbTransaction transaction)
        => conn.QuerySingle<(string, long)>(
            """
            SELECT generation, COALESCE((SELECT seq FROM sqlite_sequence WHERE name = 'activity_log'), 0)
            FROM activity_log_generation;
            """, transaction: transaction);

    public void Purge()
    {
        PurgeAll();
    }

    public long GetLatestTsByEventType(string eventType)
    {
        using var conn = _db.Open();
        if (string.IsNullOrWhiteSpace(eventType)) return 0;
        return conn.ExecuteScalar<long?>(
            """
            SELECT MAX(created_at_ts)
            FROM activity_log
            WHERE event_type = @etype;
            """,
            new { etype = eventType.Trim() }
        ) ?? 0;
    }

    private static dynamic MapToDynamic(ActivityLogRow row)
    {
        IDictionary<string, object?> result = new ExpandoObject();
        result["id"] = row.Id;
        result["sourceId"] = row.SourceId;
        result["level"] = row.Level;
        result["eventType"] = row.EventType;
        result["message"] = row.Message;
        result["dataJson"] = row.DataJson;
        result["createdAt"] = row.CreatedAt;
        if (string.Equals(row.EventType, "sync", StringComparison.OrdinalIgnoreCase))
            result["categories"] = row.Categories;
        return result;
    }

    private static void EnrichSyncCategories(System.Data.IDbConnection conn, IReadOnlyList<ActivityLogRow> rows)
    {
        if (rows.Count == 0)
            return;

        var sourceIds = new HashSet<long>();
        var catIds = new HashSet<int>();
        var parsedByRowId = new Dictionary<long, ParsedSyncCategories>();

        foreach (var row in rows)
        {
            if (!string.Equals(row.EventType, "sync", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!row.SourceId.HasValue || row.SourceId.Value <= 0)
            {
                row.Categories = [];
                continue;
            }

            var parsed = ParseSyncCategories(row.DataJson, row.Message);
            row.Categories = [];
            parsedByRowId[row.Id] = parsed;

            if (parsed.CategoryIds.Count == 0)
                continue;

            sourceIds.Add(row.SourceId.Value);
            foreach (var catId in parsed.CategoryIds)
                catIds.Add(catId);
        }

        var lookup = new Dictionary<(long sourceId, int catId), CategoryLookupRow>();
        if (sourceIds.Count > 0 && catIds.Count > 0)
        {
            var lookupRows = conn.Query<CategoryLookupRow>(
                """
                SELECT source_id as SourceId,
                       cat_id as CatId,
                       name as Name,
                       unified_key as UnifiedKey,
                       unified_label as UnifiedLabel
                FROM source_categories
                WHERE source_id IN @sourceIds
                  AND cat_id IN @catIds;
                """,
                new
                {
                    sourceIds = sourceIds.ToArray(),
                    catIds = catIds.ToArray()
                });

            foreach (var row in lookupRows)
            {
                lookup[(row.SourceId, row.CatId)] = row;
            }
        }

        foreach (var row in rows)
        {
            if (!string.Equals(row.EventType, "sync", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!row.SourceId.HasValue || row.SourceId.Value <= 0)
                continue;
            if (!parsedByRowId.TryGetValue(row.Id, out var parsed))
                continue;

            var categories = new List<ActivityCategoryDto>();
            var seen = new HashSet<int>();
            foreach (var catId in parsed.CategoryIds)
            {
                if (!seen.Add(catId))
                    continue;

                var hint = parsed.Hints.TryGetValue(catId, out var resolvedHint) ? resolvedHint : null;
                if (!lookup.TryGetValue((row.SourceId.Value, catId), out var lookedUp))
                {
                    categories.Add(new ActivityCategoryDto
                    {
                        Id = catId,
                        Key = NormalizeCategoryKey(hint?.Key),
                        Label = !string.IsNullOrWhiteSpace(hint?.Label) ? hint!.Label! : $"Cat {catId}"
                    });
                    continue;
                }

                categories.Add(new ActivityCategoryDto
                {
                    Id = catId,
                    Key = NormalizeCategoryKey(!string.IsNullOrWhiteSpace(hint?.Key) ? hint!.Key : lookedUp.UnifiedKey),
                    Label = PickLabel(hint?.Label, lookedUp.UnifiedLabel, lookedUp.Name, catId)
                });
            }

            row.Categories = categories;
        }
    }

    private static ParsedSyncCategories ParseSyncCategories(string? dataJson, string? message)
    {
        var ids = new List<int>();
        var hints = new Dictionary<int, CategoryHint>();
        var seen = new HashSet<int>();

        if (!string.IsNullOrWhiteSpace(dataJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(dataJson);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("categoryIds", out var categoryIds) && categoryIds.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var raw in categoryIds.EnumerateArray())
                        {
                            var catId = TryReadCategoryId(raw);
                            if (!catId.HasValue || !seen.Add(catId.Value))
                                continue;
                            ids.Add(catId.Value);
                        }
                    }

                    if (root.TryGetProperty("categories", out var categories) && categories.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var raw in categories.EnumerateArray())
                        {
                            if (raw.ValueKind != JsonValueKind.Object)
                                continue;

                            if (!raw.TryGetProperty("id", out var idElement))
                                continue;
                            var catId = TryReadCategoryId(idElement);
                            if (!catId.HasValue)
                                continue;

                            if (seen.Add(catId.Value))
                                ids.Add(catId.Value);

                            var key = raw.TryGetProperty("key", out var keyElement) && keyElement.ValueKind == JsonValueKind.String
                                ? keyElement.GetString()
                                : null;
                            var label = raw.TryGetProperty("label", out var labelElement) && labelElement.ValueKind == JsonValueKind.String
                                ? labelElement.GetString()
                                : null;
                            hints[catId.Value] = new CategoryHint(key, label);
                        }
                    }
                }
            }
            catch
            {
                // Ignore malformed JSON, fall back to legacy message format.
            }
        }

        if (ids.Count == 0)
        {
            foreach (var catId in ParseCategoryIdsFromLegacyMessage(message))
            {
                if (seen.Add(catId))
                    ids.Add(catId);
            }
        }

        return new ParsedSyncCategories(ids, hints);
    }

    private static IEnumerable<int> ParseCategoryIdsFromLegacyMessage(string? message)
    {
        var rawMessage = (message ?? string.Empty).ToLowerInvariant();
        var parts = rawMessage.Split("cats=");
        if (parts.Length < 2)
            return [];

        var catsSection = parts[1].Split("missing=")[0];
        if (string.IsNullOrWhiteSpace(catsSection))
            return [];

        var ids = new List<int>();
        foreach (var token in catsSection.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var idToken = token.Split('=', StringSplitOptions.TrimEntries)[0];
            if (int.TryParse(idToken, out var parsedId) && parsedId > 0)
                ids.Add(parsedId);
        }

        return ids;
    }

    private static int? TryReadCategoryId(JsonElement raw)
    {
        return raw.ValueKind switch
        {
            JsonValueKind.Number when raw.TryGetInt32(out var id) && id > 0 => id,
            JsonValueKind.String when int.TryParse(raw.GetString(), out var id) && id > 0 => id,
            _ => null
        };
    }

    private static string? NormalizeCategoryKey(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var normalized = raw.Trim().ToLowerInvariant();
        return normalized.Length == 0 ? null : normalized;
    }

    private static string PickLabel(string? first, string? second, string? third, int catId)
    {
        if (!string.IsNullOrWhiteSpace(first))
            return first!;
        if (!string.IsNullOrWhiteSpace(second))
            return second!;
        if (!string.IsNullOrWhiteSpace(third))
            return third!;
        return $"Cat {catId}";
    }

    private sealed class ActivityLogRow
    {
        public long Id { get; init; }
        public long? SourceId { get; init; }
        public string? Level { get; init; }
        public string? EventType { get; init; }
        public string? Message { get; init; }
        public string? DataJson { get; init; }
        public long CreatedAt { get; init; }
        public IReadOnlyList<ActivityCategoryDto> Categories { get; set; } = [];
    }

    private sealed class CategoryLookupRow
    {
        public long SourceId { get; init; }
        public int CatId { get; init; }
        public string? Name { get; init; }
        public string? UnifiedKey { get; init; }
        public string? UnifiedLabel { get; init; }
    }

    private sealed class ActivityCategoryDto
    {
        public int Id { get; init; }
        public string Label { get; init; } = "";
        public string? Key { get; init; }
    }

    private sealed record CategoryHint(string? Key, string? Label);
    private sealed record ParsedSyncCategories(IReadOnlyList<int> CategoryIds, IReadOnlyDictionary<int, CategoryHint> Hints);
}
