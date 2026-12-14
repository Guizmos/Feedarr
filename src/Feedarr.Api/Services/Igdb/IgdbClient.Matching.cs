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

    // Each window costs at most three requests, including its
    // terminal probe and recheck. Both windows share one attempt deadline.
    internal async Task<IgdbExactFirstCollection> ReadExactFirstMatchingCandidatesAsync(string title, CancellationToken ct,
        Func<GameObservation, bool>? canStopAtExact = null, CandidateRankingContext? context = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        // An explicit remaster supplies a narrower native lexical key than
        // the base name, which IGDB may index only on the original release.
        var editionSlug = context?.GameEdition == "remaster" ? LexicalSlug(title + " remastered") : null;
        var exact = editionSlug is null
            ? await ReadExactMatchingCandidatesAsync(title, deadline.Token).ConfigureAwait(false)
            : await ReadMatchingCandidatesAsync(title, exact: true, deadline.Token, editionSlug).ConfigureAwait(false);
        var first = GameCandidateAdapter.Project("igdb", exact, completeIgdbCollection: true);
        var relevant = context is null ? first : first.Where(row => !GameRivalScope.Incompatible(context, row.Candidate)).ToArray();
        if (canStopAtExact is not null && relevant is [var match] &&
            match.Candidate.Game is { Pc: true, Kind: not null } game &&
            (context is not null || game is { Edition: null, Kind: "Main Game" }) &&
            game.RelatedIdentities.All(id => first.Any(row => row.Candidate.Identity == id) ||
                id == game.VersionParent && context?.GameEdition is not null) &&
            !string.IsNullOrWhiteSpace(match.Image))
        {
            var primaryTitleMatches = TitleNormalizer.NormalizeTitleStrict(title) == TitleNormalizer.NormalizeTitleStrict(match.Details.Title!);
            var nativeEditionMatches = editionSlug is not null && GameRivalScope.Supports(context!, match.Candidate) &&
                TitleNormalizer.NormalizeTitleStrict(title) == TitleNormalizer.NormalizeTitleStrict(match.Candidate.Title);
            // An alias in the base-name window is not a complete view of
            // games whose primary title owns the query.
            if (primaryTitleMatches || nativeEditionMatches)
            {
                match = match with { Candidate = WithOfficialName(match, primaryTitleMatches ? null : match.Candidate.Title) };
                if (canStopAtExact(match))
                    return new(exact, [match], null);
            }
        }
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
        if (editionSlug is null && canStopAtExact is not null && first.Count == 0 && expanded.Count == 0 && LexicalSlug(title) is { } slug)
        {
            var lexical = await ReadMatchingCandidatesAsync(title, exact: true, deadline.Token, slug).ConfigureAwait(false);
            first = GameCandidateAdapter.Project("igdb", lexical, completeIgdbCollection: true)
                .Select(match => match with { Candidate = WithOfficialName(match) }).ToArray();
            if (!first.Any(row => ExactIdentityPolicy.OfficialExact(title, row.Candidate)))
                return new(exact, [], null);
            return new(exact, first, first.Any(row => row.Candidate.Game!.RelatedIdentities.Count != 0)
                ? "related_identity_not_covered" : null);
        }
        var byIdentity = first.ToDictionary(row => row.Candidate.Identity);
        var rawExact = exact.EnumerateArray().ToDictionary(row => row.GetProperty("id").GetInt32());
        foreach (var (row, raw) in expanded.Zip(broad.EnumerateArray()))
        {
            var id = raw.GetProperty("id").GetInt32();
            if (rawExact.TryGetValue(id, out var firstRecord) && !SameMatchingRecord(firstRecord, raw))
                return new(exact, [], "conflicting-provider-records");
            byIdentity.TryAdd(row.Candidate.Identity, row);
        }
        var observedIdentities = byIdentity.Keys.ToHashSet();
        if (context is not null)
        {
            var unrelated = byIdentity.Values.Where(row => GameRivalScope.Incompatible(context, row.Candidate) &&
                !byIdentity.Values.Any(owner => owner.Candidate.Game?.VersionParent == row.Candidate.Identity))
                .Select(row => row.Candidate.Identity).ToArray();
            foreach (var id in unrelated) byIdentity.Remove(id);
        }
        if (byIdentity.Count > MatchingPageSize * MatchingMaximumPages)
            return new(exact, [], "candidate_budget_exceeded");
        if (byIdentity.Values.Any(row => row.Candidate.Game!.RelatedIdentities.Any(id => !observedIdentities.Contains(id))))
            return new(exact, [], "related_identity_not_covered");
        var queryName = TitleNormalizer.NormalizeTitleStrict(title);
        if (context is { GameEdition: null } &&
            byIdentity.Values.Where(row => row.Candidate.Game is { Pc: true, Edition: null, Kind: "Main Game", VersionParent: null } &&
                TitleNormalizer.NormalizeTitleStrict(row.Details.Title) == queryName).ToArray() is [var main])
        {
            // Covered catalogue editions with distinct names cannot compete for
            // an unqualified base-game query which explicitly names their parent.
            foreach (var edition in byIdentity.Values.Where(row => row.Candidate.Game?.VersionParent == main.Candidate.Identity &&
                TitleNormalizer.NormalizeTitleStrict(row.Details.Title) != queryName).ToArray())
                byIdentity.Remove(edition.Candidate.Identity);
        }
        var covered = byIdentity.Values.Select(row =>
        {
            if (TitleNormalizer.NormalizeTitleStrict(row.Details.Title) == queryName)
                return row with { Candidate = WithOfficialName(row) };
            // A covered commercial edition can inherit its verified parent's
            // search spelling while keeping its own ID, scope and artwork.
            if (context?.GameEdition is not null && GameRivalScope.Supports(context, row.Candidate) &&
                row.Candidate.Game?.VersionParent is { } parent && byIdentity.TryGetValue(parent, out var owner) &&
                GameRivalScope.IsCommercialEditionOf(row.Candidate.Game, owner.Candidate.Game) &&
                TitleNormalizer.NormalizeTitleStrict(owner.Details.Title!) == TitleNormalizer.NormalizeTitleStrict(title))
                return row with { Candidate = WithOfficialName(row, owner.Details.Title) };
            return row;
        }).ToArray();
        return new(exact, covered, null);
    }

    internal Task<JsonElement> ReadExactMatchingCandidatesAsync(string title, CancellationToken ct) =>
        ReadMatchingCandidatesAsync(title, exact: true, ct);

    private async Task<JsonElement> ReadMatchingCandidatesAsync(string title, bool exact, CancellationToken ct, string? slug = null)
    {
        if (exact && (string.IsNullOrWhiteSpace(title) || title.Length > 200 || title.Any(char.IsControl)))
            throw new ArgumentException("game_query_unsupported", nameof(title));
        var credentials = GetCreds() ?? throw new InvalidDataException("game_provider_unavailable");
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            credentials.ClientId + "\0" + credentials.ClientSecret)));
        var fetched = false;
        var cleaned = CleanQuery(title);
        var exactNames = exact ? ExactNames(cleaned) : null;
        var strategy = slug is not null ? "igdb-slug-window" : exact ? "igdb-exact-window-v2" : "igdb-window-v1";
        var cacheTitle = slug ?? (exactNames is null ? cleaned : string.Join('\n', exactNames));
        var response = await _matchingState.Responses.GetAsync($"{strategy}:{fingerprint}:{cacheTitle}",
            async token => { fetched = true; return new CompleteResponse(await ReadCompleteMatchingWindowAsync(cleaned, credentials, exactNames, token, slug).ConfigureAwait(false)); },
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

    private static ProviderSearchCandidate WithOfficialName(GameObservation match, string? scopedTitle = null)
    {
        var candidate = match.Candidate;
        var official = new OfficialProviderTitle(scopedTitle ?? match.Details.Title!, candidate.Identity,
            ProviderTitleKind.ResponseTitle, ProviderTitleSource.SearchTitle);
        return candidate with { OfficialTitles = [.. candidate.OfficialTitles ?? [], official] };
    }

    private static string? LexicalSlug(string title)
    {
        var normalized = TitleNormalizer.NormalizeApostropheOmissions(title);
        return normalized.Contains(' ') && normalized.Any(char.IsLetter) ? normalized.Replace(' ', '-') : null;
    }

    private async Task<JsonElement> ReadCompleteMatchingWindowAsync(string title, (string ClientId, string ClientSecret) credentials,
        string[]? exactNames, CancellationToken ct, string? slug = null)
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
        var plan = slug is not null ? $"where slug = \"{EscapeIgdb(slug)}\"; sort id asc;"
            : terms is null ? $"search \"{EscapeIgdb(title)}\";"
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
