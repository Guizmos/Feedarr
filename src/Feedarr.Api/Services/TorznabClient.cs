using System.Net.Http.Headers;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using Feedarr.Api.Services.Security;

namespace Feedarr.Api.Services.Torznab;

public sealed class TorznabClient
{
    private readonly HttpClient _http;
    private readonly OutboundDestinationPolicy _outboundPolicy;
    private readonly TorznabRssParser _parser;
    private readonly ILogger<TorznabClient> _log;

    public TorznabClient(HttpClient http, TorznabRssParser parser, ILogger<TorznabClient> log, OutboundDestinationPolicy? outboundPolicy = null)
    {
        _http = http;
        _outboundPolicy = outboundPolicy ?? new OutboundDestinationPolicy(new Feedarr.Api.Options.OutboundSecurityOptions());
        _parser = parser;
        _log = log;
    }

    private static string NormalizeAuthMode(string? mode)
    {
        mode = (mode ?? "").Trim().ToLowerInvariant();
        return mode == "header" ? "header" : "query";
    }

    private string BuildUrl(string baseUrl, string authMode, string apiKey, Dictionary<string, string> query)
    {
        if (!OutboundUrlGuard.TryNormalizeTorznabUrl(baseUrl, out var normalizedUrl, out var error,
                _outboundPolicy, OutboundDestinationContext.TrustedIntegration))
        {
            if (error == SsrfBlockedException.Code) throw new SsrfBlockedException();
            throw new ArgumentException(error, nameof(baseUrl));
        }
        var uri = new Uri(normalizedUrl);
        var q = new List<string>();

        if (!string.IsNullOrWhiteSpace(uri.Query))
        {
            var existing = uri.Query.TrimStart('?');
            if (!string.IsNullOrWhiteSpace(existing)) q.Add(existing);
        }

        foreach (var kv in query)
            q.Add($"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}");

        if (authMode == "query" && !string.IsNullOrWhiteSpace(apiKey))
            q.Add($"apikey={Uri.EscapeDataString(apiKey)}");

        var ub = new UriBuilder(uri) { Query = string.Join("&", q) };
        return ub.ToString();
    }

