using System.Net;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Igdb;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;
using Feedarr.Api.Services.Tmdb;

namespace Feedarr.Api.Services.Posters;

internal enum IsolatedMatchingEngine { V2, V3 }

public sealed partial class PosterFetchService
{
    // Only the isolated composition may opt into this method. No setting, DI
    // registration, controller or automatic worker enables this entry point.
    internal bool IsolatedV3Allowed { get; init; }
    internal sealed record IsolatedMatchingResult(string Status, SearchIdentity? Identity = null, string? PosterFile = null,
        int DecisionRequests = 0, int ArtworkReads = 0);

    internal Task<IsolatedMatchingResult> FetchIsolatedMatchingAsync(long id, CancellationToken ct,
        IsolatedMatchingEngine engine = IsolatedMatchingEngine.V2) =>
        _matchingOrchestrator.FetchIsolatedAsync(this, id, engine, ct);

    private sealed class AttemptBudget(int limit)
    {
        internal int Limit { get; set; } = limit;
        internal int Used { get; private set; }
        internal int ArtworkReads { get; private set; }
        internal int ArtworkLimit { get; set; } = 3;
        internal Task<T> Read<T>(Func<Task<T>> read, int cost = 1)
        {
            if (cost > Limit - Used) throw new InvalidDataException("decision-budget-exhausted");
            Used += cost;
            return read();
        }

        // The existing budgets cap discovery and evidence calls. The selected
        // identity may use its mandatory detail and image operations once.
        internal Task<T> Artwork<T>(Func<Task<T>> read)
        {
            if (ArtworkReads >= ArtworkLimit) throw new InvalidDataException("artwork-budget-exhausted");
            ArtworkReads++;
            return read();
        }
    }

    private sealed record SelectedArtwork(SearchIdentity Identity, string? Path, TmdbClient.DetailsResult Details,
        AnimeEvidence? Anime = null, string? GameArtworkOwner = null);

    private async Task<PosterFetchResult> FetchV3PosterAsync(ReleaseForPoster snapshot, CancellationToken ct)
    {
        var result = await ExecuteV3Async(snapshot.Id, ct).ConfigureAwait(false);
        if (result.Status is "rss-fallback" or "rss-fallback-retained")
            return new(true, 200, new { ok = true, posterFile = result.PosterFile, rssFallback = true }, snapshot.SourceId)
                { PublicationCommitted = result.Status == "rss-fallback" };
        if (result.Status is "rss-confirmed" or "committed" or "already-committed" or "reused" or "reused-identity-repaired-poster")
        {
            var identity = result.Identity!;
            return new(true, 200, new
            {
                ok = true, posterFile = result.PosterFile, provider = identity.Provider, providerId = identity.Id,
                tmdbId = identity.Provider == "tmdb" ? int.Parse(identity.Id, CultureInfo.InvariantCulture) : (int?)null,
                reused = result.Status.StartsWith("reused", StringComparison.Ordinal)
            }, snapshot.SourceId) { PublicationCommitted = true };
        }

        ct.ThrowIfCancellationRequested();
        var status = result.Status switch
        {
            "stale" or "routing-or-protection-refused" => 409,
            "attempt-timeout" => 408,
            "collection-unavailable" or "material-unavailable" => 503,
            _ => 422
        };
        var diagnostic = MatchingAttemptDiagnostics.Current;
        if (result.Status != "stale")
            PosterAudit.UpdateAttemptFailure(_releases, snapshot.Id, null, null, null, null,
                $"v3:{diagnostic?.Stage ?? "routing"}:{result.Status}");
        return new(false, status, new { error = "matching_v3_abstained", reason = result.Status }, snapshot.SourceId)
        { Retryable = status is 408 or 503, FailureLogLevel = result.Status == "artwork-access-denied" ? LogLevel.Error :
            status is 408 or 503 ? LogLevel.Warning : LogLevel.Information };
    }

