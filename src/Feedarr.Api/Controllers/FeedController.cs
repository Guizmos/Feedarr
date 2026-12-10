using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Dapper;
using Feedarr.Api.Data;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Categories;
using Feedarr.Api.Helpers;
using Microsoft.Extensions.Caching.Memory;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Feedarr.Api.Controllers;

[ApiController]
[Route("api/feed")]
public sealed partial class FeedController : ControllerBase
{
    private readonly Db _db;
    private readonly UnifiedCategoryService _unified;
    private readonly IMemoryCache _cache;
    private readonly Action? _onTopCacheMissCompute;
    private static readonly TimeSpan TopCacheDuration = TimeSpan.FromSeconds(20);
    private static readonly ConcurrentDictionary<string, Lazy<object>> TopInFlight = new(StringComparer.Ordinal);
    // Tri-state schema probe cache: 0=unknown, 1=exists, -1=absent. Written once per process lifetime.
    private static int _schemaHasCategories;
    private static int _schemaHasFts;
    private static readonly Regex SearchTokenRegex = new(@"[\p{L}\p{N}\p{M}_-]+", RegexOptions.Compiled);
    private const int MaxFtsTokenLength = 64;
    private const int TopMaxHours = 24 * 7;
    private const int TopMaxTake = 50;
    private const int PagedFeedDefaultLimit = 50;
    private const int PagedFeedMaxLimit = 200;
    private const int PagedFeedCursorVersion = 2;
    private const int PagedFeedMaxCursorLength = 2048;
    private const string PagedPublishedAtSql =
        "CASE WHEN releases.published_at_ts IS NULL OR releases.published_at_ts < 0 THEN 0 ELSE releases.published_at_ts END";
    private const string PagedSeedersSql = "CAST(COALESCE(releases.seeders, 0) AS INTEGER)";
    private const string PagedGrabsSql = "CAST(COALESCE(releases.grabs, 0) AS INTEGER)";
    private const string PagedScoreSql = $"(({PagedGrabsSql}) * 5 + ({PagedSeedersSql}))";
    private const string TopWindowField = "published_at_ts";
    private const string UnifiedCategoryToKeySql =
        "CASE releases.unified_category " +
        "WHEN 'Film' THEN 'films' " +
        "WHEN 'Serie' THEN 'series' " +
        "WHEN 'Emission' THEN 'emissions' " +
        "WHEN 'Spectacle' THEN 'spectacle' " +
        "WHEN 'JeuWindows' THEN 'games' " +
        "WHEN 'Animation' THEN 'animation' " +
        "WHEN 'Anime' THEN 'anime' " +
        "WHEN 'Audio' THEN 'audio' " +
        "WHEN 'Book' THEN 'books' " +
        "WHEN 'Comic' THEN 'comics' " +
        "ELSE NULL END";
    private const string MappingKeyToCanonicalSql =
        "CASE lower(trim(COALESCE(scm.group_key, ''))) " +
        "WHEN '' THEN NULL " +
        "WHEN 'movie' THEN 'films' " +
        "WHEN 'movies' THEN 'films' " +
        "WHEN 'film' THEN 'films' " +
        "WHEN 'films' THEN 'films' " +
        "WHEN 'tv' THEN 'series' " +
        "WHEN 'serie' THEN 'series' " +
        "WHEN 'series' THEN 'series' " +
        "WHEN 'show' THEN 'emissions' " +
        "WHEN 'shows' THEN 'emissions' " +
        "WHEN 'emission' THEN 'emissions' " +
        "WHEN 'emissions' THEN 'emissions' " +
        "WHEN 'game' THEN 'games' " +
        "WHEN 'games' THEN 'games' " +
        "WHEN 'book' THEN 'books' " +
        "WHEN 'books' THEN 'books' " +
        "WHEN 'comic' THEN 'comics' " +
        "WHEN 'comics' THEN 'comics' " +
        "WHEN 'animation' THEN 'animation' " +
        "WHEN 'anime' THEN 'anime' " +
        "WHEN 'audio' THEN 'audio' " +
        "WHEN 'spectacle' THEN 'spectacle' " +
        "ELSE lower(trim(scm.group_key)) END";
    private const string LegacySourceCategoryKeyToCanonicalSql =
        "CASE lower(trim(COALESCE(sc.unified_key, ''))) " +
        "WHEN '' THEN NULL " +
        "WHEN 'movie' THEN 'films' " +
        "WHEN 'movies' THEN 'films' " +
        "WHEN 'film' THEN 'films' " +
        "WHEN 'films' THEN 'films' " +
        "WHEN 'tv' THEN 'series' " +
        "WHEN 'serie' THEN 'series' " +
        "WHEN 'series' THEN 'series' " +
        "WHEN 'show' THEN 'emissions' " +
        "WHEN 'shows' THEN 'emissions' " +
        "WHEN 'emission' THEN 'emissions' " +
        "WHEN 'emissions' THEN 'emissions' " +
        "WHEN 'game' THEN 'games' " +
        "WHEN 'games' THEN 'games' " +
        "WHEN 'book' THEN 'books' " +
        "WHEN 'books' THEN 'books' " +
        "WHEN 'comic' THEN 'comics' " +
        "WHEN 'comics' THEN 'comics' " +
        "WHEN 'animation' THEN 'animation' " +
        "WHEN 'anime' THEN 'anime' " +
        "WHEN 'audio' THEN 'audio' " +
        "WHEN 'spectacle' THEN 'spectacle' " +
        "ELSE lower(trim(sc.unified_key)) END";
    private const string NormalizedTopTitleSql =
        "COALESCE(releases.title_normalized, lower(trim(COALESCE(releases.title_clean, releases.title, ''))))";
    private const string TitleHeuristicTopCategoryKeySql =
        "CASE " +
        "WHEN instr(" + NormalizedTopTitleSql + ", 'spectacle') > 0 OR instr(" + NormalizedTopTitleSql + ", 'concert') > 0 OR instr(" + NormalizedTopTitleSql + ", 'opera') > 0 OR instr(" + NormalizedTopTitleSql + ", 'theatre') > 0 OR instr(" + NormalizedTopTitleSql + ", 'ballet') > 0 THEN 'spectacle' " +
        "WHEN instr(" + NormalizedTopTitleSql + ", 'emission') > 0 OR instr(" + NormalizedTopTitleSql + ", 'enquete') > 0 OR instr(" + NormalizedTopTitleSql + ", 'magazine') > 0 OR instr(" + NormalizedTopTitleSql + ", 'talk') > 0 OR instr(" + NormalizedTopTitleSql + ", 'show') > 0 OR instr(" + NormalizedTopTitleSql + ", 'reportage') > 0 OR instr(" + NormalizedTopTitleSql + ", 'documentaire') > 0 OR instr(" + NormalizedTopTitleSql + ", 'docu') > 0 OR instr(" + NormalizedTopTitleSql + ", 'quotidien') > 0 THEN 'emissions' " +
        "ELSE NULL END";
    private const string EffectiveTopCategoryKeySql =
        "COALESCE(NULLIF(releases.top_category_key, ''), " + UnifiedCategoryToKeySql + ", " + MappingKeyToCanonicalSql + ", " + LegacySourceCategoryKeyToCanonicalSql + ", " + TitleHeuristicTopCategoryKeySql + ")";
    private const string ResolvedTopCategoryKeySql = EffectiveTopCategoryKeySql;
    private const string ResolvedTopCategoryLabelSql =
        "CASE " + ResolvedTopCategoryKeySql + " " +
        "WHEN 'films' THEN 'Films' " +
        "WHEN 'series' THEN 'Série TV' " +
        "WHEN 'emissions' THEN 'Emissions' " +
        "WHEN 'spectacle' THEN 'Spectacle' " +
        "WHEN 'games' THEN 'Jeux PC' " +
        "WHEN 'animation' THEN 'Animation' " +
        "WHEN 'anime' THEN 'Anime' " +
        "WHEN 'audio' THEN 'Audio' " +
        "WHEN 'books' THEN 'Livres' " +
        "WHEN 'comics' THEN 'Comics' " +
        "ELSE COALESCE(scm.group_label, sc.unified_label, " + ResolvedTopCategoryKeySql + ") END";

