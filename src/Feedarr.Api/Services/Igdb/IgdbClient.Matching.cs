using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Feedarr.Api.Services.Resilience;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;
using System.Security.Cryptography;

namespace Feedarr.Api.Services.Igdb;

internal sealed record IgdbExactFirstCollection(JsonElement ExactWindow, IReadOnlyList<GameObservation> Candidates,
    string? CoverageFailure)
{
    internal bool Complete => CoverageFailure is null;
}

public sealed partial class IgdbClient
{
    internal bool MatchingEnabled => GetCreds() is not null;
    internal const int MatchingPageSize = 25;
    internal const int MatchingMaximumPages = 4;
    // Preserve the 100-identity / six-request budget per query. A single 101-row
    // window avoids relevance-order drift between pages; row 101 still refuses
    // truncation. Terminal empty probe + full-window recheck remain mandatory.
    private sealed record CompleteResponse(JsonElement Value);
    internal Task<JsonElement> ReadMatchingCandidatesAsync(string title, CancellationToken ct) =>
        ReadMatchingCandidatesAsync(title, exact: false, ct);

    // Offline plan. Each window costs at most three requests, including its
    // terminal probe and recheck. Both windows share one attempt deadline.
    internal async Task<IgdbExactFirstCollection> ReadExactFirstMatchingCandidatesAsync(string title, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        var exact = await ReadExactMatchingCandidatesAsync(title, deadline.Token).ConfigureAwait(false);
        var first = GameCandidateAdapter.Project("igdb", exact, completeIgdbCollection: true);
        // Completeness of a literal filter does not cover related editions or
        // alternative spellings admitted by the ranker. Keep the exact window
        // for inspection and obtain broader coverage before ranking.
        JsonElement broad;
        try
        {
            broad = await ReadMatchingCandidatesAsync(title, deadline.Token).ConfigureAwait(false);
        }
        catch (InvalidDataException error) when (error.Message == "game_search_coverage_unavailable")
        {
            return new(exact, [], error.Data["IgdbCoverageReason"] as string ?? error.Message);
        }
        var expanded = GameCandidateAdapter.Project("igdb", broad, completeIgdbCollection: true);
        var byIdentity = first.ToDictionary(row => row.Candidate.Identity);
        var rawExact = exact.EnumerateArray().ToDictionary(row => row.GetProperty("id").GetInt32());
        foreach (var (row, raw) in expanded.Zip(broad.EnumerateArray()))
        {
            var id = raw.GetProperty("id").GetInt32();
            if (rawExact.TryGetValue(id, out var firstRecord) && !SameMatchingRecord(firstRecord, raw))
                return new(exact, [], "conflicting-provider-records");
            byIdentity.TryAdd(row.Candidate.Identity, row);
        }
        if (byIdentity.Count > MatchingPageSize * MatchingMaximumPages)
            return new(exact, [], "candidate_budget_exceeded");
        if (byIdentity.Values.Any(row => row.Candidate.Game!.RelatedIdentities.Any(id => !byIdentity.ContainsKey(id))))
            return new(exact, [], "related_identity_not_covered");
        return new(exact, byIdentity.Values.ToArray(), null);
    }

    internal Task<JsonElement> ReadExactMatchingCandidatesAsync(string title, CancellationToken ct) =>
        ReadMatchingCandidatesAsync(title, exact: true, ct);

