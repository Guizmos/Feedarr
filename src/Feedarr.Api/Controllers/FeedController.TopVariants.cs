using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Feedarr.Api.Controllers;

public sealed partial class FeedController
{
    private static readonly TimeSpan TopVariantsLifetime = TimeSpan.FromHours(24);
    private const int MaxTopVariantsReferenceLength = 4096;
    private const int MaxInlineVariantContextLength = 2048;
    private readonly ITimeLimitedDataProtector _topVariantProtector;

    private sealed record TopVariantContext(
        string Dedupe, string Sort, long? SourceId, long SinceTs, int Hours, string? GroupKey, string? GroupDigest = null);

    private sealed class TopVariantPageRow : FeedRow
    {
        public long TotalCount { get; set; }
    }

    private void AttachTopVariantReference(
        FeedRow row, Dictionary<long, string> references, string dedupe, string sort, long? sourceId, long sinceTs, int hours)
    {
        if (row.TopGroupKey is not { } groupKey)
            return;

        if (!references.TryGetValue(row.Id, out var reference))
        {
            var context = new TopVariantContext(dedupe, sort, sourceId, sinceTs, hours, groupKey);
            var payload = JsonSerializer.Serialize(context);
            // Bound URL length even when a legacy title or stored dedupe key is very long.
            if (payload.Length > MaxInlineVariantContextLength)
                payload = JsonSerializer.Serialize(context with { GroupKey = null, GroupDigest = ComputeGroupDigest(groupKey) });

            var issuedAt = DateTimeOffset.FromUnixTimeSeconds(sinceTs + hours * 3600L);
            reference = _topVariantProtector.Protect(payload, issuedAt + TopVariantsLifetime);
            references.Add(row.Id, reference);
        }

        row.VariantsRef = reference;
    }

    private static string ComputeGroupDigest(string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private TopVariantContext? ReadTopVariantContext(string? reference)
    {
        if (string.IsNullOrEmpty(reference) || reference.Length > MaxTopVariantsReferenceLength)
            return null;

        try
        {
            var context = JsonSerializer.Deserialize<TopVariantContext>(_topVariantProtector.Unprotect(reference, out var expiresAt));
            if (context is null ||
                context.Dedupe is not ("entity" or "title_year" or "title") ||
                context.Sort is not ("recent" or "grabs" or "seeders" or "score") ||
                context.Hours is < 1 or > TopMaxHours ||
                context.SinceTs <= 0 ||
                context.SinceTs != expiresAt.Subtract(TopVariantsLifetime).ToUnixTimeSeconds() - context.Hours * 3600L ||
                context.SinceTs > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                return null;

            if (context.GroupKey is not null)
                return context.GroupKey.Length > 0 && context.GroupDigest is null ? context : null;

            return context.Dedupe != "entity" &&
                context.GroupDigest is { Length: 64 } digest && digest.All(Uri.IsHexDigit)
                ? context
                : null;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    // GET /api/feed/top/variants?variantsRef=...&limit=50&offset=0
    [EnableRateLimiting("stats-heavy")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet("top/variants")]
    public IActionResult TopVariants(
        [FromQuery] string? variantsRef,
        [FromQuery] int? limit = null,
        [FromQuery] long offset = 0,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (ControllerContext.HttpContext?.Request.Query.Any(param =>
            param.Value.Count != 1 ||
            !(param.Key.Equals(nameof(variantsRef), StringComparison.OrdinalIgnoreCase) ||
              param.Key.Equals(nameof(limit), StringComparison.OrdinalIgnoreCase) ||
              param.Key.Equals(nameof(offset), StringComparison.OrdinalIgnoreCase))) == true)
            return BadRequest(new { error = "invalid_parameters" });

        var effectiveLimit = limit ?? PagedFeedDefaultLimit;
        if (effectiveLimit is < 1 or > PagedFeedMaxLimit)
            return BadRequest(new { error = "invalid_limit", message = $"limit must be between 1 and {PagedFeedMaxLimit}" });
        if (offset < 0 || offset > long.MaxValue - effectiveLimit)
            return BadRequest(new { error = "invalid_offset" });

        var context = ReadTopVariantContext(variantsRef);
        if (context is null)
            return BadRequest(new { error = "invalid_variants_ref" });

        var indexedFilter = string.Empty;
        long groupId = 0;
        if (context.Dedupe == "entity")
        {
            var key = context.GroupKey!;
            var separator = key.IndexOf(':');
            if (separator < 0 ||
                !long.TryParse(key.AsSpan(separator + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out groupId))
                return BadRequest(new { error = "invalid_variants_ref" });

            indexedFilter = key[..separator] switch
            {
                "entity" when groupId > 0 => "AND base.entityId = @groupId",
                "release" => "AND base.id = @groupId",
                _ => string.Empty
            };
            if (indexedFilter.Length == 0)
                return BadRequest(new { error = "invalid_variants_ref" });
        }

        using var conn = _db.Open();
        var keySql = BuildTopDedupeKeySql("base", context.Dedupe);
        var groupPredicate = $"{keySql} = @groupKey";
        if (context.GroupDigest is not null)
        {
            conn.CreateFunction<string, string>("feed_top_group_digest", ComputeGroupDigest, isDeterministic: true);
            groupPredicate = $"feed_top_group_digest({keySql}) = @groupDigest";
        }

        // Count and page come from the same SQLite statement, including an out-of-range page.
        var sql = $"""
        {BuildTopBaseSql(context.SourceId.HasValue, inline: true)},
        matched AS MATERIALIZED (
          SELECT base.id, base.publishedAt, base.grabs, base.seeders, base.topScore
          FROM base
          WHERE {groupPredicate} {indexedFilter}
        ),
        page AS (
          SELECT m.*
          FROM matched m
          ORDER BY {BuildTopSortOrderSql("m", context.Sort)}
          LIMIT @limit OFFSET @offset
        ),
        page_items AS MATERIALIZED (
          SELECT base.*
          FROM page
          JOIN base ON base.id = page.id
        )
        SELECT items.*, totals.totalCount
        FROM (SELECT COUNT(*) AS totalCount FROM matched) totals
        LEFT JOIN page_items items ON 1 = 1
        ORDER BY {BuildTopSortOrderSql("items", context.Sort)};
        """;
        var rows = conn.Query<TopVariantPageRow>(new CommandDefinition(sql, new
        {
            sinceTs = context.SinceTs,
            sid = context.SourceId,
            groupId,
            groupKey = context.GroupKey,
            groupDigest = context.GroupDigest,
            limit = effectiveLimit,
            offset
        }, cancellationToken: ct)).AsList();

        var totalCount = rows[0].TotalCount;
        if (totalCount == 0)
            return NotFound(new { error = "top_variant_group_unavailable" });

        // A left join returns one row with a null release when the requested page is empty.
        List<FeedRow> items = [];
        if (offset < totalCount)
        {
            foreach (var row in rows)
            {
                PopulateUnifiedCategoryMetadata(row);
                items.Add(row);
            }
        }

        var endOffset = offset + items.Count;
        return Ok(new
        {
            totalCount,
            limit = effectiveLimit,
            offset,
            nextOffset = endOffset < totalCount ? (long?)endOffset : null,
            items
        });
    }
}