    public FeedController(Db db, UnifiedCategoryService unified, IMemoryCache cache,
        IDataProtectionProvider dataProtection, Action? onTopCacheMissCompute = null)
    {
        _db = db;
        _unified = unified;
        _cache = cache;
        _onTopCacheMissCompute = onTopCacheMissCompute;
        _topVariantProtector = dataProtection
            .CreateProtector("Feedarr.Feed.TopVariants.v1").ToTimeLimitedDataProtector();
    }

    private class FeedRow
    {
        [JsonIgnore]
        public string? PageSortValue { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public long? ReleaseCount { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? VariantsRef { get; set; }
        [JsonIgnore]
        public string? TopGroupKey { get; set; }
        public long Id { get; set; }
        public long SourceId { get; set; }
        public string? Title { get; set; }
        public string? TitleClean { get; set; }
        public int? Year { get; set; }
        public int? Season { get; set; }
        public int? Episode { get; set; }
        public string? Resolution { get; set; }
        public string? Source { get; set; }
        public string? Codec { get; set; }
        public string? ReleaseGroup { get; set; }
        public string? MediaType { get; set; }
        public int? Seeders { get; set; }
        public int? Leechers { get; set; }
        public int? Grabs { get; set; }
        public long? SizeBytes { get; set; }
        public long? PublishedAt { get; set; }
        public int? CategoryId { get; set; }
        public string? CategoryName { get; set; }
        public int? Seen { get; set; }
        public string? DownloadPath { get; set; }
        public string? TrackerPageUrl { get; set; }
        public string? PosterUrl { get; set; }
        public long? PosterUpdatedAtTs { get; set; }
        public long? EntityId { get; set; }
        public string? PosterProvider { get; set; }
        public string? PosterLang { get; set; }
        public string? PosterSize { get; set; }
        public string? PosterLastError { get; set; }
        public long? PosterLastAttemptTs { get; set; }
        public string? Overview { get; set; }
        public string? Tagline { get; set; }
        public string? Genres { get; set; }
        public string? ReleaseDate { get; set; }
        public long? RuntimeMinutes { get; set; }
        public double? Rating { get; set; }
        public long? RatingVotes { get; set; }
        public string? DetailsProvider { get; set; }
        public string? DetailsProviderId { get; set; }
        public long? DetailsUpdatedAtTs { get; set; }
        public string? Directors { get; set; }
        public string? Writers { get; set; }
        public string? Cast { get; set; }
        public int? StdCategoryId { get; set; }
        public int? SpecCategoryId { get; set; }
        public string? CategoryIds { get; set; }
        public string? UnifiedCategory { get; set; }
        public string? UnifiedCategoryKey { get; set; }
        public string? UnifiedCategoryLabel { get; set; }
        // IDs for Sonarr/Radarr integration
        public long? TmdbId { get; set; }
        public long? TvdbId { get; set; }
        public bool? IsInSonarr { get; set; }
        public bool? IsInRadarr { get; set; }
        public string? SonarrUrl { get; set; }
        public string? RadarrUrl { get; set; }
        public string? OpenUrl { get; set; }
        public long? ArrCheckedAtTs { get; set; }
    }

    private sealed class TopCategoryRow : FeedRow
    {
        public int CatCount { get; set; }
    }

    private sealed class PagedFeedCursor
    {
        public int Version { get; set; }
        public string? Sort { get; set; }
        public long LastPublishedAt { get; set; }
        public long LastId { get; set; }
        public long SnapshotMaxId { get; set; }
        public string? QueryFingerprint { get; set; }
        public long? LastSecondaryValue { get; set; }
        public string? LastSortValue { get; set; }
    }

    private static string? CanonicalizeUnifiedCategoryKey(string? key)
    {
        return CategoryGroupCatalog.TryNormalizeKey(key, out var canonicalKey)
            ? canonicalKey
            : null;
    }

    private void PopulateUnifiedCategoryMetadata(FeedRow row)
    {
        var hasMappedKey = !string.IsNullOrWhiteSpace(row.UnifiedCategoryKey);
        if (hasMappedKey &&
            UnifiedCategoryMappings.TryParseKey(row.UnifiedCategoryKey, out var mappedFromKey))
        {
            row.UnifiedCategoryKey = UnifiedCategoryMappings.ToKey(mappedFromKey);
            row.UnifiedCategoryLabel = UnifiedCategoryMappings.ToLabel(mappedFromKey);
        }
        else if (!hasMappedKey &&
                 UnifiedCategoryMappings.TryParse(row.UnifiedCategory, out var unifiedCategory) &&
                 unifiedCategory != UnifiedCategory.Autre)
        {
            row.UnifiedCategoryKey = UnifiedCategoryMappings.ToKey(unifiedCategory);
            row.UnifiedCategoryLabel = UnifiedCategoryMappings.ToLabel(unifiedCategory);
        }
        else
        {
            var unified = _unified.Get(row.CategoryName, row.TitleClean ?? row.Title);
            var overrideKey = unified?.Key is "shows" or "spectacle" or "audio" or "books" or "comics";

            if (!hasMappedKey && (overrideKey || string.IsNullOrWhiteSpace(row.UnifiedCategoryKey)))
            {
                row.UnifiedCategoryKey = unified?.Key;
                row.UnifiedCategoryLabel = unified?.Label;
            }
        }

        var canonicalKey = CanonicalizeUnifiedCategoryKey(row.UnifiedCategoryKey);
        if (!string.IsNullOrWhiteSpace(canonicalKey))
        {
            row.UnifiedCategoryKey = canonicalKey;
            row.UnifiedCategoryLabel = CategoryGroupCatalog.LabelForKey(canonicalKey);
        }
        else if (!string.IsNullOrWhiteSpace(row.UnifiedCategoryKey))
        {
            row.UnifiedCategoryKey = null;
        }
    }

    private static bool SchemaProbe(Microsoft.Data.Sqlite.SqliteConnection conn, ref int flag, string tableName)
    {
        var cached = Interlocked.CompareExchange(ref flag, 0, 0);
        if (cached != 0) return cached == 1;

        var exists = conn.ExecuteScalar<long>(
            "SELECT COUNT(1) FROM sqlite_master WHERE type='table' AND name=@n;",
            new { n = tableName }
        ) > 0;
        Interlocked.Exchange(ref flag, exists ? 1 : -1);
        return exists;
    }

    private static string? BuildFtsQuery(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;

        var tokens = SearchTokenRegex
            .Matches(input.Normalize(NormalizationForm.FormC).ToLowerInvariant())
            .Select(m => m.Value.Trim())
            .Where(t => t.Length >= 2 && t.Length <= MaxFtsTokenLength)
            .Distinct()
            .Take(8)
            .ToList();

        if (tokens.Count == 0)
            return null;

        return string.Join(" AND ", tokens.Select(t => $"\"{EscapeFtsToken(t)}\"*"));
    }

    private static string EscapeFtsToken(string token)
        => token.Replace("\"", "\"\"", StringComparison.Ordinal);

    private static string NormalizeTopSort(string? sort)
    {
        return (sort ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "grabs" => "grabs",
            "seeders" => "seeders",
            "score" => "score",
            _ => "recent"
        };
    }

    private static string NormalizeTopDedupe(string? dedupe, bool supportsEntityDedupe)
    {
        if (string.IsNullOrWhiteSpace(dedupe))
            return "none";

        return dedupe.Trim().ToLowerInvariant() switch
        {
            "none" => "none",
            "entity" => supportsEntityDedupe ? "entity" : "title_year",
            "title" => "title",
            "title_year" => "title_year",
            _ => supportsEntityDedupe ? "entity" : "title_year"
        };
    }

    private static string BuildTopSortOrderSql(string alias, string sort)
    {
        return sort switch
        {
            "grabs" => $"COALESCE({alias}.grabs, 0) DESC, COALESCE({alias}.seeders, 0) DESC, COALESCE({alias}.publishedAt, 0) DESC, {alias}.id DESC",
            "seeders" => $"COALESCE({alias}.seeders, 0) DESC, COALESCE({alias}.grabs, 0) DESC, COALESCE({alias}.publishedAt, 0) DESC, {alias}.id DESC",
            "score" => $"COALESCE({alias}.topScore, 0) DESC, COALESCE({alias}.publishedAt, 0) DESC, {alias}.id DESC",
            _ => $"COALESCE({alias}.publishedAt, 0) DESC, {alias}.id DESC"
        };
    }

    private static string BuildTopDedupeKeySql(string alias, string dedupe)
    {
        return dedupe switch
        {
            "entity" =>
                $"CASE WHEN {alias}.entityId IS NOT NULL AND {alias}.entityId > 0 THEN ('entity:' || CAST({alias}.entityId AS TEXT)) ELSE ('release:' || CAST({alias}.id AS TEXT)) END",
            "title_year" =>
                $"CASE WHEN COALESCE({alias}.dedupeKey, '') <> '' THEN {alias}.dedupeKey ELSE ('release:' || CAST({alias}.id AS TEXT)) END",
            "title" =>
                $"CASE WHEN COALESCE({alias}.titleNormalized, '') <> '' THEN ('title:' || {alias}.titleNormalized) ELSE ('release:' || CAST({alias}.id AS TEXT)) END",
            _ => $"'release:' || CAST({alias}.id AS TEXT)"
        };
    }

    // GET /api/feed/{sourceId}?limit=50&q=foo&categoryId=102154&minSeeders=5&seen=0
    [HttpGet("{sourceId:long}")]
    public IActionResult Latest(
        [FromRoute] long sourceId,
        [FromQuery] int? limit,
        [FromQuery] string? q,
        [FromQuery] int? categoryId,
        [FromQuery] int? minSeeders,
        [FromQuery] int? seen,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var lim = Math.Clamp(limit ?? 100, 1, 500);

        using var conn = _db.Open();
        var hasCategories = SchemaProbe(conn, ref _schemaHasCategories, "source_categories");
        var hasFts = SchemaProbe(conn, ref _schemaHasFts, "releases_fts");

        var where = new List<string> { "releases.source_id = @sid" };
        var args = new DynamicParameters();
        args.Add("sid", sourceId);
        args.Add("lim", lim);

        if (!string.IsNullOrWhiteSpace(q))
        {
            var trimmedQuery = q.Trim();
            if (hasFts)
            {
                var ftsQuery = BuildFtsQuery(trimmedQuery);
                if (!string.IsNullOrWhiteSpace(ftsQuery))
                {
                    where.Add("releases.id IN (SELECT rowid FROM releases_fts WHERE releases_fts MATCH @qfts)");
                    args.Add("qfts", ftsQuery);
                }
                else
                {
                    where.Add("(title LIKE @q OR releases.title_clean LIKE @q)");
                    args.Add("q", $"%{trimmedQuery}%");
                }
            }
            else
            {
                where.Add("(title LIKE @q OR releases.title_clean LIKE @q)");
                args.Add("q", $"%{trimmedQuery}%");
            }
        }

        if (categoryId is not null)
        {
            where.Add("category_id = @cat");
            args.Add("cat", categoryId.Value);
        }

        if (minSeeders is not null)
        {
            where.Add("(seeders IS NOT NULL AND seeders >= @ms)");
            args.Add("ms", minSeeders.Value);
        }

        if (seen is not null)
        {
            where.Add("seen = @seen");
            args.Add("seen", seen.Value == 1 ? 1 : 0);
        }

        var sql = hasCategories ? $"""
        SELECT
          releases.id as id,
          releases.source_id as sourceId,
          title,
          releases.title_clean as titleClean,
          releases.year,
          season,
          episode,
          resolution,
          source,
          codec,
          release_group as releaseGroup,
          media_type as mediaType,

          seeders,
          leechers,
          grabs,
          size_bytes as sizeBytes,
          published_at_ts as publishedAt,
          releases.category_id as categoryId,
          sc.name as categoryName,
          std_category_id as stdCategoryId,
          spec_category_id as specCategoryId,
          category_ids as categoryIds,
          releases.unified_category as unifiedCategory,
          sc.unified_key as unifiedCategoryKey,
          sc.unified_label as unifiedCategoryLabel,
          seen,
          releases.tracker_page_url as trackerPageUrl,

          ('/api/releases/' || releases.id || '/download') as downloadPath,
          releases.entity_id as entityId,
          CASE
              WHEN COALESCE(releases.poster_file, me.poster_file) IS NOT NULL
                   AND COALESCE(releases.poster_file, me.poster_file) <> ''
              THEN ('/api/posters/release/' || releases.id || '?v=' || COALESCE(releases.poster_updated_at_ts, me.poster_updated_at_ts, 0))
                        ELSE NULL
          END as posterUrl
          ,COALESCE(releases.poster_updated_at_ts, me.poster_updated_at_ts, 0) as posterUpdatedAtTs
          ,poster_provider as posterProvider
          ,poster_lang as posterLang
          ,poster_size as posterSize
          ,poster_last_error as posterLastError
          ,poster_last_attempt_ts as posterLastAttemptTs
          ,COALESCE(me.ext_overview, releases.ext_overview) as overview
          ,COALESCE(me.ext_tagline, releases.ext_tagline) as tagline
          ,COALESCE(me.ext_genres, releases.ext_genres) as genres
          ,COALESCE(me.ext_release_date, releases.ext_release_date) as releaseDate
          ,CAST(COALESCE(me.ext_runtime_minutes, releases.ext_runtime_minutes) AS INTEGER) as runtimeMinutes
          ,COALESCE(me.ext_rating, releases.ext_rating) as rating
          ,CAST(COALESCE(me.ext_votes, releases.ext_votes) AS INTEGER) as ratingVotes
          ,COALESCE(me.ext_provider, releases.ext_provider) as detailsProvider
          ,COALESCE(me.ext_provider_id, releases.ext_provider_id) as detailsProviderId
          ,COALESCE(me.ext_updated_at_ts, releases.ext_updated_at_ts) as detailsUpdatedAtTs
          ,COALESCE(me.ext_directors, releases.ext_directors) as directors
          ,COALESCE(me.ext_writers, releases.ext_writers) as writers
          ,COALESCE(me.ext_cast, releases.ext_cast) as cast
          ,CAST(COALESCE(me.tmdb_id, releases.tmdb_id) AS INTEGER) as tmdbId
          ,CAST(COALESCE(me.tvdb_id, releases.tvdb_id) AS INTEGER) as tvdbId
          ,ras.in_sonarr as isInSonarr
          ,ras.in_radarr as isInRadarr
          ,ras.sonarr_url as sonarrUrl
          ,ras.radarr_url as radarrUrl
          ,COALESCE(ras.sonarr_url, ras.radarr_url) as openUrl
          ,ras.checked_at_ts as arrCheckedAtTs
        FROM releases
        LEFT JOIN media_entities me
          ON me.id = releases.entity_id
        LEFT JOIN source_categories sc
          ON sc.source_id = releases.source_id AND sc.cat_id = releases.category_id
        LEFT JOIN release_arr_status ras
          ON ras.release_id = releases.id
        WHERE {string.Join(" AND ", where)}
        ORDER BY published_at_ts DESC
        LIMIT @lim;
        """
        : $"""
        SELECT
          releases.id as id,
          releases.source_id as sourceId,
          title,
          releases.title_clean as titleClean,
          releases.year,
          season,
          episode,
          resolution,
          source,
          codec,
          release_group as releaseGroup,
          media_type as mediaType,

          seeders,
          leechers,
          grabs,
          size_bytes as sizeBytes,
          published_at_ts as publishedAt,
          releases.category_id as categoryId,
          std_category_id as stdCategoryId,
          spec_category_id as specCategoryId,
          category_ids as categoryIds,
          releases.unified_category as unifiedCategory,
          NULL as categoryName,
          seen,
          releases.tracker_page_url as trackerPageUrl,

          ('/api/releases/' || releases.id || '/download') as downloadPath,
          releases.entity_id as entityId,
          CASE
              WHEN COALESCE(releases.poster_file, me.poster_file) IS NOT NULL
                   AND COALESCE(releases.poster_file, me.poster_file) <> ''
              THEN ('/api/posters/release/' || releases.id || '?v=' || COALESCE(releases.poster_updated_at_ts, me.poster_updated_at_ts, 0))
                        ELSE NULL
          END as posterUrl
          ,COALESCE(releases.poster_updated_at_ts, me.poster_updated_at_ts, 0) as posterUpdatedAtTs
          ,poster_provider as posterProvider
          ,poster_lang as posterLang
          ,poster_size as posterSize
          ,poster_last_error as posterLastError
          ,poster_last_attempt_ts as posterLastAttemptTs
          ,COALESCE(me.ext_overview, releases.ext_overview) as overview
          ,COALESCE(me.ext_tagline, releases.ext_tagline) as tagline
          ,COALESCE(me.ext_genres, releases.ext_genres) as genres
          ,COALESCE(me.ext_release_date, releases.ext_release_date) as releaseDate
          ,CAST(COALESCE(me.ext_runtime_minutes, releases.ext_runtime_minutes) AS INTEGER) as runtimeMinutes
          ,COALESCE(me.ext_rating, releases.ext_rating) as rating
          ,CAST(COALESCE(me.ext_votes, releases.ext_votes) AS INTEGER) as ratingVotes
          ,COALESCE(me.ext_provider, releases.ext_provider) as detailsProvider
          ,COALESCE(me.ext_provider_id, releases.ext_provider_id) as detailsProviderId
          ,COALESCE(me.ext_updated_at_ts, releases.ext_updated_at_ts) as detailsUpdatedAtTs
          ,COALESCE(me.ext_directors, releases.ext_directors) as directors
          ,COALESCE(me.ext_writers, releases.ext_writers) as writers
          ,COALESCE(me.ext_cast, releases.ext_cast) as cast
          ,CAST(COALESCE(me.tmdb_id, releases.tmdb_id) AS INTEGER) as tmdbId
          ,CAST(COALESCE(me.tvdb_id, releases.tvdb_id) AS INTEGER) as tvdbId
          ,ras.in_sonarr as isInSonarr
          ,ras.in_radarr as isInRadarr
          ,ras.sonarr_url as sonarrUrl
          ,ras.radarr_url as radarrUrl
          ,COALESCE(ras.sonarr_url, ras.radarr_url) as openUrl
          ,ras.checked_at_ts as arrCheckedAtTs
        FROM releases
        LEFT JOIN media_entities me
          ON me.id = releases.entity_id
        LEFT JOIN release_arr_status ras
          ON ras.release_id = releases.id
        WHERE {string.Join(" AND ", where)}
        ORDER BY published_at_ts DESC
        LIMIT @lim;
        """;

        var rows = conn.Query<FeedRow>(sql, args).ToList();
        foreach (var row in rows)
        {
            PopulateUnifiedCategoryMetadata(row);
        }

        return Ok(rows);
    }

    // GET /api/feed/releases?limit=50&sort=date&sourceId=1&sourceId=2
    [HttpGet("releases")]
    public IActionResult Releases(
        [FromQuery] int? limit,
        [FromQuery] string? cursor,
        [FromQuery] string? sort,
        [FromQuery] string? q,
        [FromQuery] string? unifiedCategory,
        [FromQuery] int? seen,
        [FromQuery] int? minSeeders,
        [FromQuery(Name = "sourceId")] long[]? sourceIds,
        CancellationToken ct = default,
        [FromQuery] string direction = "desc",
        [FromQuery] string? quality = null,
        [FromQuery] long? publishedAfter = null,
        [FromQuery] bool missingPoster = false,
        [FromQuery] bool categorized = false)
    {
        ct.ThrowIfCancellationRequested();

        var effectiveLimit = limit ?? PagedFeedDefaultLimit;
        if (effectiveLimit is < 1 or > PagedFeedMaxLimit)
            return BadRequest(new { error = "invalid_limit", message = $"limit must be between 1 and {PagedFeedMaxLimit}" });

        var effectiveSort = string.IsNullOrWhiteSpace(sort) ? "date" : sort.Trim().ToLowerInvariant();
        if (effectiveSort is not ("date" or "seeders" or "grabs" or "score" or "title" or "source" or "category" or "episode" or "quality" or "codec" or "size"))
            return BadRequest(new { error = "invalid_sort", message = "unsupported sort" });

        if (direction is not ("asc" or "desc") || publishedAfter is < 0)
            return BadRequest(new { error = "invalid_filters" });
        quality = string.IsNullOrWhiteSpace(quality) ? null : quality.Trim().ToLowerInvariant();

        if (seen is not null && seen is not 0 and not 1)
            return BadRequest(new { error = "invalid_seen", message = "seen must be 0 or 1" });

        if (minSeeders is < 0)
            return BadRequest(new { error = "invalid_min_seeders", message = "minSeeders must be greater than or equal to 0" });

        var normalizedSourceIds = (sourceIds ?? [])
            .Distinct()
            .OrderBy(id => id)
            .ToArray();
        if (normalizedSourceIds.Any(id => id <= 0))
            return BadRequest(new { error = "invalid_source_id", message = "sourceId values must be positive" });

        var normalizedQuery = string.IsNullOrWhiteSpace(q) ? null : q.Trim();
        string? normalizedCategory = null;
        if (!string.IsNullOrWhiteSpace(unifiedCategory))
        {
            if (!CategoryGroupCatalog.TryNormalizeKey(unifiedCategory, out var canonicalCategory))
                return BadRequest(new { error = "invalid_unified_category", message = "unifiedCategory is not supported" });
            normalizedCategory = canonicalCategory;
        }

        var fingerprint = BuildPagedFeedFingerprint(
            effectiveSort,
            normalizedQuery,
            normalizedCategory,
            seen,
            minSeeders,
            normalizedSourceIds, direction, quality, publishedAfter, missingPoster, categorized);

        var textSort = effectiveSort is "title" or "source" or "category" or "codec";
        PagedFeedCursor? decodedCursor = null;
        if (!string.IsNullOrWhiteSpace(cursor))
        {
            if (cursor.Length > PagedFeedMaxCursorLength ||
                !CursorHelper.TryDecode(cursor, out decodedCursor) ||
                decodedCursor is null ||
                decodedCursor.Version != PagedFeedCursorVersion ||
                !string.Equals(decodedCursor.Sort, effectiveSort, StringComparison.Ordinal) ||
                decodedCursor.LastId <= 0 ||
                decodedCursor.LastPublishedAt < 0 ||
                decodedCursor.SnapshotMaxId <= 0 ||
                decodedCursor.LastId > decodedCursor.SnapshotMaxId ||
                decodedCursor.QueryFingerprint?.Length != 64 ||
                (!textSort && decodedCursor.LastSortValue is null) ||
                (effectiveSort == "grabs" && decodedCursor.LastSecondaryValue is null))
            {
                return BadRequest(new { error = "invalid_cursor", message = "cursor is invalid or unsupported" });
            }

            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(decodedCursor.QueryFingerprint ?? string.Empty),
                    Encoding.UTF8.GetBytes(fingerprint)))
            {
                return BadRequest(new { error = "cursor_query_mismatch", message = "cursor does not match the current filters" });
            }
        }