    private HttpRequestMessage BuildReq(string url, string authMode, string apiKey)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);

        req.Headers.UserAgent.Add(new ProductInfoHeaderValue("Feedarr", "1.0"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/xml"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/xml"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));

        if (authMode == "header" && !string.IsNullOrWhiteSpace(apiKey))
            req.Headers.TryAddWithoutValidation("X-Api-Key", apiKey);

        return req;
    }

    private async Task EnsureSuccessOrLogAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode) return;

        var body = "";
        try { body = await resp.Content.ReadAsStringAsync(ct); } catch { /* best effort */ }
        if (body.Length > 500) body = body[..500];

        _log.LogWarning("HTTP {StatusCode} from {Url}: {Body}",
            (int)resp.StatusCode, resp.RequestMessage?.RequestUri?.GetLeftPart(UriPartial.Path), body);

        resp.EnsureSuccessStatusCode(); // throw avec le status code standard
    }

    // ✅ retry 1 fois si timeout HttpClient (TaskCanceledException sans cancellation globale)
    // Utilise une factory pour créer un nouveau HttpRequestMessage à chaque tentative
    // (un HttpRequestMessage ne peut être envoyé qu'une seule fois)
    private async Task<HttpResponseMessage> SendWithRetryAsync(
        Func<HttpRequestMessage> requestFactory, CancellationToken ct)
    {
        HttpResponseMessage? response = null;
        var req = requestFactory();
        try
        {
            response = await _http.SendAsync(req, ct).ConfigureAwait(false);            return response;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            req.Dispose();
            response?.Dispose();
            await Task.Delay(500, ct).ConfigureAwait(false);            var retryReq = requestFactory();
            try
            {
                return await _http.SendAsync(retryReq, ct).ConfigureAwait(false);            }
            catch
            {
                retryReq.Dispose();
                throw;
            }
        }
        catch
        {
            req.Dispose();
            response?.Dispose();
            throw;
        }
    }

    // =========================
    // CAPS
    // =========================
    public async Task<string> FetchCapsRawAsync(string torznabUrl, string authMode, string apiKey, CancellationToken ct)
    {
        // Prowlarr Torznab proxy ALWAYS uses apikey in query
        var isProwlarr = IsProwlarrTorznabUrl(torznabUrl);
        authMode = isProwlarr ? "query" : NormalizeAuthMode(authMode);

        var url = BuildUrl(torznabUrl, authMode, apiKey, new() { ["t"] = "caps" });

        using var resp = await SendWithRetryAsync(() => BuildReq(url, authMode, apiKey), ct).ConfigureAwait(false);        await EnsureSuccessOrLogAsync(resp, ct).ConfigureAwait(false);
        return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);    }

    public async Task<List<(int id, string name, bool isSub, int? parentId)>> FetchCapsAsync(
        string torznabUrl, string authMode, string apiKey, CancellationToken ct)
    {
        var xml = await FetchCapsRawAsync(torznabUrl, authMode, apiKey, ct).ConfigureAwait(false);
        var doc = XmlSecureParser.Parse(xml);
        var cats = new List<(int, string, bool, int?)>();

        foreach (var cat in doc.Descendants().Where(x => x.Name.LocalName == "category"))
        {
            var idAttr = cat.Attribute("id")?.Value;
            var nameAttr = cat.Attribute("name")?.Value;

            if (int.TryParse(idAttr, out var id) && !string.IsNullOrWhiteSpace(nameAttr))
            {
                cats.Add((id, nameAttr!.Trim(), false, null));

                foreach (var sub in cat.Elements().Where(x => x.Name.LocalName == "subcat"))
                {
                    var sidAttr = sub.Attribute("id")?.Value;
                    var snameAttr = sub.Attribute("name")?.Value;

                    if (int.TryParse(sidAttr, out var sid) && !string.IsNullOrWhiteSpace(snameAttr))
                        cats.Add((sid, snameAttr!.Trim(), true, id));
                }
            }
        }

        return cats;
    }

    // Detect Prowlarr Torznab URL pattern: /{id}/api
    // Prowlarr Torznab proxy only supports t=search, not t=recent/t=rss
    private static bool IsProwlarrTorznabUrl(string url)
    {
        // Pattern: baseUrl/{numeric_id}/api
        return System.Text.RegularExpressions.Regex.IsMatch(
            url, @"/\d+/api/?(\?|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    // =========================
    // RSS latest (recent/rss/search)
    // =========================
    public async Task<(List<TorznabItem> items, string usedMode)> FetchLatestAsync(
        string torznabUrl, string authMode, string apiKey, int limit, CancellationToken ct, bool allowSearch = true)
    {
        // Prowlarr Torznab proxy ALWAYS uses apikey in query, never header
        // and only supports t=search (not t=recent or t=rss)
        var isProwlarr = IsProwlarrTorznabUrl(torznabUrl);
        if (isProwlarr)
        {
            authMode = "query"; // Force query auth for Prowlarr Torznab
            _log.LogDebug("Detected Prowlarr Torznab URL, forcing authMode=query and t=search");
        }
        else
        {
            authMode = NormalizeAuthMode(authMode);
        }
        limit = Math.Clamp(limit, 1, 200);

        // Prowlarr only supports t=search, Jackett supports all modes
        var modes = isProwlarr
            ? new[] { "search" }
            : (allowSearch ? new[] { "recent", "rss", "search" } : new[] { "recent", "rss" });

        foreach (var mode in modes)
        {
            var query = new Dictionary<string, string>
            {
                ["t"] = mode,
                ["limit"] = limit.ToString()
            };

            if (mode == "search") query["q"] = "";

            var url = BuildUrl(torznabUrl, authMode, apiKey, query);
            if (_log.IsEnabled(LogLevel.Debug))
                _log.LogDebug("Torznab fetch url={Url} mode={Mode}", SensitiveUrlSanitizer.Sanitize(url), mode);

            try
            {
                using var resp = await SendWithRetryAsync(() => BuildReq(url, authMode, apiKey), ct).ConfigureAwait(false);                await EnsureSuccessOrLogAsync(resp, ct).ConfigureAwait(false);
                var xml = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);                var items = _parser.Parse(xml);

                if (items.Count > 0)
                    return (items, mode);
            }
            catch (HttpRequestException ex) when (!SsrfBlockedException.IsBlocked(ex) && !isProwlarr && mode != "search")
            {
                // For Jackett, if recent/rss fails, try next mode
                _log.LogDebug("Torznab mode={Mode} failed exceptionType={ExceptionType}: {Error}, trying next", mode, ex.GetType().Name, ErrorMessageSanitizer.ToOperationalMessage(ex));
                continue;
            }
        }

        return (new List<TorznabItem>(), "none");
    }

    // =========================
    // CATEGORY PREVIEW (single category, 1-2 HTTP calls)
    // =========================

    /// <summary>
    /// Fetches the latest results for a single category.
    /// Makes at most 2 HTTP calls: t=search&amp;cat={catId}&amp;q= (then q=* if empty).
    /// Equivalent to Jackett's dashboard category filter.
    /// </summary>
    public async Task<List<TorznabItem>> FetchSingleCategoryPreviewAsync(
        string torznabUrl,
        string authMode,
        string apiKey,
        int catId,
        int limit,
        CancellationToken ct)
    {
        var isProwlarr = IsProwlarrTorznabUrl(torznabUrl);
        authMode = isProwlarr ? "query" : NormalizeAuthMode(authMode);
        limit = Math.Clamp(limit, 1, 50);

        async Task<List<TorznabItem>> SearchAsync(string q)
        {
            var query = new Dictionary<string, string>
            {
                ["t"] = "search",
                ["limit"] = limit.ToString(),
                ["q"] = q,
                ["cat"] = catId.ToString()
            };
            var url = BuildUrl(torznabUrl, authMode, apiKey, query);
            if (_log.IsEnabled(LogLevel.Debug))
                _log.LogDebug("CategoryPreview url={Url} catId={CatId} q={Q}", SensitiveUrlSanitizer.Sanitize(url), catId, q);
            using var resp = await SendWithRetryAsync(() => BuildReq(url, authMode, apiKey), ct).ConfigureAwait(false);            await EnsureSuccessOrLogAsync(resp, ct).ConfigureAwait(false);            var xml = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);            return _parser.Parse(xml);
        }

        var items = await SearchAsync("").ConfigureAwait(false);        if (items.Count == 0)
            items = await SearchAsync("*"); // some indexers require a non-empty q

        _log.LogInformation(
            "CategoryPreview: catId={CatId} limit={Limit} count={Count}",
            catId, limit, items.Count);

        return items;
    }

    public async Task<(List<TorznabItem> items, string usedMode, bool usedAggregated)> FetchLatestByCategoriesAsync(
        string torznabUrl,
        string authMode,
        string apiKey,
        int limit,
        IReadOnlyCollection<int> categoryIds,
        CancellationToken ct)
    {
        if (categoryIds is null || categoryIds.Count == 0)
        {
            var (items, mode) = await FetchLatestAsync(torznabUrl, authMode, apiKey, limit, ct).ConfigureAwait(false);            return (items, mode, false);
        }

        // Prowlarr Torznab proxy ALWAYS uses apikey in query
        var isProwlarr = IsProwlarrTorznabUrl(torznabUrl);
        authMode = isProwlarr ? "query" : NormalizeAuthMode(authMode);
        limit = Math.Clamp(limit, 1, 200);

        var distinctIds = categoryIds.Where(id => id > 0).Distinct().ToArray();
        if (distinctIds.Length == 0)
        {
            var (items, mode) = await FetchLatestAsync(torznabUrl, authMode, apiKey, limit, ct).ConfigureAwait(false);            return (items, mode, false);
        }

        async Task<List<TorznabItem>> TrySearchAsync(string? searchQuery, string? cat)
        {
            var query = new Dictionary<string, string>
            {
                ["t"] = "search",
                ["limit"] = limit.ToString(),
                ["q"] = searchQuery ?? ""
            };
            if (!string.IsNullOrWhiteSpace(cat))
                query["cat"] = cat;

            var url = BuildUrl(torznabUrl, authMode, apiKey, query);
            if (_log.IsEnabled(LogLevel.Debug))
                _log.LogDebug("Torznab search url={Url} cat={Cat} q={Query}", SensitiveUrlSanitizer.Sanitize(url), cat ?? "-", searchQuery ?? "");
            using var resp = await SendWithRetryAsync(() => BuildReq(url, authMode, apiKey), ct).ConfigureAwait(false);            await EnsureSuccessOrLogAsync(resp, ct).ConfigureAwait(false);
            var xml = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);            return _parser.Parse(xml);
        }

        static string GetMergeKey(TorznabItem it)
        {
            if (!string.IsNullOrWhiteSpace(it.Guid)) return it.Guid;
            if (!string.IsNullOrWhiteSpace(it.InfoHash)) return it.InfoHash;
            if (!string.IsNullOrWhiteSpace(it.DownloadUrl)) return it.DownloadUrl;
            if (!string.IsNullOrWhiteSpace(it.Link)) return it.Link;
            if (!string.IsNullOrWhiteSpace(it.Title)) return it.Title;
            return Guid.NewGuid().ToString("N");
        }

        static void EnsureItemCategories(TorznabItem it, int? forcedCatId)
        {
            if (it.CategoryIds is null)
                it.CategoryIds = new List<int>();

            if (forcedCatId.HasValue)
            {
                if (!it.CategoryIds.Contains(forcedCatId.Value))
                    it.CategoryIds.Add(forcedCatId.Value);
                if (!it.CategoryId.HasValue)
                    it.CategoryId = forcedCatId.Value;
            }
            else if (it.CategoryId.HasValue && !it.CategoryIds.Contains(it.CategoryId.Value))
            {
                it.CategoryIds.Add(it.CategoryId.Value);
            }

            if (!it.SpecCategoryId.HasValue || !it.StdCategoryId.HasValue)
            {
                foreach (var id in it.CategoryIds)
                {
                    if (!it.SpecCategoryId.HasValue && id >= 10000)
                        it.SpecCategoryId = id;
                    else if (!it.StdCategoryId.HasValue && id >= 1000 && id <= 8999)
                        it.StdCategoryId = id;
                    if (it.SpecCategoryId.HasValue && it.StdCategoryId.HasValue)
                        break;
                }
            }
        }

        static void MergeItem(Dictionary<string, TorznabItem> merged, TorznabItem it, int? forcedCatId)
        {
            EnsureItemCategories(it, forcedCatId);

            var key = GetMergeKey(it);
            if (merged.TryGetValue(key, out var existing))
            {
                if (existing.CategoryIds is null)
                    existing.CategoryIds = new List<int>();

                if (it.CategoryIds is { Count: > 0 })
                {
                    foreach (var cid in it.CategoryIds)
                    {
                        if (!existing.CategoryIds.Contains(cid))
                            existing.CategoryIds.Add(cid);
                    }
                }
                if (!existing.CategoryId.HasValue && it.CategoryId.HasValue)
                    existing.CategoryId = it.CategoryId;
                if (!existing.SpecCategoryId.HasValue && it.SpecCategoryId.HasValue)
                    existing.SpecCategoryId = it.SpecCategoryId;
                if (!existing.StdCategoryId.HasValue && it.StdCategoryId.HasValue)
                    existing.StdCategoryId = it.StdCategoryId;
            }
            else
            {
                merged[key] = it;
            }
        }

        static List<int> GetMissingCats(IEnumerable<TorznabItem> items, HashSet<int> requested)
        {
            var seen = new HashSet<int>();
            foreach (var it in items)
            {
                if (it.CategoryIds is { Count: > 0 })
                {
                    foreach (var cid in it.CategoryIds)
                    {
                        if (cid > 0) seen.Add(cid);
                    }
                }
                else if (it.CategoryId.HasValue && it.CategoryId.Value > 0)
                {
                    seen.Add(it.CategoryId.Value);
                }
            }

            return requested.Where(cid => !seen.Contains(cid)).ToList();
        }

        // 1) Try aggregated categories (cat=1,2,3) with q=""
        var catList = string.Join(",", distinctIds);
        var merged = new Dictionary<string, TorznabItem>(StringComparer.OrdinalIgnoreCase);
        var requestedSet = new HashSet<int>(distinctIds);
        var aggregatedCount = 0;
        var perCatAdded = 0;
        var usedAggregated = false;
        var modeUsed = "search_percat_all";

        if (!string.IsNullOrWhiteSpace(catList))
        {
            try
            {
                var items = await TrySearchAsync("", catList).ConfigureAwait(false);                if (items.Count == 0)
                    items = await TrySearchAsync("*", catList); // fallback for indexers needing a wildcard

                if (items.Count > 0)
                {
                    foreach (var it in items)
                        MergeItem(merged, it, null);
                    usedAggregated = true;
                    modeUsed = "search_aggregated+percat_all";
                }
            }
            catch (HttpRequestException ex) when (!SsrfBlockedException.IsBlocked(ex))
            {
                // fallback to per-category
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                // fallback to per-category
            }
        }

        aggregatedCount = merged.Count;
        foreach (var catId in distinctIds)
        {
            var before = merged.Count;
            var catItems = await TrySearchAsync("", catId.ToString()).ConfigureAwait(false);            if (catItems.Count == 0)
                catItems = await TrySearchAsync("*", catId.ToString()).ConfigureAwait(false);
            foreach (var it in catItems)
                MergeItem(merged, it, catId);

            var after = merged.Count;
            if (after > before) perCatAdded += (after - before);

            // Prune the merged dict to prevent unbounded memory growth when many
            // categories are requested (each per-cat call can add up to `limit` items).
            if (merged.Count > limit * 10)
            {
                var pruned = merged.Values
                    .OrderByDescending(item => item.PublishedAtTs ?? 0)
                    .Take(limit * 5)
                    .ToList();
                merged.Clear();
                foreach (var item in pruned)
                    merged[GetMergeKey(item)] = item;
            }
        }

        var mergedItems = merged.Values.ToList();
        var missingFinal = GetMissingCats(mergedItems, requestedSet);
        if (_log.IsEnabled(LogLevel.Debug) && missingFinal.Count > 0)
        {
            foreach (var cid in missingFinal)
            {
                _log.LogDebug("Torznab category {CategoryId} returned 0 items", cid);
            }
        }

        var finalItems = mergedItems
            .OrderByDescending(it => it.PublishedAtTs ?? 0)
            .ThenBy(it => it.Title ?? "", StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();

        _log.LogInformation(
            "Torznab category search summary aggregatedCount={AggregatedCount} perCatAdded={PerCatAdded} finalCount={FinalCount} missingCats={MissingCats} modeUsed={ModeUsed}",
            aggregatedCount,
            perCatAdded,
            finalItems.Count,
            missingFinal.Count > 0 ? string.Join(",", missingFinal) : "-",
            modeUsed
        );

        if (merged.Count > 0)
            return (finalItems, modeUsed, usedAggregated);

        var (fallbackItems, fallbackMode) = await FetchLatestAsync(torznabUrl, authMode, apiKey, limit, ct).ConfigureAwait(false);        return (fallbackItems, fallbackMode, false);
    }
}