    internal async Task<IsolatedMatchingResult> ExecuteV3Async(long id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var diagnosticScope = MatchingAttemptDiagnostics.Current is null ? MatchingAttemptDiagnostics.Begin(id) : null;
        var diagnostics = MatchingAttemptDiagnostics.Current!;
        diagnostics.SetEngine(IsolatedMatchingEngine.V3);
        diagnostics.SetStrategy("v3");
        var stage = "routing";
        var attempt = CaptureV3Publication(id);
        if (attempt?.Context is not { } context || context.Queries.Count == 0)
        {
            diagnostics.SetOutcome(stage, "routing-or-protection-refused");
            return new("routing-or-protection-refused");
        }
        if (context.Queries.Any(query => query.Title.Length is 0 or > 200 || query.Title.Any(char.IsControl)) ||
            Regex.IsMatch(attempt.Title.Raw, @"(?i)(https?://|www\.|@|(?:api[_-]?key|token|passkey|password)\s*[=:]|bearer\s+\S+)"))
        {
            diagnostics.SetOutcome(stage, "query-unsupported");
            return new("query-unsupported");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        var token = deadline.Token;
        var budget = new AttemptBudget(context.ExpectedMediaType switch
        {
            SearchMediaType.Movie => VideoSearchCollector.MaximumPages,
            SearchMediaType.Series => TelevisionCandidates.NormalLogicalRequestLimit,
            SearchMediaType.Game => IgdbClient.ScopedGameCollectionLimit(context) *
                context.Queries.Select(q => q.Title).Distinct(StringComparer.Ordinal).Count(),
            SearchMediaType.Anime => JikanCandidateAdapter.LogicalRequestLimit,
            SearchMediaType.Audio => 3,
            _ => 2
        });

        IsolatedMatchingResult Result(string status, SearchIdentity? identity = null, string? file = null)
        {
            diagnostics.SetOutcome(stage, status);
            _logger.LogInformation("Matching V3 releaseId={ReleaseId} stage={Stage} result={Result} identity={Identity} decisionOperations={DecisionOperations} artworkReads={ArtworkReads} coverage={Coverage}",
                id, stage, status, identity, budget.Used, budget.ArtworkReads, diagnostics.Coverage);
            return new(status, identity, file, budget.Used, budget.ArtworkReads);
        }

        QualifiedV3Publication? rssDecision = null;
        string? rssPoster = null;
        var independentlyQualifyMovie = false;
        async Task<IsolatedMatchingResult> Finish(string reason)
        {
            var previous = attempt.CopySnapshot();
            if (!token.IsCancellationRequested && previous.PosterSize == "rss-unconfirmed" &&
                previous.PosterFile is { } existing &&
                await VerifyV3ReceiptPosterAsync(existing, previous.PosterHash, token).ConfigureAwait(false))
            {
                try { _releases.ValidateV3Publication(previous); }
                catch (ReleaseRepository.StaleMatchException) { return Result("stale"); }
                diagnostics.Collection("rss-artwork-retained", reason);
                return Result("rss-fallback-retained", file: existing);
            }
            if (rssDecision is null || token.IsCancellationRequested)
                return Result(reason);
            var priorStage = stage;
            stage = "rss-artwork";
            try
            {
                var fallback = await PublishV3Async(attempt, rssDecision, async (identity, cancellation) =>
                {
                    var path = rssPoster;
                    budget.ArtworkLimit = Math.Max(budget.ArtworkLimit, budget.ArtworkReads + (string.IsNullOrWhiteSpace(path) ? 2 : 1));
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        var preferred = await budget.Artwork(() => RunTmdbAsync(t => _tmdb.GetPreferredPosterAsync(
                            int.Parse(identity.Id, CultureInfo.InvariantCulture),
                            identity.MediaType == SearchMediaType.Series ? "series" : "movie", t, verifyIdentity: true), cancellation)).ConfigureAwait(false);
                        path = preferred.Path;
                    }
                    if (string.IsNullOrWhiteSpace(path)) return null;
                    var bytes = await budget.Artwork(() => RunTmdbAsync(t => _tmdb.DownloadPosterW500Async(path, t), cancellation)).ConfigureAwait(false);
                    return bytes is { Length: > 0 }
                        ? new(identity, new(null, null, null, null, null, null, null, null, null, null, null), path, bytes)
                        : null;
                }, token, rssArtworkOnly: true).ConfigureAwait(false);
                if (fallback.Status is "rss-fallback" or "stale") return Result(fallback.Status, file: fallback.PosterFile);
                diagnostics.Response("tmdb", "rss-artwork-unavailable");
            }
            catch (Exception e) when (e is HttpRequestException or InvalidDataException or JsonException)
            {
                diagnostics.Response("tmdb", "rss-artwork-unavailable");
            }
            stage = priorStage;
            return Result(reason);
        }

        try
        {
            stage = "reuse";
            var reuse = await TryReuseV3Async(attempt, token).ConfigureAwait(false);
            if (reuse.Status == "reused") return Result(reuse.Status, reuse.Identity, reuse.PosterFile);
            if (reuse.Repair is { } repair)
            {
                var savedGame = repair.Identity.Provider is "igdb" or "rawg" &&
                    repair.Donor is { PosterPath: { Length: > 0 } path } donor
                    ? new SelectedArtwork(repair.Identity, path, donor.Details) : null;
                if (repair.Identity.Provider is not ("tmdb" or "tvmaze") && savedGame is null)
                    return Result(reuse.Status, repair.Identity);
                stage = "publication";
                var fixedPoster = await PublishV3Async(attempt, repair,
                    (identity, cancellation) => MaterializeIsolatedV3Async(identity, savedGame, budget, cancellation, verifiedLinks: repair.ExternalIds), token).ConfigureAwait(false);
                return Result(fixedPoster.Status == "committed" ? "reused-identity-repaired-poster" : fixedPoster.Status,
                    repair.Identity, fixedPoster.PosterFile);
            }
            if (reuse.Status != "no-qualified-donor") return Result(reuse.Status);

            stage = "rss";
            try
            {
                var rss = await ReadV3RssAsync(attempt, context, budget, token).ConfigureAwait(false);
                rssDecision = rss.Decision;
                rssPoster = rss.Poster;
                independentlyQualifyMovie = rss.DiscordantMovie;
                if (independentlyQualifyMovie)
                    context = context with { RssEvidence = null };
                if (rss.Confirmed && rssDecision is not null)
                {
                    var direct = await PublishV3Async(attempt, rssDecision,
                        (identity, cancellation) => MaterializeIsolatedV3Async(identity, null, budget, cancellation, verifiedLinks: rssDecision.ExternalIds), token).ConfigureAwait(false);
                    if (direct.Status is "committed" or "already-committed" or "stale")
                        return Result(direct.Status == "committed" ? "rss-confirmed" : direct.Status, rssDecision.Identity, direct.PosterFile);
                    // Searching for another work cannot supply artwork for an already qualified identity.
                    if (direct.Status == "material-unavailable" && string.IsNullOrWhiteSpace(rssPoster))
                    {
                        stage = "publication";
                        return Result(direct.Status, rssDecision.Identity);
                    }
                }
            }
            catch (Exception e) when (e is HttpRequestException or InvalidDataException or JsonException)
            {
                diagnostics.Response("tmdb", "rss-provider-unavailable");
            }

            // The chosen classical identity retains its normal artwork allowance.
            budget.ArtworkLimit = Math.Max(budget.ArtworkLimit, budget.ArtworkReads + 3);
            var title = attempt.Title;
            var reads = new Dictionary<EnrichmentRead, JsonElement?>();
            async Task<JsonElement?> Read(EnrichmentRead operation, CancellationToken cancellation)
            {
                if (reads.TryGetValue(operation, out var captured)) return captured;
                var value = await budget.Read(() => operation.Provider switch
                {
                    "tmdb" => RunTmdbAsync(t => _tmdb.GetTelevisionEvidenceAsync(operation.Path, t), cancellation),
                    "tvmaze" => RunTvMazeAsync(t => _tvmaze.GetMatchingEvidenceAsync(operation.Path, t), cancellation),
                    _ => throw new InvalidDataException("unsupported-evidence-provider")
                }).ConfigureAwait(false);
                diagnostics.Response(operation.Provider, value.HasValue ? "evidence_read" : "evidence_unavailable");
                reads.Add(operation, value);
                return value;
            }

            stage = "collection";
            IsolatedPool pool;
            try { pool = await CollectIsolatedV3Async(attempt, title, context, budget, reads, Read, token).ConfigureAwait(false); }
            catch (InvalidDataException e) when (e.Message != "decision-budget-exhausted")
            {
                return await Finish(e.Data["IgdbCoverageReason"] as string ??
                    e.Data["RawgFailureReason"] as string ??
                    (e.Message.StartsWith("tv_", StringComparison.Ordinal) ||
                     e.Message.StartsWith("tvmaze_", StringComparison.Ordinal)
                        ? e.Message
                        : "collection-invalid-or-incomplete")).ConfigureAwait(false);
            }
            catch (HttpRequestException) { return await Finish("collection-unavailable").ConfigureAwait(false); }
            catch (JsonException) { return await Finish("collection-invalid-or-incomplete").ConfigureAwait(false); }
            if (pool.Failure is not null) return await Finish(pool.Failure).ConfigureAwait(false);
            diagnostics.Collection(context.ExpectedMediaType.ToString(),
                pool.IndependentlyCorroborated ? "independently-corroborated-partial-window" : "complete", budget.Used);
            stage = "decision";
            if (independentlyQualifyMovie && context.Queries[0] is { Year: { } claimedYear } movieQuery &&
                pool.Rows.Where(row => row.Year == claimedYear && ExactIdentityPolicy.OfficialExact(movieQuery.Title, row))
                    .Select(row => row.Identity).Distinct().Take(2).Count() == 1)
                context = context with { ConfirmedYear = claimedYear };
            var (decision, reason) = pool.Admission is { } admitted ? (admitted, admitted.Reason) :
                await QualifiedV3Publication.AdjudicateAsync(attempt, pool.Rows, true, budget.Used,
                    reads, context.ExpectedMediaType == SearchMediaType.Movie ? null : Read, token, pool.Premieres, pool.Histories, context).ConfigureAwait(false);
            if (decision is not null && independentlyQualifyMovie &&
                (context.Queries[0] is not { YearEvidence: CandidateYearEvidence.Parsed, Year: { } workYear } query ||
                 !pool.Rows.Any(row => row.Identity == decision.Identity && row.Year == workYear &&
                    ExactIdentityPolicy.OfficialExact(query.Title, row))))
                return await Finish("rss-discordant-identity-unresolved").ConfigureAwait(false);
            if (decision is null) return await Finish(reason).ConfigureAwait(false);
            var observedArtwork = pool.Artwork.Where(a => a.Identity == decision.Identity).Distinct().ToArray();
            if (observedArtwork.Length > 1) return await Finish("conflicting-artwork-observations").ConfigureAwait(false);
            if (context.ExpectedMediaType is SearchMediaType.Movie or SearchMediaType.Series)
                diagnostics.Collection("video-admission", decision.Reason);
            stage = "publication";
            var omitTvdb = pool.Rows.Any(row => row.Identity == decision.Identity && row.Television?.OmitTvdb == true);
            var published = await PublishV3Async(attempt, decision, async (identity, cancellation) =>
            {
                var material = await MaterializeIsolatedV3Async(identity, observedArtwork.SingleOrDefault(), budget, cancellation, !omitTvdb, decision.ExternalIds).ConfigureAwait(false);
                return omitTvdb && material?.Details.ExternalIds is { } links
                    ? material with { Details = material.Details with { ExternalIds = links with { Tvdb = null } } }
                    : material;
            }, token).ConfigureAwait(false);
            return published.Status == "material-unavailable"
                ? await Finish(published.Status).ConfigureAwait(false)
                : Result(published.Status, decision.Identity, published.PosterFile);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Result("attempt-timeout"); }
        catch (OperationCanceledException)
        {
            diagnostics.SetOutcome(stage, "cancelled");
            PosterAudit.UpdateAttemptFailure(_releases, id, null, null, null, null, $"v3:{stage}:cancellation:cancelled");
            throw;
        }
        catch (HttpRequestException error) when (stage == "publication" &&
            error.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return await Finish("artwork-access-denied").ConfigureAwait(false);
        }
        catch (InvalidDataException error) when (error.Message is "decision-budget-exhausted" or "artwork-budget-exhausted" or "conflicting-provider-records")
        {
            return await Finish(error.Message).ConfigureAwait(false);
        }
    }