        using var conn = _db.Open();
        var hasCategories = SchemaProbe(conn, ref _schemaHasCategories, "source_categories");
        var hasFts = SchemaProbe(conn, ref _schemaHasFts, "releases_fts");
        using var readTransaction = conn.BeginTransaction(deferred: true);
        // Use the same effective category for filtering and projection. The persisted
        // top key remains authoritative, with the established Top-feed fallbacks for
        // older or incomplete rows.
        var resolvedCategoryKeySql = hasCategories
            ? ResolvedTopCategoryKeySql
            : $"COALESCE(NULLIF(releases.top_category_key, ''), {UnifiedCategoryToKeySql}, {TitleHeuristicTopCategoryKeySql})";

        var sortExpression = PagedSortExpression(effectiveSort, resolvedCategoryKeySql);
        if (textSort) conn.CreateFunction<string?, string>("feed_lower", value => (value ?? string.Empty).ToLowerInvariant(), isDeterministic: true);
        var comparison = direction == "asc" ? ">" : "<";
        var sqlDirection = direction == "asc" ? "ASC" : "DESC";
        var sortParameter = textSort ? "@lastSortValue" : "CAST(@lastSortValue AS INTEGER)";

        var sourceWhere = new List<string> { "sources.enabled = 1" };
        var args = new DynamicParameters();
        if (normalizedSourceIds.Length > 0)
        {
            sourceWhere.Add("releases.source_id IN @sourceIds");
            args.Add("sourceIds", normalizedSourceIds);
        }

