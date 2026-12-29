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
        Func<GameObservation, bool>? canStopAtExact = null, CandidateRankingContext? context = null, bool allowEditionScope = false)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        // An explicit remaster supplies a narrower native lexical key than
        // the base name, which IGDB may index only on the original release.
        var editionSlug = context?.GameEdition == "remaster" ? LexicalSlug(title + " remastered") : null;
        var commercial = allowEditionScope && HasCommercialEdition(context);
        var scoped = commercial ? await TryReadCommercialWindowAsync(title, context!, deadline.Token).ConfigureAwait(false) : null;
        var exact = scoped ?? (editionSlug is null
            ? await ReadExactMatchingCandidatesAsync(title, deadline.Token).ConfigureAwait(false)
            : await ReadMatchingCandidatesAsync(title, exact: true, deadline.Token, editionSlug).ConfigureAwait(false));
        if (allowEditionScope && context is not null && canStopAtExact is not null &&
            (scoped.HasValue || context.GameEdition == "remake"))
        {
            var qualification = await QualifyScopedEditionAsync(title, context, exact, deadline.Token).ConfigureAwait(false);
            exact = qualification.Window;
            if (qualification.Match is { } winner && canStopAtExact(winner))
            {
                MatchingAttemptDiagnostics.Current?.Collection("igdb_scoped_edition", "closed_exact_edition");
                return new(exact, [winner], null);
            }
        }
        var first = GameCandidateAdapter.Project("igdb", exact, completeIgdbCollection: true);
        var relevant = context is null ? first : first.Where(row => !GameRivalScope.Incompatible(context, row.Candidate)).ToArray();
        if (canStopAtExact is not null && relevant is [var match] &&
            match.Candidate.Game is { Pc: true, Kind: not null } game &&
            (context is not null || game is { Edition: null, Kind: "Main Game" }) &&
            game.RelatedIdentities.All(id => first.Any(row => row.Candidate.Identity == id) ||
                id == game.VersionParent && context?.GameEdition is not null) &&
            !string.IsNullOrWhiteSpace(match.Image))
        {
            var primaryTitleMatches = GameTitleComparison.Equivalent(title, match.Details.Title!);
            var nativeEditionMatches = editionSlug is not null && GameRivalScope.Supports(context!, match.Candidate) &&
                GameTitleComparison.Equivalent(title, match.Candidate.Title);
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
            // An empty exact window and a failed terminal probe have used three
            // requests. The remaining three can qualify an observed spelling,
            // independently of the unclosed relevance search.
            if (first.Count == 0 && editionSlug is null && context is { GameEdition: null } &&
                canStopAtExact is not null && error.Data["IgdbObservedWindows"] is JsonElement[] observed)
            {
                var recovered = await TryObservedPunctuationAsync(title, observed, context, canStopAtExact,
                    deadline.Token).ConfigureAwait(false);
                if (recovered is not null) return recovered;
            }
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
        bool IsPrimary(GameObservation row) => GameTitleComparison.Equivalent(title, row.Details.Title!);
        if (context is { GameEdition: null } &&
            byIdentity.Values.Where(row => row.Candidate.Game is { Pc: true, Edition: null, Kind: "Main Game", VersionParent: null } &&
                IsPrimary(row)).ToArray() is [var main])
        {
            // Covered catalogue editions with distinct names cannot compete for
            // an unqualified base-game query which explicitly names their parent.
            foreach (var edition in byIdentity.Values.Where(row => row.Candidate.Game?.VersionParent == main.Candidate.Identity &&
                !IsPrimary(row)).ToArray())
                byIdentity.Remove(edition.Candidate.Identity);
        }
        var covered = byIdentity.Values.Select(row =>
        {
            var withName = WithOfficialName(row);
            if (IsPrimary(row) || context is not null && GameRivalScope.Supports(context, row.Candidate) &&
                withName.OfficialTitles!.Any(name => GameTitleComparison.AbbreviatedBundle(title, withName, name)))
                return row with { Candidate = withName };
            // A covered commercial edition can inherit its verified parent's
            // search spelling while keeping its own ID, scope and artwork.
            if (context?.GameEdition is not null && GameRivalScope.Supports(context, row.Candidate) &&
                row.Candidate.Game?.VersionParent is { } parent && byIdentity.TryGetValue(parent, out var owner) &&
                GameRivalScope.IsCommercialEditionOf(row.Candidate.Game, owner.Candidate.Game) &&
                IsPrimary(owner))
                return row with { Candidate = WithOfficialName(row, owner.Details.Title) };
            return row;
        }).ToArray();
        return new(exact, covered, null);
    }

    internal Task<JsonElement> ReadExactMatchingCandidatesAsync(string title, CancellationToken ct) =>
        ReadMatchingCandidatesAsync(title, exact: true, ct);

    private async Task<JsonElement> ReadMatchingCandidatesAsync(string title, bool exact, CancellationToken ct,
        string? slug = null, string? observedName = null, string[]? scopedNames = null)
    {
        if (exact && (string.IsNullOrWhiteSpace(title) || title.Length > 200 || title.Any(char.IsControl)))
            throw new ArgumentException("game_query_unsupported", nameof(title));
        var credentials = GetCreds() ?? throw new InvalidDataException("game_provider_unavailable");
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            credentials.ClientId + "\0" + credentials.ClientSecret)));
        var fetched = false;
        var cleaned = CleanQuery(title);
        var exactNames = scopedNames ?? (!exact ? null : observedName is null ? ExactNames(cleaned) :
            ExactNames(cleaned).Concat(ExactNames(observedName)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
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

    private async Task<IgdbExactFirstCollection?> TryObservedPunctuationAsync(string title, JsonElement[] observed,
        CandidateRankingContext context, Func<GameObservation, bool> canStopAtExact, CancellationToken ct)
    {
        var cleaned = CleanQuery(title);
        var rows = observed.SelectMany(window => GameCandidateAdapter.Project("igdb", window, completeIgdbCollection: true));
        var rivals = rows.Where(row => !GameRivalScope.Incompatible(context, row.Candidate) &&
            ExactIdentityPolicy.OfficialExact(cleaned, WithOfficialName(row))).ToArray();
        if (rivals.Select(row => row.Candidate.Identity).Distinct().Count() != 1 ||
            rivals.Select(row => row.Details.Title).Distinct().ToArray() is not [string spelling] ||
            !(spelling.Equals(cleaned + "?", StringComparison.OrdinalIgnoreCase) ||
              spelling.Equals(cleaned + "!", StringComparison.OrdinalIgnoreCase)))
            return null;
        var observedId = int.Parse(rivals[0].Candidate.Identity.Id, System.Globalization.CultureInfo.InvariantCulture);
        var observedRecords = observed.SelectMany(window => window.EnumerateArray())
            .Where(item => item.GetProperty("id").GetInt32() == observedId).ToArray();
        if (observedRecords.Skip(1).Any(item => !SameMatchingRecord(observedRecords[0], item)))
            return null;

        JsonElement window;
        try
        {
            window = await ReadMatchingCandidatesAsync(cleaned, exact: true, ct, observedName: spelling).ConfigureAwait(false);
        }
        catch (InvalidDataException error) when (error.Message == "game_search_coverage_unavailable")
        {
            return null;
        }
        var relevant = GameCandidateAdapter.Project("igdb", window, completeIgdbCollection: true)
            .Where(row => !GameRivalScope.Incompatible(context, row.Candidate)).ToArray();
        if (relevant is not [var match] || match.Candidate.Identity != rivals[0].Candidate.Identity ||
            match.Candidate.Game is not { Pc: true, Kind: "Main Game", Edition: null, RelatedIdentities.Count: 0 } ||
            !string.Equals(match.Details.Title, spelling, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(match.Image))
            return null;
        var matchedRecord = window.EnumerateArray().Single(item => item.GetProperty("id").GetInt32() == observedId);
        if (!SameMatchingRecord(observedRecords[0], matchedRecord)) return null;
        match = match with { Candidate = WithOfficialName(match) };
        if (!canStopAtExact(match)) return null;
        MatchingAttemptDiagnostics.Current?.Collection("igdb_observed_punctuation", "closed_exact_window");
        return new(window, [match], null);
    }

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
        string[]? exactNames, CancellationToken ct, string? slug = null, int[]? relatedIds = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        ct = deadline.Token;
        var token = await GetTokenAsync(ct, reportMatchingHttpFailure: true).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidDataException("game_provider_unavailable");
        var collected = new Dictionary<int, JsonElement>();
        var providerResults = 0;
        var offset = 0;
        var step = "initial_window";
        const int window = MatchingPageSize * MatchingMaximumPages + 1;
        var requests = 0;
        var sort = relatedIds is not null ? "related_ids" : slug is not null ? "slug" : exactNames is not null ? "exact" : "relevance";
        // Merge punctuation variants of a supplied apostrophe into one exact
        // window. A title without an apostrophe never generates invented spellings.
        var terms = exactNames?.Select(name =>
            $"name ~ \"{EscapeIgdb(name)}\" | alternative_names.name ~ \"{EscapeIgdb(name)}\"");
        var plan = relatedIds is not null ? $"where id = ({string.Join(',', relatedIds)}); sort id asc;"
            : slug is not null ? $"where slug = \"{EscapeIgdb(slug)}\"; sort id asc;"
            : terms is null ? $"search \"{EscapeIgdb(title)}\";"
            : $"where {string.Join(" | ", terms)}; sort id asc;";
        InvalidDataException Coverage(string reason)
        {
            MatchingAttemptDiagnostics.Current?.IgdbWindowFailure(sort, step, reason, offset, window, providerResults);
            var error = new InvalidDataException("game_search_coverage_unavailable");
            error.Data["ProviderResultCount"] = providerResults;
            error.Data["IgdbCoverageReason"] = reason;
            error.Data["IgdbOffset"] = offset;
            error.Data["IgdbLimit"] = window;
            error.Data["IgdbUniqueCount"] = collected.Count;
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
        async Task<JsonElement> Page(int offsetValue, int limit, string phase)
        {
            ct.ThrowIfCancellationRequested();
            offset = offsetValue; step = phase; requests++;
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
                var error = MatchingHttpFailure(response, phase);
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
            if (!collected.TryAdd(Identity(item), item)) throw Coverage("duplicate_identity");
        }
        if (relatedIds is not null)
        {
            // A finite ID set is exhaustive only if every requested ID and no
            // other ID was returned. No offset probe can add another owner.
            if (!collected.Keys.ToHashSet().SetEquals(relatedIds))
                throw Coverage("related_identity_not_covered");
            MatchingAttemptDiagnostics.Current?.Collection("igdb_related_ids", "complete", requests, requests);
            return first;
        }
        if (collected.Count > 0)
        {
            var terminal = await Page(collected.Count, window, "terminal_probe").ConfigureAwait(false);
            if (terminal.GetArrayLength() != 0)
            {
                var terminalIds = terminal.EnumerateArray().Select(Identity).ToArray();
                var distinct = terminalIds.Distinct().ToArray();
                MatchingAttemptDiagnostics.Current?.IgdbTerminalProbe(
                    sort, offset, window, distinct.Count(collected.ContainsKey), distinct.Count(id => !collected.ContainsKey(id)),
                    terminalIds.Length - distinct.Length);
                var error = Coverage("terminal_probe_nonempty");
                if (exactNames is null && slug is null && terminal.GetArrayLength() <= MatchingPageSize * MatchingMaximumPages)
                    error.Data["IgdbObservedWindows"] = new[] { first, terminal };
                throw error;
            }
            var recheck = await Page(0, window, "window_recheck").ConfigureAwait(false);
            // A relevance tie may change row order while leaving the entire
            // closed set and every record unchanged. Ordered filters keep their
            // stronger order check.
            var stable = exactNames is not null || slug is not null
                ? SameMatchingRecord(first, recheck)
                : recheck.GetArrayLength() == collected.Count &&
                    recheck.EnumerateArray().DistinctBy(Identity).Count() == collected.Count &&
                    recheck.EnumerateArray().All(item =>
                        collected.TryGetValue(Identity(item), out var prior) && SameMatchingRecord(prior, item));
            if (!stable) throw Coverage("window_changed");
        }
        ct.ThrowIfCancellationRequested();
        MatchingAttemptDiagnostics.Current?.Collection(exactNames is not null ? "igdb_exact_window" : "igdb_single_window", "complete", requests, requests);
        return first;
    }
}