    private async Task<(QualifiedV3Publication? Decision, string? Poster, bool Confirmed, bool DiscordantMovie)> ReadV3RssAsync(
        V3PublicationAttempt attempt, CandidateRankingContext context, AttemptBudget budget, CancellationToken ct)
    {
        if (!_tmdb.MatchingConfigured || context.ExpectedMediaType is not (SearchMediaType.Movie or SearchMediaType.Series) ||
            context.RssEvidence is not { ConflictingClaims: false } claims) return default;
        var tv = context.ExpectedMediaType == SearchMediaType.Series;
        var type = tv ? "tv" : "movie";
        var id = claims.TmdbId;
        if (id is not > 0)
        {
            var provider = claims.ImdbId is not null ? "imdb" : "tvdb";
            var external = claims.ImdbId ?? (tv ? claims.TvdbId?.ToString(CultureInfo.InvariantCulture) : null);
            if (external is null) return default;
            id = await budget.Read(() => RunTmdbAsync(t => _tmdb.ResolveRssExternalIdAsync(provider, external, type, t), ct)).ConfigureAwait(false);
        }
        if (id is not > 0) return default;
        var raw = await budget.Read(() => RunTmdbAsync(t => tv
            ? _tmdb.GetTelevisionEvidenceAsync($"tv/{id}?append_to_response=external_ids,alternative_titles", t)
            : _tmdb.GetRssMovieEvidenceAsync(id.Value, t), ct)).ConfigureAwait(false);
        var diagnostics = MatchingAttemptDiagnostics.Current;
        if (raw is not { ValueKind: JsonValueKind.Object } record || TelevisionCandidates.Number(record, "id") != id ||
            (record.TryGetProperty("media_type", out var media) && (media.ValueKind != JsonValueKind.String || media.GetString() != type)))
        {
            diagnostics?.Response("tmdb", "rss-record-missing-or-invalid");
            return default;
        }
        record.TryGetProperty("external_ids", out var externalIds);
        var links = CorroboratedVideoIds.FromExternal(externalIds, tmdb: true);
        if (links.Conflict || claims.ImdbId is not null && links.Imdb != claims.ImdbId ||
            claims.TvdbId is > 0 && links.Tvdb != claims.TvdbId)
        {
            diagnostics?.Response("tmdb", "rss-claims-conflicting-or-unverified");
            return default;
        }
        var identity = new SearchIdentity("tmdb", context.ExpectedMediaType, id.Value.ToString(CultureInfo.InvariantCulture));
        var title = TelevisionCandidates.Text(record, tv ? "name" : "title");
        var original = TelevisionCandidates.Text(record, tv ? "original_name" : "original_title");
        if (string.IsNullOrWhiteSpace(title)) return default;
        var date = TelevisionCandidates.Text(record, tv ? "first_air_date" : "release_date");
        int? year = DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var releaseDate)
            ? releaseDate.Year : null;
        var titles = new[] { title, original }.OfType<string>()
            .Select(t => new OfficialProviderTitle(RssTitle(t), identity, ProviderTitleKind.Original,
                ProviderTitleSource.SearchOriginalTitle)).ToList();
        if (record.TryGetProperty("alternative_titles", out var alternatives) &&
            alternatives.ValueKind == JsonValueKind.Object)
            AddAliases(alternatives);
        var candidate = new ProviderSearchCandidate(identity, title, year, OfficialTitles: titles);
        var query = context.Queries[0];
        var officialTitle = ExactIdentityPolicy.OfficialExact(RssTitle(query.Title), candidate);
        if (!officialTitle && !tv && year.HasValue && query.Year == year && query.YearEvidence == CandidateYearEvidence.Parsed)
        {
            var queryName = TitleNormalizer.NormalizeTitleStrict(query.Title);
            var officialName = TitleNormalizer.NormalizeTitleStrict(title);
            if (context.Category == UnifiedCategory.Spectacle && queryName.Contains(' ') &&
                title.Split(" - ", 2, StringSplitOptions.None) is [var main, _] &&
                TitleNormalizer.NormalizeTitleStrict(main) == queryName)
                officialTitle = true;
            else if (queryName.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var first, var second, ..] &&
                officialName.StartsWith(first + " " + second + " ", StringComparison.Ordinal))
            {
                try
                {
                    var aliases = await budget.Read(() => RunTmdbAsync(t => _tmdb.GetMovieMatchingTitlesAsync(identity.Id, t), ct)).ConfigureAwait(false);
                    if (aliases is { ValueKind: JsonValueKind.Object } owned && TelevisionCandidates.Number(owned, "id") == id)
                    {
                        AddAliases(owned);
                        officialTitle = ExactIdentityPolicy.OfficialExact(RssTitle(query.Title), candidate);
                    }
                }
                catch (Exception e) when (e is HttpRequestException or JsonException or InvalidDataException)
                {
                    diagnostics?.Response("tmdb", "rss-aliases-unavailable");
                }
            }
        }

        void AddAliases(JsonElement owned)
        {
            if ((!owned.TryGetProperty("results", out var list) && !owned.TryGetProperty("titles", out list)) ||
                list.ValueKind != JsonValueKind.Array) return;
            foreach (var alias in list.EnumerateArray())
                if (TelevisionCandidates.Text(alias, "title") is { Length: > 0 } name)
                    titles.Add(new(RssTitle(name), identity, ProviderTitleKind.Alternative,
                        ProviderTitleSource.AlternativeTitlesEndpoint));
        }

        var confirmed = officialTitle &&
            (query.YearEvidence != CandidateYearEvidence.Parsed || year == query.Year) &&
            (query.YearEvidence != CandidateYearEvidence.Hypothesis || year is null || Math.Abs(year.Value - query.Year!.Value) <= 1) &&
            context.AirDate is null && (context.Season is not > 0 ||
                TelevisionCandidates.Number(record, "number_of_seasons") is { } count && count >= context.Season) &&
            attempt.Title.Read(context.Category).Parsed.Edition is null;
        diagnostics?.Response("tmdb", confirmed ? "rss-identity-coherent" : "rss-identity-unconfirmed");
        var discordantMovie = !tv && !officialTitle && year.HasValue && query.Year == year &&
            query.YearEvidence == CandidateYearEvidence.Parsed;
        return (QualifiedV3Publication.FromRss(attempt, identity, links, confirmed), TelevisionCandidates.Text(record, "poster_path"),
            confirmed, discordantMovie);

        static string RssTitle(string value) => Regex.Replace(
            value.Normalize(NormalizationForm.FormKC).Replace("&", " and ", StringComparison.Ordinal),
            @"(?<!\p{L})(?:\p{L}[ .]){2,}\p{L}(?!\p{L})",
            m => m.Value.Replace(".", "").Replace(" ", ""));
    }

    private sealed record IsolatedPool(ProviderSearchCandidate[] Rows, SelectedArtwork[] Artwork, string? Failure = null,
        IReadOnlyList<ExactPremiereEvidence>? Premieres = null, IReadOnlyList<MovieHistoryObservation>? Histories = null,
        QualifiedV3Publication? Admission = null, bool IndependentlyCorroborated = false);

    private async Task<IsolatedPool> CollectIsolatedV3Async(V3PublicationAttempt attempt, TitleInterpretation title,
        CandidateRankingContext context, AttemptBudget budget, IReadOnlyDictionary<EnrichmentRead, JsonElement?> reads,
        Func<EnrichmentRead, CancellationToken, Task<JsonElement?>> read, CancellationToken ct)
    {
        IsolatedPool Failed(string reason) => new([], [], reason);
        switch (context.ExpectedMediaType)
        {
            case SearchMediaType.Movie:
            {
                var response = await MovieEvidenceCollector.CollectAsync(title, context, _tmdb.VideoMatchingLanguages,
                    (q, locale, page, year, t) => budget.Read(() => RunTmdbAsync(
                        inner => _tmdb.SearchVideoMatchingPageAsync(q, locale, page, "movie", inner, year), t)),
                    (id, t) => budget.Read(() => RunTmdbAsync(inner => _tmdb.GetMoviePriorityEvidenceAsync(id, inner), t)),
                    ct, (id, t) => budget.Read(() => RunTmdbAsync(inner => _tmdb.GetMovieMatchingTitlesAsync(id, inner), t))).ConfigureAwait(false);
                if (response.Failure == "not_evaluable_search_budget" &&
                    context.RssEvidence is { TmdbId: > 0, TvdbId: null, ConflictingClaims: false } rss &&
                    CorroboratedVideoIds.IsImdb(rss.ImdbId) && context.Queries is [var query] &&
                    query.YearEvidence == CandidateYearEvidence.Parsed &&
                    ExactIdentityPolicy.SingleWorkYear(title.Read(context.Category).Temporal) is { } year && query.Year == year &&
                    title.Read(context.Category).Parsed.Edition is null)
                {
                    var observed = TmdbShadowCandidateAdapter.Project(response.Search.BudgetObservations);
                    var tmdbId = rss.TmdbId.Value.ToString(CultureInfo.InvariantCulture);
                    if (observed.Any(row => ExactIdentityPolicy.OfficialExact(query.Title, row) &&
                        (row.Identity.Id == tmdbId ? row.Year.HasValue && row.Year != year :
                            !row.Year.HasValue || row.Year == year)))
                        return Failed("not_evaluable_search_budget");
                    var details = await budget.Read(() => RunTmdbAsync(t => _tmdb.GetMoviePublicationDetailsAsync(rss.TmdbId.Value, t), ct)).ConfigureAwait(false);
                    if (details is not null && details.ExternalIds?.Imdb == rss.ImdbId &&
                        DateOnly.TryParseExact(details.ReleaseDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var releaseDate) &&
                        releaseDate.Year == year)
                    {
                        var id = new SearchIdentity("tmdb", SearchMediaType.Movie, rss.TmdbId.Value.ToString(CultureInfo.InvariantCulture));
                        var row = new ProviderSearchCandidate(id, details.Title ?? "", year,
                            KnownExternalIdentities: [new("imdb", SearchMediaType.Movie, rss.ImdbId!)],
                            OfficialTitles: new[] { details.Title, details.OriginalTitle }.OfType<string>()
                                .Select(t => new OfficialProviderTitle(t, id, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)).ToArray());
                        if (ExactIdentityPolicy.OfficialExact(query.Title, row)) return new([row], []);
                    }
                }
                return response.Failure is { } failure ? Failed(failure) : new(response.Candidates, [], Histories: response.Histories);
            }
            case SearchMediaType.Series:
            {
                var tvmaze = IsTvmazeEnabled();
                if (!_tmdb.MatchingConfigured && !tvmaze) return Failed("not_evaluable_no_tv_provider");
                var broadcastFallback = context.Queries is [{ Year: not null }, { Origin: SearchCandidateOrigin.BroadcastSuffixHypothesis }];
                var progressive = broadcastFallback || context.Queries is [_, { Origin: SearchCandidateOrigin.DatedTitleFallback }];
                var first = progressive ? context with { Queries = [context.Queries[0]] } : context;
                Task<VideoSearchCollection> Search(CandidateRankingContext queryContext, int pages) =>
                    MovieYearSearchCollector.CollectAsync(queryContext, _tmdb.VideoMatchingLanguages,
                        (q, locale, page, year, t) => budget.Read(() => RunTmdbAsync(inner =>
                            _tmdb.SearchVideoMatchingPageAsync(q, locale, page, "tv", inner, year), t)), ct,
                        maximumPageBudget: pages, reconcileLocaleDrift: true);
                var search = _tmdb.MatchingConfigured ? await Search(first, VideoSearchCollector.ExtendedPages).ConfigureAwait(false) : null;
                async Task<IsolatedPool> Enrich(CandidateRankingContext queryContext, IReadOnlyList<TmdbClient.ObservedSearchResult> observed)
                {
                    var premieres = new List<ExactPremiereEvidence>();
                    var rows = await TelevisionCandidates.EnrichAsync(queryContext.Queries, context.Category, title.Raw,
                        TmdbShadowCandidateAdapter.Project(observed, queryContext),
                        (provider, path, t) => read(new(provider, path), t), tvmaze, ct, rankingContext: queryContext,
                        configureRequestLimit: limit => budget.Limit = limit, interpretation: title, onPremiere: premieres.Add).ConfigureAwait(false);
                    return new(rows, [], Premieres: premieres);
                }

                var datedQueries = first.Queries.Where(q => q.Year is >= 1801 and <= 2099 &&
                    q.Origin is SearchCandidateOrigin.Primary or SearchCandidateOrigin.AmbiguousTrailingNumber).Distinct().ToArray();
                var calendarAmbiguity = title.Read(context.Category).Temporal.Any(occurrence =>
                    occurrence.Uncertainty.HasFlag(TemporalUncertainty.CompetingInterpretations) &&
                    occurrence.Interpretations.Any(reading => reading.Role == TemporalRole.UnqualifiedDate));
                var datedQuery = datedQueries.Length == 1 && context.AirDate is null && !calendarAmbiguity ? datedQueries[0] : null;
                async Task<IsolatedPool?> AdmitProgramme(IReadOnlyList<TmdbClient.ObservedSearchResult> observed,
                    SearchCandidate query, bool conflictingCatalogue, bool partialCoverage = false)
                {
                    var rows = TmdbShadowCandidateAdapter.Project(observed, first);
                    if (rows.Length == 0) return null;
                    var nearby = rows.Where(row => ExactIdentityPolicy.OfficialExact(query.Title, row) &&
                        row.Year is { } year && Math.Abs(year - query.Year!.Value) <= new CandidateRankingPolicy().ParsedYearTolerance).ToArray();
                    var exact = nearby.Where(row => row.Year == query.Year).ToArray();
                    var eligible = exact.Length == 0 ? nearby : exact;
                    if (eligible.Select(row => row.Identity).Distinct().ToArray() is not [var id] ||
                        conflictingCatalogue && (id.Provider != "tmdb" ||
                            context.RssEvidence?.TmdbId?.ToString(CultureInfo.InvariantCulture) != id.Id)) return null;

                    if (partialCoverage && (!tvmaze || exact.Length == 0 || context.Season is not > 0 ||
                        rows.Any(row => row.Identity != id && ExactIdentityPolicy.OfficialExact(query.Title, row) &&
                            (row.Year is not { } premiere || Math.Abs(premiere - query.Year!.Value) <= new CandidateRankingPolicy().ParsedYearTolerance))))
                        return null;
                    var premieres = new List<ExactPremiereEvidence>();
                    var programme = await TelevisionCandidates.EnrichAsync([query], context.Category, title.Raw, eligible,
                        (provider, path, token) => read(new(provider, path), token), tvmaze: partialCoverage, ct,
                        rankingContext: first with { Queries = [query] }, interpretation: title, programmeScopeOnly: true,
                        onPremiere: partialCoverage ? premieres.Add : null).ConfigureAwait(false);
                    if (partialCoverage && (!premieres.Any(premiere => premiere.Identity == id && premiere.Year == query.Year) ||
                        !programme.Any(row => row.Identity == id && row.Television?.SeasonExists == true) ||
                        programme.Any(row => row.Identity != id && ExactIdentityPolicy.OfficialExact(query.Title, row) &&
                            (row.Year is not { } year || Math.Abs(year - query.Year!.Value) <= new CandidateRankingPolicy().ParsedYearTolerance))))
                        return null;
                    if (context.RssEvidence?.ImdbId is { } claimedImdb && !programme.Any(row =>
                        (row.KnownExternalIdentities ?? []).Any(link => link.Provider == "imdb" && link.Id == claimedImdb)))
                        return null;
                    if (conflictingCatalogue || !partialCoverage && context.RssEvidence?.TvdbId is null)
                        programme = programme.Select(row => row with
                        {
                            KnownExternalIdentities = row.KnownExternalIdentities?.Where(link => link.Provider != "tvdb").ToArray(),
                            Television = row.Television is { } scope ? scope with { OmitTvdb = true } : null,
                        }).ToArray();
                    rows = rows.Where(row => row.Identity != id).Concat(programme).ToArray();
                    var admission = await QualifiedV3Publication.EvaluateAsync(attempt, rows, true, ct, premieres).ConfigureAwait(false);
                    if (admission?.Identity != id || admission.Reason is not
                        ("qualified-exact-year-discriminates" or "qualified-near-year-exact-identity" or "qualified-parent-programme")) return null;
                    return new(rows, [], Admission: admission, IndependentlyCorroborated: partialCoverage);
                }

                Task<VideoSearchCollection> Dated(SearchCandidate query, int[] years, int pages) =>
                    VideoSearchCollector.CollectYearsAsync([query.Title], _tmdb.VideoMatchingLanguages, years,
                        (q, locale, page, year, token) => budget.Read(() => RunTmdbAsync(inner =>
                            _tmdb.SearchVideoMatchingPageAsync(q, locale, page, "tv", inner, year), token)), ct,
                        maximumPageBudget: pages, reconcileLocaleDrift: true);
                if (search is { Complete: false } failedSearch)
                {
                    if (datedQuery is null || failedSearch.FailureReason is not
                        ("not_evaluable_search_budget" or "not_evaluable_duplicate_page_identity" or "not_evaluable_provider_changed_during_pagination"))
                        return Failed(failedSearch.FailureReason!);
                    var remaining = Math.Min(VideoSearchCollector.ExtendedPages - failedSearch.Counters.SearchRequests,
                        budget.Limit - budget.Used);
                    if (remaining < _tmdb.VideoMatchingLanguages.Count()) return Failed(failedSearch.FailureReason!);
                    var year = datedQuery.Year!.Value;
                    var dated = await Dated(datedQuery, [year], remaining).ConfigureAwait(false);
                    if (!dated.Complete)
                    {
                        if (dated.FailureReason != "not_evaluable_search_budget") return Failed(dated.FailureReason!);
                        try
                        {
                            var partial = dated.BudgetObservations.Concat(failedSearch.BudgetObservations).ToArray();
                            return await AdmitProgramme(partial, datedQuery, false, partialCoverage: true).ConfigureAwait(false)
                                ?? Failed(dated.FailureReason);
                        }
                        catch (InvalidDataException e) when (e.Message != "decision-budget-exhausted")
                        {
                            return Failed(dated.FailureReason);
                        }
                    }
                    var observed = dated.Observed.ToArray();
                    if (!TmdbShadowCandidateAdapter.Project(observed).Any(row => row.Year == year &&
                        ExactIdentityPolicy.OfficialExact(datedQuery.Title, row)))
                    {
                        remaining -= dated.Counters.SearchRequests;
                        if (remaining < 2 * _tmdb.VideoMatchingLanguages.Count()) return Failed(failedSearch.FailureReason!);
                        var adjacent = await Dated(datedQuery, [year - 1, year + 1], remaining).ConfigureAwait(false);
                        if (!adjacent.Complete) return Failed(adjacent.FailureReason!);
                        observed = observed.Concat(adjacent.Observed).ToArray();
                    }
                    var exact = observed.Concat(failedSearch.BudgetObservations.Where(row =>
                        row.Result.Year is null || Math.Abs(row.Result.Year.Value - year) <= 1)).ToArray();
                    return await AdmitProgramme(exact, datedQuery, false).ConfigureAwait(false) ?? Failed(failedSearch.FailureReason!);
                }

                if (search is { Complete: true } && context is { Season: > 0, AirDate: null } &&
                    context.RssEvidence is not ({ TmdbId: not null } or { TvdbId: not null } or
                        { ImdbId: not null } or { ConflictingClaims: true }))
                {
                    var primaryRows = TmdbShadowCandidateAdapter.Project(search.Observed, first);
                    var programme = first.Queries[0];
                    if (programme.Year is { } premiere &&
                        !primaryRows.Any(row => ExactIdentityPolicy.OfficialExact(programme.Title, row)) &&
                        primaryRows.Select(row => row.Identity).Distinct().ToArray() is [var translatedId] &&
                        primaryRows.All(row => row.Year == premiere) && budget.Limit - budget.Used >= 2)
                    {
                        try
                        {
                            var response = await read(new("tmdb", $"tv/{translatedId.Id}/translations"), ct).ConfigureAwait(false);
                            if (response is { ValueKind: JsonValueKind.Object } record &&
                                TelevisionCandidates.Number(record, "id")?.ToString(CultureInfo.InvariantCulture) == translatedId.Id &&
                                record.TryGetProperty("translations", out var translations) && translations.ValueKind == JsonValueKind.Array)
                            {
                                var titles = translations.EnumerateArray().Where(row => row.ValueKind == JsonValueKind.Object && row.TryGetProperty("data", out _))
                                    .Select(row => TelevisionCandidates.Text(row.GetProperty("data"), "name")).OfType<string>()
                                    .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase)
                                    .Select(name => new OfficialProviderTitle(name, translatedId, ProviderTitleKind.Alternative,
                                        ProviderTitleSource.AlternativeTitlesEndpoint)).ToArray();
                                primaryRows = primaryRows.Select(row => row with
                                { OfficialTitles = (row.OfficialTitles ?? []).Concat(titles).ToArray() }).ToArray();
                            }
                        }
                        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidDataException)
                        {
                            // Translation is supplementary to the existing search and detail evidence.
                        }
                    }
                    if (ExactIdentityPolicy.PreferredProgrammeIdentity(programme, primaryRows,
                        title.Read(context.Category).Parsed.AlternateTitle) is { } parent &&
                        budget.Used < budget.Limit)
                    {
                        try
                        {
                            var scoped = await TelevisionCandidates.EnrichAsync([first.Queries[0]], context.Category, title.Raw,
                                primaryRows.Where(row => row.Identity == parent).ToArray(),
                                (provider, path, cancellation) => read(new(provider, path), cancellation),
                                tvmaze: false, ct, rankingContext: first, interpretation: title, programmeScopeOnly: true).ConfigureAwait(false);
                            var rows = primaryRows.Where(row => row.Identity != parent).Concat(scoped).ToArray();
                            var admission = await QualifiedV3Publication.EvaluateAsync(attempt, rows, true, ct).ConfigureAwait(false);
                            if (admission?.Identity == parent && admission.Reason is "qualified-parent-programme" or "qualified-exact-year-discriminates")
                                return new(rows, [], Admission: admission);
                        }
                        catch (InvalidDataException e) when (e.Message != "decision-budget-exhausted")
                        {
                            // Failed programme proof can still be resolved by the full catalogue path.
                        }
                    }
                }

                if (search is { Complete: true } && context.Season is null && context.Episode is null &&
                    context.AirDate is null && (broadcastFallback || context.RssEvidence is not
                        ({ TmdbId: not null } or { ImdbId: not null } or { TvdbId: not null } or { ConflictingClaims: true })))
                {
                    var primaryRows = TmdbShadowCandidateAdapter.Project(search.Observed, first);
                    var exact = ExactIdentityPolicy.Evaluate(title, first, primaryRows, true, new(ContextualVideoDecision: true));
                    if (exact.DirectVideo)
                    {
                        var admission = await QualifiedV3Publication.EvaluateAsync(attempt, primaryRows, true, ct).ConfigureAwait(false);
                        if (admission is not null) return new(primaryRows, [], Admission: admission);
                    }
                }
                if (search is { Complete: true } && datedQuery is not null && context.Season.HasValue &&
                    context.RssEvidence is not ({ TvdbId: not null } or { ConflictingClaims: true }))
                {
                    var programme = await AdmitProgramme(search.Observed, datedQuery, false).ConfigureAwait(false);
                    if (programme is not null) return programme;
                    var year = datedQuery.Year!.Value;
                    var remaining = Math.Min(VideoSearchCollector.ExtendedPages - search.Counters.SearchRequests, budget.Limit - budget.Used);
                    if (remaining >= _tmdb.VideoMatchingLanguages.Count() &&
                        TmdbShadowCandidateAdapter.Project(search.Observed).Any(row => row.Year == year &&
                            ExactIdentityPolicy.OfficialExact(datedQuery.Title, row)))
                    {
                        var exact = await Dated(datedQuery, [year], remaining).ConfigureAwait(false);
                        if (exact.Complete)
                        {
                            programme = await AdmitProgramme(exact.Observed, datedQuery, false).ConfigureAwait(false);
                            if (programme is not null) return programme;
                        }
                    }
                }
                IsolatedPool initial;
                try { initial = await Enrich(first, search?.Observed ?? []).ConfigureAwait(false); }
                catch (InvalidDataException error) when (error.Message == "tv_external_identity_conflict" &&
                    datedQuery is not null && search is { Complete: true })
                {
                    return await AdmitProgramme(search.Observed, datedQuery, true).ConfigureAwait(false) ?? Failed(error.Message);
                }
                if (!progressive) return initial;
                var (decision, _) = await QualifiedV3Publication.AdjudicateAsync(attempt, initial.Rows, true,
                    budget.Used, reads, read, ct, initial.Premieres, null).ConfigureAwait(false);
                // An official exact title and a concordant premiere settle the alternate year reading.
                if (decision is not null && initial.Rows.Any(row => row.Identity == decision.Identity &&
                    (row.Year == first.Queries[0].Year || broadcastFallback && decision.Reason == "qualified-near-year-exact-identity") &&
                    ExactIdentityPolicy.OfficialExact(first.Queries[0].Title, row)))
                    return initial with { Admission = decision };

                if (search is null) return await Enrich(context, []).ConfigureAwait(false);
                var remainingPages = Math.Min(search.PageLimit - search.Counters.SearchRequests,
                    budget.Limit - budget.Used);
                if (remainingPages < _tmdb.VideoMatchingLanguages.Count()) return Failed("not_evaluable_search_budget");
                var fallback = await Search(context with { Queries = [context.Queries[1]] }, remainingPages).ConfigureAwait(false);
                return fallback.Complete
                    ? await Enrich(context, search.Observed.Concat(fallback.Observed).ToArray()).ConfigureAwait(false)
                    : Failed(fallback.FailureReason!);
            }
            case SearchMediaType.Game:
            {
                var igdbEnabled = _igdb.MatchingEnabled;
                if (!igdbEnabled && !_rawg.IsConfigured()) return Failed("igdb-not-configured");
                var rows = new List<GameObservation>();
                var queries = context.Queries.Select(q => q.Title).Distinct(StringComparer.Ordinal).ToArray();
                var scope = attempt.GameScope;
                var allowEditionScope = queries.Length == 1 && scope is { PlatformOrigin: "unspecified" };
                foreach (var query in igdbEnabled ? queries : [])
                {
                    var result = await budget.Read(() => RunIgdbAsync(t =>
                        _igdb.ReadExactFirstMatchingCandidatesAsync(query, t, match =>
                            allowEditionScope &&
                            ExactIdentityPolicy.Evaluate(title, context, [match.Candidate], true) is
                                { Outcome: ExactIdentityOutcome.Admissible }, context, allowEditionScope), ct),
                        IgdbClient.ScopedGameCollectionLimit(context)).ConfigureAwait(false);
                    if (!result.Complete) return Failed(result.CoverageFailure!);
                    rows.AddRange(result.Candidates);
                }
                if (rows.Count == 0 && _rawg.IsConfigured())
                {
                    // A valid empty IGDB pool contains no rival for the fallback
                    // to erase. Reserve one bounded RAWG page per existing query.
                    budget.Limit = budget.Used + queries.Length;
                    foreach (var query in queries)
                    {
                        var rawg = await budget.Read(() => RunOthersAsync(t =>
                            _rawg.ReadMatchingCandidatesAsync(query, t), ct)).ConfigureAwait(false);
                        try { rows.AddRange(GameCandidateAdapter.Project("rawg", rawg)); }
                        catch (InvalidDataException error) when (error.Message == "game_search_coverage_unavailable")
                        {
                            return Failed("rawg-game-coverage-incomplete");
                        }
                    }
                }
                return new(rows.Select(r => r.Candidate).ToArray(), rows.Select(row =>
                {
                    if (string.IsNullOrWhiteSpace(row.Image) &&
                        row.Candidate.Game?.VersionParent is { } parent &&
                        rows.Where(r => r.Candidate.Identity == parent).Distinct().ToArray() is [var owner] &&
                        GameRivalScope.IsCommercialEditionOf(row.Candidate.Game, owner.Candidate.Game))
                        return new SelectedArtwork(row.Candidate.Identity, owner.Image, row.Details, GameArtworkOwner: parent.Id);
                    return new SelectedArtwork(row.Candidate.Identity, row.Image, row.Details);
                }).ToArray());
            }
            case SearchMediaType.Anime:
            {
                var rows = await JikanCandidateAdapter.CollectAsync(title.Raw, context,
                    (path, t) => budget.Read(() => RunOthersAsync(inner => _jikan.ReadMatchingAsync(path, inner), t)), ct).ConfigureAwait(false);
                return new(rows.Select(r => r.Candidate).ToArray(), rows.Select(r => ReadAnimeArtwork(r)).ToArray());
            }
            case SearchMediaType.Audio:
            {
                if (string.IsNullOrWhiteSpace(context.AudioArtist) || !_theAudioDb.MatchingEnabled && !_musicBrainz.MatchingEnabled)
                    return Failed("audio-collection-unavailable");
                var rows = new List<AudioObservation>();
                var query = context.Queries[0].Title;
                if (_theAudioDb.MatchingEnabled) rows.AddRange(await budget.Read(() => RunOthersAsync(
                    t => _theAudioDb.CollectMatchingAsync(query, context.AudioArtist, t), ct), 2).ConfigureAwait(false));
                if (_musicBrainz.MatchingEnabled) rows.AddRange(await budget.Read(() => RunOthersAsync(
                    t => _musicBrainz.CollectMatchingAsync(query, context.AudioArtist, t), ct)).ConfigureAwait(false));
                return new(rows.Select(r => r.Candidate).ToArray(),
                    rows.Select(r => new SelectedArtwork(r.Candidate.Identity, r.Image, r.Details)).ToArray());
            }
            case SearchMediaType.Book or SearchMediaType.Comic:
            {
                var query = context.Queries[0].Title;
                var rows = new List<PrintObservation>();
                QualifiedV3Publication? admission = null;
                if (context.ExpectedMediaType == SearchMediaType.Comic)
                {
                    var body = await budget.Read(() => RunOthersAsync(t => _comicVine.ReadMatchingAsync(query, null, null, t), ct)).ConfigureAwait(false);
                    if (body is null) return Failed("print-collection-unavailable");
                    rows.AddRange(PrintCandidateAdapter.ComicVine(body.Value));
                }
                else
                {
                    var google = await budget.Read(() => RunOthersAsync(t =>
                        _googleBooks.ReadMatchingAsync(query, context.PrintIsbn, context.PrintAuthor, t), ct)).ConfigureAwait(false);
                    if (google is null) return Failed("print-collection-unavailable");
                    rows.AddRange(PrintCandidateAdapter.Google(google.Value));
                    (admission, _) = await QualifiedV3Publication.AdjudicateAsync(attempt, rows.Select(r => r.Candidate).ToArray(),
                        true, budget.Used, new Dictionary<EnrichmentRead, JsonElement?>(), null, ct, null, null).ConfigureAwait(false);
                    if (admission is null)
                    {
                        var library = await budget.Read(() => RunOthersAsync(t =>
                            _openLibrary.ReadMatchingAsync(query, context.PrintIsbn, context.PrintAuthor, t), ct)).ConfigureAwait(false);
                        if (library is null) return Failed("print-collection-unavailable");
                        rows.AddRange(PrintCandidateAdapter.OpenLibrary(library.Value, context.PrintIsbn is not null));
                    }
                }
                return new(rows.Select(r => r.Candidate).ToArray(),
                    rows.Select(r => new SelectedArtwork(r.Candidate.Identity, r.Image, r.Details)).ToArray(), Admission: admission);
            }
            default: return Failed("unsupported-family");
        }
    }
}