        var snapshotMaxId = decodedCursor?.SnapshotMaxId ?? conn.ExecuteScalar<long?>($"""
            SELECT MAX(releases.id)
            FROM releases
            INNER JOIN sources ON sources.id = releases.source_id
            WHERE {string.Join(" AND ", sourceWhere)};
            """, args, readTransaction) ?? 0;

        var where = new List<string>(sourceWhere) { "releases.id <= @snapshotMaxId" };
        args.Add("snapshotMaxId", snapshotMaxId);
        args.Add("lim", effectiveLimit + 1);

        if (normalizedQuery is not null)
        {
            if (hasFts)
            {
                var ftsQuery = BuildFtsQuery(normalizedQuery);
                if (!string.IsNullOrWhiteSpace(ftsQuery))
                {
                    where.Add("releases.id IN (SELECT rowid FROM releases_fts WHERE releases_fts MATCH @qfts)");
                    args.Add("qfts", ftsQuery);
                }
                else
                {
                    where.Add("(releases.title LIKE @q OR releases.title_clean LIKE @q)");
                    args.Add("q", $"%{normalizedQuery}%");
                }
            }
            else
            {
                where.Add("(releases.title LIKE @q OR releases.title_clean LIKE @q)");
                args.Add("q", $"%{normalizedQuery}%");
            }
        }