    private async Task<JsonElement> ReadMatchingCandidatesAsync(string title, bool exact, CancellationToken ct)
    {
        if (exact && (string.IsNullOrWhiteSpace(title) || title.Length > 200 || title.Any(char.IsControl)))
            throw new ArgumentException("game_query_unsupported", nameof(title));
        var credentials = GetCreds() ?? throw new InvalidDataException("game_provider_unavailable");
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            credentials.ClientId + "\0" + credentials.ClientSecret)));
        var fetched = false;
        var cleaned = CleanQuery(title);
        var exactNames = exact ? ExactNames(cleaned) : null;
        var strategy = exact ? "igdb-exact-window-v2" : "igdb-window-v1";
        var cacheTitle = exactNames is null ? cleaned : string.Join('\n', exactNames);
        var response = await _matchingState.Responses.GetAsync($"{strategy}:{fingerprint}:{cacheTitle}",
            async token => { fetched = true; return new CompleteResponse(await ReadCompleteMatchingWindowAsync(cleaned, credentials, exactNames, token).ConfigureAwait(false)); },
            value => GetCreds() == credentials && ValidMatchingResponse(value.Value), ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        MatchingAttemptDiagnostics.Current?.Response("igdb", fetched ? "provider_response" : "cache_or_coalesced");
        return response!.Value;
    }

    private static bool SameMatchingRecord(JsonElement a, JsonElement b) =>
        JsonNode.DeepEquals(JsonNode.Parse(a.GetRawText()), JsonNode.Parse(b.GetRawText()));

    private static bool ValidMatchingResponse(JsonElement value)
    {
        try { GameCandidateAdapter.Project("igdb", value, completeIgdbCollection: true); return true; }
        catch (Exception error) when (error is InvalidDataException or JsonException or InvalidOperationException) { return false; }
    }

    private static InvalidDataException MatchingHttpFailure(HttpResponseMessage response, string step)
    {
        var status = (int)response.StatusCode;
        var error = new InvalidDataException("game_provider_unavailable");
        error.Data["IgdbHttpStatus"] = status;
        error.Data["IgdbHttpStep"] = step;
        error.Data["IgdbHttpReason"] = status switch
        {
            400 => "igdb_http_bad_request",
            401 => "igdb_http_unauthorized",
            403 => "igdb_http_forbidden",
            429 => "igdb_http_rate_limited",
            >= 500 => "igdb_http_server_error",
            _ => "igdb_http_error"
        };
        return error;
    }

    private static string[] ExactNames(string title) =>
        new[] { title, title.Replace('’', '\''), title.Replace('\'', '’') }.Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToArray();

    private async Task<JsonElement> ReadCompleteMatchingWindowAsync(string title, (string ClientId, string ClientSecret) credentials,
        string[]? exactNames, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        ct = deadline.Token;
        var token = await GetTokenAsync(ct, reportMatchingHttpFailure: true).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidDataException("game_provider_unavailable");
        var collected = new List<JsonElement>();
        var ids = new HashSet<int>();
        var providerResults = 0;
        var offset = 0;
        const int window = MatchingPageSize * MatchingMaximumPages + 1;
        var requests = 0;
        // Merge punctuation variants of a supplied apostrophe into one exact
        // window. A title without an apostrophe never generates invented spellings.
        var terms = exactNames?.Select(name =>
            $"name ~ \"{EscapeIgdb(name)}\" | alternative_names.name ~ \"{EscapeIgdb(name)}\"");
        var plan = terms is null ? $"search \"{EscapeIgdb(title)}\";"
            : $"where {string.Join(" | ", terms)}; sort id asc;";
        InvalidDataException Coverage(string reason)
        {
            var error = new InvalidDataException("game_search_coverage_unavailable");
            error.Data["ProviderResultCount"] = providerResults;
            error.Data["IgdbCoverageReason"] = reason;
            error.Data["IgdbOffset"] = offset;
            error.Data["IgdbLimit"] = window;
            error.Data["IgdbUniqueCount"] = ids.Count;
            error.Data["IgdbRequests"] = requests;
            return error;
        }
        static int Identity(JsonElement item)
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("id", out var id) ||
                id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out var value) || value <= 0)
                throw new InvalidDataException("game_search_identity_invalid");
            return value;
        }
        async Task<JsonElement> Page(int offsetValue, int limit, string step)
        {
            ct.ThrowIfCancellationRequested();
            offset = offsetValue; requests++;
            var body = $"{plan} fields id,name,alternative_names.name,first_release_date,platforms,game_type.type,version_title,version_parent,remakes,remasters,cover.url,summary,genres.name,total_rating,total_rating_count; limit {limit}; offset {offset};";
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.igdb.com/v4/games")
            { Content = new StringContent(body, Encoding.UTF8, "text/plain") };
            request.Headers.Add("Client-ID", credentials.ClientId);
            request.Headers.Add("Authorization", $"Bearer {token}");
            request.Options.Set(TransientHttpRetryHandler.DisableRetries, true);
            var watch = Stopwatch.StartNew();
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            _stats.RecordIgdb(response.IsSuccessStatusCode, watch.ElapsedMilliseconds);
            if (!response.IsSuccessStatusCode)
            {
                var error = MatchingHttpFailure(response, step);
                error.Data["IgdbOffset"] = offset;
                error.Data["IgdbLimit"] = limit;
                error.Data["IgdbRequests"] = requests;
                throw error;
            }
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            var value = json.RootElement;
            if (value.ValueKind != JsonValueKind.Array) throw Coverage("invalid_window");
            providerResults = value.GetArrayLength();
            if (providerResults > limit) throw Coverage("invalid_window");
            return value.Clone();
        }
        var first = await Page(0, window, "initial_window").ConfigureAwait(false);
        if (first.GetArrayLength() >= window) throw Coverage("candidate_budget_exceeded");
        foreach (var item in first.EnumerateArray())
        {
            if (!ids.Add(Identity(item))) throw Coverage("duplicate_identity");
            collected.Add(item);
        }
        if (collected.Count > 0)
        {
            if ((await Page(collected.Count, window, "terminal_probe").ConfigureAwait(false)).GetArrayLength() != 0)
                throw Coverage("terminal_probe_nonempty");
            if (!SameMatchingRecord(first, await Page(0, window, "window_recheck").ConfigureAwait(false))) throw Coverage("window_changed");
        }
        ct.ThrowIfCancellationRequested();
        MatchingAttemptDiagnostics.Current?.Collection(exactNames is not null ? "igdb_exact_window" : "igdb_single_window", "complete", requests, requests);
        return JsonSerializer.SerializeToElement(collected);
    }
}