        if (normalizedCategory is not null)
        {
            where.Add($"({resolvedCategoryKeySql}) = @unifiedCategory");
            args.Add("unifiedCategory", normalizedCategory);
        }

        if (seen is not null)
        {
            where.Add("releases.seen = @seen");
            args.Add("seen", seen.Value);
        }

        if (minSeeders is not null)
        {
            where.Add("(releases.seeders IS NOT NULL AND releases.seeders >= @minSeeders)");
            args.Add("minSeeders", minSeeders.Value);
        }

        if (categorized) where.Add($"({resolvedCategoryKeySql}) IS NOT NULL");
        if (publishedAfter is not null)
        {
            where.Add("releases.published_at_ts >= @publishedAfter");
            args.Add("publishedAfter", publishedAfter);
        }
        if (missingPoster) where.Add(ReleaseRepository.LibraryMissingPosterSql);
        // Facets cover the matching catalog, not just the current page. Do not narrow
        // them by the selected quality/category, so the user can change either filter.
        var facetWhere = where.Where(w => !w.Contains("= @unifiedCategory")).ToList();
        if (quality is not null)
        {
            where.Add("lower(trim(COALESCE(releases.resolution, ''))) = @quality");
            args.Add("quality", quality);
        }
        var categoryColumns = hasCategories
            ? $"sc.name as categoryName, ({resolvedCategoryKeySql}) as unifiedCategoryKey, ({ResolvedTopCategoryLabelSql}) as unifiedCategoryLabel,"
            : $"NULL as categoryName, ({resolvedCategoryKeySql}) as unifiedCategoryKey, NULL as unifiedCategoryLabel,";
        var categoryJoin = hasCategories
            ? """
              LEFT JOIN source_categories sc ON sc.source_id = releases.source_id AND sc.cat_id = releases.category_id
              LEFT JOIN source_category_mappings scm ON scm.source_id = releases.source_id AND scm.cat_id = releases.category_id
              """
            : string.Empty;

        // Count the exact filtered snapshot before adding the keyset tail. First pages
        // refresh the count; later pages reuse it without trusting client-supplied totals.
        var countKey = $"feed-count:{fingerprint}:{snapshotMaxId}";
        long totalCount;
        if (decodedCursor is null || !_cache.TryGetValue(countKey, out totalCount))
        {
            totalCount = conn.ExecuteScalar<long>($"""
                SELECT COUNT(*) FROM releases
                INNER JOIN sources ON sources.id = releases.source_id
                LEFT JOIN media_entities me ON me.id = releases.entity_id
                {categoryJoin}
                WHERE {string.Join(" AND ", where)}
                """, args, readTransaction);
            _cache.Set(countKey, totalCount, TimeSpan.FromMinutes(10));
        }

        if (decodedCursor is not null)
        {
            var tail = $"({PagedPublishedAtSql}, releases.id) {comparison} (@lastPublishedAt, @lastId)";
            if (effectiveSort == "grabs")
                tail = $"({PagedSeedersSql} {comparison} @lastSecondaryValue OR ({PagedSeedersSql} = @lastSecondaryValue AND {tail}))";
            where.Add($"({sortExpression} {comparison} {sortParameter} OR ({sortExpression} = {sortParameter} AND {tail}))");
            // Text anchors are looked up by primary key: never put a potentially
            // long title/source name into the bounded opaque cursor.
            var lastSortValue = textSort
                ? conn.ExecuteScalar<string>($"SELECT {sortExpression} FROM releases INNER JOIN sources ON sources.id = releases.source_id {categoryJoin} WHERE releases.id = @id", new { id = decodedCursor.LastId }, readTransaction)
                : decodedCursor.LastSortValue;
            if (lastSortValue is null) return BadRequest(new { error = "invalid_cursor", message = "cursor anchor is unavailable; refresh the results" });
            args.Add("lastSortValue", lastSortValue);
            args.Add("lastPublishedAt", decodedCursor.LastPublishedAt);
            args.Add("lastId", decodedCursor.LastId);
            args.Add("lastSecondaryValue", decodedCursor.LastSecondaryValue);
        }

        var sql = $"""
        SELECT
          {(textSort ? "NULL" : $"CAST({sortExpression} AS TEXT)")} as pageSortValue,
          releases.id as id,
          releases.source_id as sourceId,
          releases.title,
          releases.title_clean as titleClean,
          releases.year,
          releases.season,
          releases.episode,
          releases.resolution,
          releases.source,
          releases.codec,
          releases.release_group as releaseGroup,
          releases.media_type as mediaType,
          releases.seeders,
          releases.leechers,
          releases.grabs,
          releases.size_bytes as sizeBytes,
          releases.published_at_ts as publishedAt,
          releases.category_id as categoryId,
          {categoryColumns}
          releases.std_category_id as stdCategoryId,
          releases.spec_category_id as specCategoryId,
          releases.category_ids as categoryIds,
          releases.unified_category as unifiedCategory,
          releases.seen,
          releases.tracker_page_url as trackerPageUrl,
          ('/api/releases/' || releases.id || '/download') as downloadPath,
          releases.entity_id as entityId,
          CASE
            WHEN COALESCE(releases.poster_file, me.poster_file) IS NOT NULL
             AND COALESCE(releases.poster_file, me.poster_file) <> ''
            THEN ('/api/posters/release/' || releases.id || '?v=' || COALESCE(releases.poster_updated_at_ts, me.poster_updated_at_ts, 0))
            ELSE NULL
          END as posterUrl,
          COALESCE(releases.poster_updated_at_ts, me.poster_updated_at_ts, 0) as posterUpdatedAtTs,
          releases.poster_provider as posterProvider,
          releases.poster_lang as posterLang,
          releases.poster_size as posterSize,
          releases.poster_last_error as posterLastError,
          releases.poster_last_attempt_ts as posterLastAttemptTs,
          COALESCE(me.ext_overview, releases.ext_overview) as overview,
          COALESCE(me.ext_tagline, releases.ext_tagline) as tagline,
          COALESCE(me.ext_genres, releases.ext_genres) as genres,
          COALESCE(me.ext_release_date, releases.ext_release_date) as releaseDate,
          CAST(COALESCE(me.ext_runtime_minutes, releases.ext_runtime_minutes) AS INTEGER) as runtimeMinutes,
          COALESCE(me.ext_rating, releases.ext_rating) as rating,
          CAST(COALESCE(me.ext_votes, releases.ext_votes) AS INTEGER) as ratingVotes,
          COALESCE(me.ext_provider, releases.ext_provider) as detailsProvider,
          COALESCE(me.ext_provider_id, releases.ext_provider_id) as detailsProviderId,
          COALESCE(me.ext_updated_at_ts, releases.ext_updated_at_ts) as detailsUpdatedAtTs,
          COALESCE(me.ext_directors, releases.ext_directors) as directors,
          COALESCE(me.ext_writers, releases.ext_writers) as writers,
          COALESCE(me.ext_cast, releases.ext_cast) as cast,
          CAST(COALESCE(me.tmdb_id, releases.tmdb_id) AS INTEGER) as tmdbId,
          CAST(COALESCE(me.tvdb_id, releases.tvdb_id) AS INTEGER) as tvdbId,
          ras.in_sonarr as isInSonarr,
          ras.in_radarr as isInRadarr,
          ras.sonarr_url as sonarrUrl,
          ras.radarr_url as radarrUrl,
          COALESCE(ras.sonarr_url, ras.radarr_url) as openUrl,
          ras.checked_at_ts as arrCheckedAtTs
        FROM releases
        INNER JOIN sources ON sources.id = releases.source_id
        LEFT JOIN media_entities me ON me.id = releases.entity_id
        {categoryJoin}
        LEFT JOIN release_arr_status ras ON ras.release_id = releases.id
        WHERE {string.Join(" AND ", where)}
        ORDER BY {sortExpression} {sqlDirection}, {(effectiveSort == "grabs" ? PagedSeedersSql + " " + sqlDirection + "," : "")} {PagedPublishedAtSql} {sqlDirection}, releases.id {sqlDirection}
        LIMIT @lim;
        """;

        var rows = conn.Query<FeedRow>(sql, args, readTransaction).ToList();
        var hasMore = rows.Count > effectiveLimit;
        if (hasMore)
            rows.RemoveAt(rows.Count - 1);

        foreach (var row in rows)
            PopulateUnifiedCategoryMetadata(row);

        string? nextCursor = null;
        if (hasMore && rows.Count > 0)
        {
            var last = rows[^1];
            nextCursor = CursorHelper.Encode(new PagedFeedCursor
            {
                Version = PagedFeedCursorVersion,
                Sort = effectiveSort,
                LastPublishedAt = Math.Max(last.PublishedAt ?? 0, 0),
                LastId = last.Id,
                SnapshotMaxId = snapshotMaxId,
                QueryFingerprint = fingerprint,
                LastSortValue = last.PageSortValue,
                LastSecondaryValue = effectiveSort == "grabs" ? last.Seeders ?? 0 : null
            });
        }

        object? facets = null;
        if (decodedCursor is null)
        {
            var facetFrom = $"FROM releases INNER JOIN sources ON sources.id = releases.source_id LEFT JOIN media_entities me ON me.id = releases.entity_id {categoryJoin} WHERE {string.Join(" AND ", facetWhere)}";
            facets = new
            {
                categories = conn.Query<string>($"SELECT DISTINCT ({resolvedCategoryKeySql}) {facetFrom} AND ({resolvedCategoryKeySql}) IS NOT NULL ORDER BY 1", args, readTransaction).ToArray(),
                qualities = conn.Query<string>($"SELECT DISTINCT trim(releases.resolution) {facetFrom} AND COALESCE(trim(releases.resolution), '') <> '' ORDER BY 1", args, readTransaction).ToArray()
            };
        }

        readTransaction.Commit();
        return Ok(new
        {
            items = rows,
            totalCount,
            facets,
            pagination = new
            {
                limit = effectiveLimit,
                hasMore,
                nextCursor,
                snapshotMaxId
            },
            query = new
            {
                sort = effectiveSort,
                direction,
                q = normalizedQuery,
                sourceIds = normalizedSourceIds,
                unifiedCategory = normalizedCategory,
                seen,
                minSeeders
            }
        });
    }

    private static string PagedSortExpression(string sort, string categorySql) => sort switch
    {
        "seeders" => PagedSeedersSql,
        "grabs" => PagedGrabsSql,
        "score" => PagedScoreSql,
        "title" => "feed_lower(COALESCE(NULLIF(releases.title_clean, ''), releases.title, ''))",
        "source" => "feed_lower(COALESCE(sources.name, ''))",
        "category" => $"CASE ({categorySql}) {string.Join(" ", CategoryGroupCatalog.CanonicalKeys.Select(key => $"WHEN '{key}' THEN '{CategoryGroupCatalog.LabelForKey(key).ToLowerInvariant().Replace("'", "''")}'"))} ELSE '' END",
        "codec" => "feed_lower(COALESCE(releases.codec, ''))",
        "size" => "COALESCE(releases.size_bytes, 0)",
        "episode" => "(MAX(COALESCE(releases.season, 0), 0) * 1000 + MAX(COALESCE(releases.episode, 0), 0))",
        "quality" => "CASE WHEN lower(releases.resolution) LIKE '%2160%' OR lower(releases.resolution) LIKE '%4k%' THEN 4 WHEN releases.resolution LIKE '%1080%' THEN 3 WHEN releases.resolution LIKE '%720%' THEN 2 WHEN releases.resolution LIKE '%480%' THEN 1 ELSE 0 END",
        _ => PagedPublishedAtSql
    };

    private static string BuildPagedFeedFingerprint(
        string sort,
        string? query,
        string? unifiedCategory,
        int? seen,
        int? minSeeders,
        IReadOnlyList<long> sourceIds,
        string direction, string? quality, long? publishedAfter, bool missingPoster, bool categorized)
    {
        var canonical = string.Join("\n", new[]
        {
            $"sort={sort}",
            $"q={query ?? string.Empty}",
            $"unifiedCategory={unifiedCategory ?? string.Empty}",
            $"seen={seen?.ToString() ?? string.Empty}",
            $"minSeeders={minSeeders?.ToString() ?? string.Empty}",
            $"sourceIds={string.Join(',', sourceIds)}",
            $"direction={direction}", $"quality={quality}", $"publishedAfter={publishedAfter}",
            $"missingPoster={missingPoster}", $"categorized={categorized}"
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    // GET /api/feed/top?hours=24&take=5&sourceId=1
    [EnableRateLimiting("stats-heavy")]
    [HttpGet("top")]
    public IActionResult Top(
        [FromQuery] int? hours,
        [FromQuery] int? take,
        [FromQuery] int? perCategoryTake,
        [FromQuery] string? sort,
        [FromQuery] string? dedupe,
        [FromQuery] int? limit,
        [FromQuery] long? sourceId,
        [FromQuery] long? indexerId,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        const bool supportsEntityDedupe = true;
        var effectiveSourceId = sourceId ?? indexerId;
        var effectiveHours = Math.Clamp(hours ?? 24, 1, TopMaxHours);
        var effectiveTake = Math.Clamp(take ?? limit ?? 5, 1, TopMaxTake);
        var effectivePerCategoryTake = Math.Clamp(perCategoryTake ?? effectiveTake, 1, TopMaxTake);
        var effectiveSort = NormalizeTopSort(sort);
        // Keep omitted dedupe fully backward-compatible: no dedupe unless explicitly requested.
        var effectiveDedupe = NormalizeTopDedupe(dedupe, supportsEntityDedupe);
        var sinceTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (effectiveHours * 60L * 60L);
        var cacheKey = $"feed:top:v5:{effectiveSourceId?.ToString() ?? "all"}:{effectiveHours}:{effectiveTake}:{effectivePerCategoryTake}:{effectiveSort}:{effectiveDedupe}";
        if (_cache.TryGetValue<object>(cacheKey, out var cached) && cached is not null)
            return Ok(cached);
        var inflightKey = $"{_db.DbPath}|{cacheKey}";
        var sharedComputation = TopInFlight.GetOrAdd(
            inflightKey,
            _ => new Lazy<object>(
                () => ComputeTopResult(
                    cacheKey,
                    effectiveSourceId,
                    effectiveHours,
                    effectiveTake,
                    effectivePerCategoryTake,
                    effectiveSort,
                    effectiveDedupe,
                    supportsEntityDedupe,
                    sinceTs,
                    // CancellationToken.None: the Lazy is shared across concurrent requests.
                    // Passing the first caller's CT would fault the Lazy if that request is
                    // cancelled, propagating the cancellation to all waiting callers.
                    CancellationToken.None),
                LazyThreadSafetyMode.ExecutionAndPublication));

        try
        {
            var result = sharedComputation.Value;
            return Ok(result);
        }
        finally
        {
            TopInFlight.TryRemove(new KeyValuePair<string, Lazy<object>>(inflightKey, sharedComputation));
        }
    }

    private static string BuildTopBaseSql(bool filterSource, bool inline = false)
    {
        var sourceFilterSql = filterSource ? "releases.source_id = @sid AND " : string.Empty;
        return $"""
        WITH base AS {(inline ? "NOT MATERIALIZED " : string.Empty)}(
          SELECT
            releases.id as id,
            releases.source_id as sourceId,
            title,
            releases.title_clean as titleClean,
            releases.year,
            season,
            episode,
            resolution,
            source,
            codec,
            release_group as releaseGroup,
            media_type as mediaType,
            seeders,
            leechers,
            grabs,
            size_bytes as sizeBytes,
            published_at_ts as publishedAt,
            releases.category_id as categoryId,
            sc.name as categoryName,
            std_category_id as stdCategoryId,
            spec_category_id as specCategoryId,
            category_ids as categoryIds,
            releases.unified_category as unifiedCategory,
            ({ResolvedTopCategoryKeySql}) as unifiedCategoryKey,
            ({ResolvedTopCategoryLabelSql}) as unifiedCategoryLabel,
            seen,
            releases.tracker_page_url as trackerPageUrl,
            ('/api/releases/' || releases.id || '/download') as downloadPath,
            releases.entity_id as entityId,
            CASE
                WHEN COALESCE(releases.poster_file, me.poster_file) IS NOT NULL
                     AND COALESCE(releases.poster_file, me.poster_file) <> ''
                THEN ('/api/posters/release/' || releases.id || '?v=' || COALESCE(releases.poster_updated_at_ts, me.poster_updated_at_ts, 0))
                ELSE NULL
            END as posterUrl,
            COALESCE(releases.poster_updated_at_ts, me.poster_updated_at_ts, 0) as posterUpdatedAtTs,
            poster_last_error as posterLastError,
            poster_last_attempt_ts as posterLastAttemptTs,
            COALESCE(me.ext_overview, releases.ext_overview) as overview,
            COALESCE(me.ext_tagline, releases.ext_tagline) as tagline,
            COALESCE(me.ext_genres, releases.ext_genres) as genres,
            COALESCE(me.ext_release_date, releases.ext_release_date) as releaseDate,
            CAST(COALESCE(me.ext_runtime_minutes, releases.ext_runtime_minutes) AS INTEGER) as runtimeMinutes,
            COALESCE(me.ext_rating, releases.ext_rating) as rating,
            CAST(COALESCE(me.ext_votes, releases.ext_votes) AS INTEGER) as ratingVotes,
            COALESCE(me.ext_provider, releases.ext_provider) as detailsProvider,
            COALESCE(me.ext_provider_id, releases.ext_provider_id) as detailsProviderId,
            COALESCE(me.ext_updated_at_ts, releases.ext_updated_at_ts) as detailsUpdatedAtTs,
            COALESCE(me.ext_directors, releases.ext_directors) as directors,
            COALESCE(me.ext_writers, releases.ext_writers) as writers,
            COALESCE(me.ext_cast, releases.ext_cast) as cast,
            CAST(COALESCE(me.tmdb_id, releases.tmdb_id) AS INTEGER) as tmdbId,
            CAST(COALESCE(me.tvdb_id, releases.tvdb_id) AS INTEGER) as tvdbId,
            ras.in_sonarr as isInSonarr,
            ras.in_radarr as isInRadarr,
            ras.sonarr_url as sonarrUrl,
            ras.radarr_url as radarrUrl,
            COALESCE(ras.sonarr_url, ras.radarr_url) as openUrl,
            ras.checked_at_ts as arrCheckedAtTs,
            COALESCE(releases.title_normalized, lower(trim(COALESCE(releases.title_clean, releases.title, '')))) as titleNormalized,
            CASE
              WHEN COALESCE(releases.dedupe_key, '') <> '' THEN releases.dedupe_key
              WHEN COALESCE(releases.title_normalized, lower(trim(COALESCE(releases.title_clean, releases.title, ''))), '') <> '' THEN (
                'title_year:' || COALESCE(releases.title_normalized, lower(trim(COALESCE(releases.title_clean, releases.title, '')))) || '|' || COALESCE(CAST(releases.year AS TEXT), '-') || '|' || lower(trim(COALESCE(releases.media_type, '')))
              )
              ELSE ('release:' || CAST(releases.id AS TEXT))
            END as dedupeKey,
            (COALESCE(releases.grabs, 0) * 5 + COALESCE(releases.seeders, 0)) as topScore
          FROM releases
          LEFT JOIN media_entities me
            ON me.id = releases.entity_id
          LEFT JOIN source_categories sc
            ON sc.source_id = releases.source_id AND sc.cat_id = releases.category_id
          LEFT JOIN source_category_mappings scm
            ON scm.source_id = releases.source_id AND scm.cat_id = releases.category_id
          LEFT JOIN release_arr_status ras
            ON ras.release_id = releases.id
          WHERE {sourceFilterSql}releases.{TopWindowField} >= @sinceTs
        )
        """;
    }

    private object ComputeTopResult(
        string cacheKey,
        long? effectiveSourceId,
        int effectiveHours,
        int effectiveTake,
        int effectivePerCategoryTake,
        string effectiveSort,
        string effectiveDedupe,
        bool supportsEntityDedupe,
        long sinceTs,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _onTopCacheMissCompute?.Invoke();

        using var conn = _db.Open();

        var topSortOrderSql = BuildTopSortOrderSql("tmp", effectiveSort);
        var topDedupeKeySql = BuildTopDedupeKeySql("base", effectiveDedupe);
        var topRankOrderSql = BuildTopSortOrderSql("base", effectiveSort);
        var isDeduped = effectiveDedupe != "none";
        var rankSql = $"""
            ROW_NUMBER() OVER (
              PARTITION BY {topDedupeKeySql}
              ORDER BY {topRankOrderSql}
            ) as dedupeRn
            """;

        // Keep the existing path for none. In deduped modes, rank narrow rows before
        // joining the representative IDs back to the full metadata projection.
        var dedupedSql = isDeduped ? $"""
            ranked_dedupe AS (
              SELECT
                base.id,
                {topDedupeKeySql} as topGroupKey,
                COUNT(*) OVER (
                  PARTITION BY {topDedupeKeySql}
                  ORDER BY {topRankOrderSql}
                  ROWS BETWEEN UNBOUNDED PRECEDING AND UNBOUNDED FOLLOWING
                ) as releaseCount,
                {rankSql}
              FROM base
            ),
            deduped AS (
              SELECT base.*, ranked_dedupe.topGroupKey, ranked_dedupe.releaseCount
              FROM ranked_dedupe
              JOIN base ON base.id = ranked_dedupe.id
              WHERE ranked_dedupe.dedupeRn = 1
            )
            """ : $"""
            deduped AS (
              SELECT *
              FROM (
                SELECT base.*, {rankSql}
                FROM base
              ) ranked_dedupe
              WHERE ranked_dedupe.dedupeRn = 1
            )
            """;

        var baseCteSql = $"""
        {BuildTopBaseSql(effectiveSourceId.HasValue, inline: isDeduped)},
        {dedupedSql}
        """;

        var materializeArgs = new DynamicParameters();
        materializeArgs.Add("sinceTs", sinceTs);
        if (effectiveSourceId.HasValue) materializeArgs.Add("sid", effectiveSourceId.Value);

        const string tempTableName = "feed_top_deduped";
        conn.Execute($"DROP TABLE IF EXISTS temp.{tempTableName};");

        List<FeedRow> globalRows;
        IEnumerable<TopCategoryRow> categoryRows;
        try
        {
            var materializeSql = $"""
            CREATE TEMP TABLE {tempTableName} AS
            {baseCteSql}
            SELECT * FROM deduped;
            """;
            conn.Execute(materializeSql, materializeArgs);

            var globalSql = $"""
            SELECT *
            FROM (
              SELECT
                tmp.*,
                ROW_NUMBER() OVER (ORDER BY {topSortOrderSql}) as globalRn
              FROM {tempTableName} tmp
            ) ranked_global
            WHERE ranked_global.globalRn <= @take
            ORDER BY ranked_global.globalRn ASC;
            """;
            globalRows = conn.Query<FeedRow>(globalSql, new { take = effectiveTake }).ToList();

            var categoriesSql = $"""
            SELECT *
            FROM (
              SELECT
                tmp.*,
                COUNT(1) OVER (
                  PARTITION BY tmp.unifiedCategoryKey
                ) as catCount,
                ROW_NUMBER() OVER (
                  PARTITION BY tmp.unifiedCategoryKey
                  ORDER BY {topSortOrderSql}
                ) as catRn
              FROM {tempTableName} tmp
              WHERE tmp.unifiedCategoryKey IS NOT NULL
            ) ranked_category
            WHERE ranked_category.catRn <= @perCategoryTake
            ORDER BY ranked_category.catCount DESC,
                     COALESCE(ranked_category.unifiedCategoryLabel, ranked_category.unifiedCategoryKey) ASC,
                     ranked_category.unifiedCategoryKey ASC,
                     ranked_category.catRn ASC;
            """;
            categoryRows = conn.Query<TopCategoryRow>(categoriesSql, new { perCategoryTake = effectivePerCategoryTake }).ToList();
        }
        finally
        {
            conn.Execute($"DROP TABLE IF EXISTS temp.{tempTableName};");
        }

        // Global and category lists may contain the same representative.
        var references = isDeduped ? new Dictionary<long, string>() : null;
        foreach (var row in globalRows)
        {
            PopulateUnifiedCategoryMetadata(row);
            if (references is not null)
                AttachTopVariantReference(row, references, effectiveDedupe, effectiveSort, effectiveSourceId, sinceTs, effectiveHours);
        }

        var categoryResults = new List<object>();
        string? currentKey = null;
        string? currentLabel = null;
        var currentCount = 0;
        List<FeedRow>? currentTop = null;

        foreach (var row in categoryRows)
        {
            PopulateUnifiedCategoryMetadata(row);
            if (string.IsNullOrWhiteSpace(row.UnifiedCategoryKey))
                continue;

            var key = row.UnifiedCategoryKey;
            var label = string.IsNullOrWhiteSpace(row.UnifiedCategoryLabel)
                ? key
                : row.UnifiedCategoryLabel;

            if (!string.Equals(currentKey, key, StringComparison.OrdinalIgnoreCase))
            {
                if (currentTop is not null && currentKey is not null && currentLabel is not null)
                {
                    categoryResults.Add(new
                    {
                        key = currentKey,
                        label = currentLabel,
                        count = currentCount,
                        top = currentTop
                    });
                }

                currentKey = key;
                currentLabel = label;
                currentCount = row.CatCount;
                currentTop = new List<FeedRow>(effectiveTake);
            }

            if (references is not null)
                AttachTopVariantReference(row, references, effectiveDedupe, effectiveSort, effectiveSourceId, sinceTs, effectiveHours);
            currentTop!.Add(row);
        }

        if (currentTop is not null && currentKey is not null && currentLabel is not null)
        {
            categoryResults.Add(new
            {
                key = currentKey,
                label = currentLabel,
                count = currentCount,
                top = currentTop
            });
        }

        var result = new
        {
            window = new
            {
                hours = effectiveHours,
                sinceUtc = DateTimeOffset.FromUnixTimeSeconds(sinceTs).UtcDateTime.ToString("O"),
                field = TopWindowField
            },
            takeUsed = effectiveTake,
            perCategoryTakeUsed = effectivePerCategoryTake,
            sortUsed = effectiveSort,
            dedupeUsed = effectiveDedupe,
            supportsEntityDedupe,
            globalTop = globalRows,
            categories = categoryResults
        };

        _cache.Set(cacheKey, result, TopCacheDuration);
        return result;
    }
}
