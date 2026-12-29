using System.Globalization;
using System.Text.Json;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Services.Matching;

internal sealed record EnrichmentRead(string Provider, string Path);
internal sealed record EnrichmentExecution(ProviderSearchCandidate[] Candidates, IReadOnlyList<ExactPremiereEvidence> Premieres,
    IReadOnlyList<MovieHistoryObservation> MovieHistories, FamilyDecision Decision, AdaptiveEnrichmentPlan Plan,
    IReadOnlyList<EnrichmentAttempt> Attempts, int ReusedResponses, int AdditionalRequests, string StopReason);

// Offline continuation of one attempt. Collection coverage is an input and
// cannot be raised here. Each endpoint call consumes one of the existing logical slots.
internal static class AdaptiveEnrichmentExecutor
{
    private const string CombinedMovieFields = "?append_to_response=alternative_titles,release_dates";
    internal static async Task<EnrichmentExecution> ExecuteAsync(TitleInterpretation title, CandidateRankingContext context,
        ProviderSearchCandidate[] candidates, bool complete, int requestsUsed,
        IReadOnlyDictionary<EnrichmentRead, JsonElement?> captures,
        Func<EnrichmentRead, CancellationToken, Task<JsonElement?>>? read, CancellationToken ct,
        IReadOnlyList<ExactPremiereEvidence>? premieres = null, IReadOnlyList<MovieHistoryObservation>? movieHistories = null,
        IReadOnlyList<EnrichmentAttempt>? priorAttempts = null, IReadOnlySet<EnrichmentRead>? priorReads = null,
        CandidateRankingPolicy? policy = null, RoutingQualification? routing = null, bool includeTitleSegments = true)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(requestsUsed);
        var observations = (premieres ?? []).Where(p => VerifiedWitness(candidates, p.Identity) == p.Witness &&
            p.Year is >= 1801 and <= 2099).Distinct().ToList();
        var histories = (movieHistories ?? []).Where(h => h.Identity is { Provider: "tmdb", MediaType: SearchMediaType.Movie } &&
            candidates.Any(c => c.Identity == h.Identity)).Distinct().ToList();
        var attempts = (priorAttempts ?? []).Concat(histories.Select(h => new EnrichmentAttempt(
            new(h.Identity, EnrichmentCapability.MovieReleaseHistory, "original-release"),
            h.OriginalYear.HasValue ? EnrichmentAttemptOutcome.Observed : EnrichmentAttemptOutcome.Insufficient))).Distinct().ToList();
        var attemptedReads = (priorReads ?? new HashSet<EnrichmentRead>()).ToHashSet();
        var reused = 0;
        var requests = 0;
        var max = context.ExpectedMediaType == SearchMediaType.Series
            ? TelevisionCandidates.ProjectionLimit(context, candidates) == TelevisionCandidates.ExtendedCandidates
                ? TelevisionCandidates.LogicalRequestLimit : TelevisionCandidates.NormalLogicalRequestLimit
            : VideoSearchCollector.MaximumPages;
        var conflict = histories.GroupBy(h => h.Identity).Any(h =>
            h.Select(x => x.OriginalYear).OfType<int>().Distinct().Skip(1).Any() ||
            h.Select(x => x.ImdbId).OfType<string>().Distinct().Skip(1).Any()) ||
            histories.Where(h => h.ImdbId is not null).GroupBy(h => h.ImdbId).Any(g => g.Select(h => h.Identity).Distinct().Skip(1).Any()) ||
            histories.Any(h => ContradictsAttachedMovieImdb(candidates, h)) ||
            observations.GroupBy(p => (p.Identity, p.Witness)).Any(g => g.Select(p => p.Year).Distinct().Skip(1).Any());

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var vector = new MatchingEvidenceVector();
            vector.RecordInput(title, context, complete, routing, includeTitleSegments);
            var evaluations = new OfflineCandidateEvaluations(context, policy, vector);
            var exact = ExactIdentityPolicy.Evaluate(title, context, candidates, complete, policy, observations, histories, evaluations);
            if (conflict && exact.Outcome != ExactIdentityOutcome.PreserveExisting)
                exact = new(ExactIdentityOutcome.Abstain, "conflicting-provider-records");
            var ranking = SearchCandidateRanker.RankRaw(context,
                exact.DirectVideo ? candidates.Where(row => row.Identity == exact.Identity).ToArray() : candidates,
                policy, vector, evaluations);
            vector.RecordOutcome(ranking, exact, observations);
            var facts = vector.Read();
            var family = MatchingFamilyPolicy.Decide(title, context, ranking, exact, facts, routing, histories);
            var remaining = Math.Max(0, max - requestsUsed - requests);
            // Captures are useful at zero remaining requests. Reserve transport
            // capacity separately once the physical operations have been deduplicated.
            var plan = AdaptiveEnrichmentPlanner.Create(title, context, candidates, complete, ranking, exact, family,
                facts, observations, new(attempts), histories);
            EnrichmentExecution Stop(string reason) => new(candidates, observations.ToArray(), histories.ToArray(), family,
                plan with { Budget = plan.Budget with { KnownRemainingLogicalRequests = remaining } },
                attempts.ToArray(), reused, requests, reason);
            if (plan.Disposition is EnrichmentDisposition.Protected or EnrichmentDisposition.Resolved or
                EnrichmentDisposition.CoverageInsufficient or EnrichmentDisposition.DefinitiveContradiction)
                return Stop(plan.Reason);

            var proposed = plan.Needs.Where(n => n.State == EnrichmentState.Proposed)
                .Select(n => (Need: n, Operation: Operation(n.Key, candidates, captures, attemptedReads))).ToArray();
            var pending = proposed.Where(x => x.Operation is not null && !attemptedReads.Contains(x.Operation)).ToArray();
            var next = pending.FirstOrDefault(x => captures.ContainsKey(x.Operation!));
            var fromCapture = next.Operation is not null;
            if (!fromCapture)
            {
                if (pending.Select(x => x.Operation).Distinct().Count() > remaining)
                    return Stop("existing-budget-insufficient");
                var missingPremiereLink = proposed.Any(x => x.Operation is null &&
                    x.Need.MissingProofs.Contains("verified-catalogue-link-and-premiere"));
                if (missingPremiereLink && (pending.Length == 0 || pending.All(x =>
                    x.Need.Key.Capability == EnrichmentCapability.IndependentTelevisionPremiere)))
                    return Stop("rival-premiere-link-unavailable");
                if (read is null || pending.Length == 0)
                {
                    var years = plan.Rivals.Select(id => HomonymPolicy.MovieOriginalYear(id, histories)).ToArray();
                    var target = ExactIdentityPolicy.SingleWorkYear(title.Read(context.Category).Temporal);
                    var sameYear = exact.Reason == "plausible-identity-collision" && target.HasValue &&
                        years.All(year => year.HasValue) && years.Count(year => year == target) > 1;
                    return Stop(sameYear ? "same-original-year-on-covered-rivals" :
                        pending.Length > 0 || plan.Needs.Any(n => n.State == EnrichmentState.CaptureUnavailable) ? "capture-unavailable" :
                        proposed.Length > 0 ? "no-supported-enrichment" :
                        plan.Needs.Any(n => n.Key.Capability == EnrichmentCapability.GameProjection &&
                            n.State == EnrichmentState.NoExistingProof) ? "game-identity-evidence-insufficient" : plan.Reason);
                }
                next = pending[0];
            }

            var operation = next.Operation!;
            attemptedReads.Add(operation);
            JsonElement? response;
            if (fromCapture) { reused++; response = captures[operation]; }
            else
            {
                requests++;
                try { response = await read!(operation, ct).ConfigureAwait(false); }
                catch (Exception error) when (error is HttpRequestException or IOException or JsonException or TimeoutException or OperationCanceledException)
                {
                    ct.ThrowIfCancellationRequested();
                    attempts.Add(new(next.Need.Key, EnrichmentAttemptOutcome.Unavailable));
                    return Stop("provider-response-unavailable");
                }
            }
            var need = next.Need.Key;
            var outcome = EnrichmentAttemptOutcome.Unavailable;
            if (response is { ValueKind: JsonValueKind.Object } value)
            {
                outcome = EnrichmentAttemptOutcome.Insufficient;
                if (need.Capability == EnrichmentCapability.IndependentTelevisionPremiere)
                {
                    var witness = VerifiedWitness(candidates, need.Identity)!;
                    var recordId = TelevisionCandidates.Number(value, "id")?.ToString(CultureInfo.InvariantCulture);
                    if (recordId != witness.Id || ContradictoryWitnessLinks(candidates, need.Identity, value)) outcome = EnrichmentAttemptOutcome.Contradictory;
                    else if (PremiereCorroboration.ReadWitnessYear(witness, value) is { } year)
                    {
                        observations.Add(new(need.Identity, witness, year));
                        outcome = EnrichmentAttemptOutcome.Observed;
                    }
                }
                else
                {
                    var rows = candidates.Where(c => c.Identity == need.Identity).ToArray();
                    var wrongOwner = TelevisionCandidates.Number(value, "id")?.ToString(CultureInfo.InvariantCulture) != need.Identity.Id;
                    if (wrongOwner || rows.Any(row => MovieExactYearPriority.PositiveIdentityConflict(value, row, row.Year.HasValue)))
                        outcome = EnrichmentAttemptOutcome.Contradictory;
                    else if (operation.Path.EndsWith(CombinedMovieFields, StringComparison.Ordinal))
                    {
                        var readings = rows.Select(row => MovieExactYearPriority.ReadOriginalHistory(value, row)).Distinct().ToArray();
                        if (readings is [var reading])
                        {
                            conflict |= histories.Any(h => reading.ImdbId is not null && (h.Identity != need.Identity
                                ? h.ImdbId == reading.ImdbId : h.ImdbId is not null && h.ImdbId != reading.ImdbId));
                            var history = new MovieHistoryObservation(need.Identity, reading.OriginalYear, reading.ImdbId);
                            conflict |= ContradictsAttachedMovieImdb(candidates, history);
                            if (!histories.Contains(history)) histories.Add(history);
                            conflict |= reading.OriginalYear.HasValue && histories.Any(h => h.Identity == need.Identity &&
                                h.OriginalYear.HasValue && h.OriginalYear != reading.OriginalYear);
                            if (reading.OriginalYear.HasValue) outcome = EnrichmentAttemptOutcome.Observed;
                        }
                        if (need.Capability == EnrichmentCapability.MovieAliases)
                            attempts.Add(new(new(need.Identity, EnrichmentCapability.MovieReleaseHistory, "original-release"), outcome));
                        if (MovieExactYearPriority.Aliases(value, need.Identity.Id) is { } aliases)
                        {
                            candidates = await ApplyAliases(candidates, need.Identity, aliases, ct).ConfigureAwait(false);
                            if (need.Capability == EnrichmentCapability.MovieAliases) outcome = EnrichmentAttemptOutcome.Observed;
                            else attempts.Add(new(new(need.Identity, EnrichmentCapability.MovieAliases, "work-title"), EnrichmentAttemptOutcome.Observed));
                        }
                    }
                    else
                    {
                        try
                        {
                            candidates = await ApplyAliases(candidates, need.Identity, value, ct).ConfigureAwait(false);
                            outcome = EnrichmentAttemptOutcome.Observed;
                        }
                        catch (InvalidDataException error) when (error.Message == "movie_title_evidence_invalid") { }
                    }
                }
            }
            attempts.Add(new(need, outcome));
            conflict |= outcome == EnrichmentAttemptOutcome.Contradictory;
        }
    }

    private static Task<ProviderSearchCandidate[]> ApplyAliases(ProviderSearchCandidate[] rows, SearchIdentity identity,
        JsonElement response, CancellationToken ct) =>
        MovieTitleCandidates.EnrichAsync(rows, [identity], (_, _) => Task.FromResult<JsonElement?>(response), ct);

    private static SearchIdentity? VerifiedWitness(IEnumerable<ProviderSearchCandidate> candidates, SearchIdentity identity)
    {
        var links = candidates.Where(c => c.Identity == identity && c.Television?.Identity == identity)
            .Select(c => SearchCandidateRanker.VerifiedTelevisionLink(c, c.Television)).Distinct().ToArray();
        return links is [{ Provider: "tvmaze" } witness] ? witness : null;
    }

    private static bool ContradictsAttachedMovieImdb(IEnumerable<ProviderSearchCandidate> candidates, MovieHistoryObservation history)
    {
        if (history.ImdbId is not { } imdbId) return false;
        var owner = SearchCandidateRanker.Key(history.Identity);
        return candidates.Any(candidate => (candidate.KnownExternalIdentities ?? []).Any(link =>
        {
            var attached = SearchCandidateRanker.Key(link);
            return attached.Provider == "imdb" && (SearchCandidateRanker.Key(candidate.Identity) == owner
                ? attached.Type != owner.Type || attached.Id != imdbId
                : attached.Id == imdbId);
        }));
    }

    private static bool ContradictoryWitnessLinks(IEnumerable<ProviderSearchCandidate> candidates, SearchIdentity owner, JsonElement record)
    {
        if (!record.TryGetProperty("externals", out var externals)) return false;
        var tvdb = TelevisionCandidates.Number(externals, "thetvdb");
        var imdb = TelevisionCandidates.Text(externals, "imdb");
        return candidates.Where(c => c.Identity == owner).SelectMany(c => c.KnownExternalIdentities ?? []).Any(link =>
            link.Provider == "tvdb" && tvdb is > 0 && link.Id != tvdb.Value.ToString(CultureInfo.InvariantCulture) ||
            link.Provider == "imdb" && !string.IsNullOrEmpty(imdb) && link.Id != imdb);
    }

    private static EnrichmentRead? Operation(EnrichmentKey key, ProviderSearchCandidate[] rows,
        IReadOnlyDictionary<EnrichmentRead, JsonElement?> captures, IReadOnlySet<EnrichmentRead> attempted)
    {
        static bool Numeric(SearchIdentity identity) => int.TryParse(identity.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0;
        if (key.Capability == EnrichmentCapability.IndependentTelevisionPremiere &&
            VerifiedWitness(rows, key.Identity) is { } witness && Numeric(witness))
            return new("tvmaze", $"shows/{witness.Id}");
        if (key.Identity is not { Provider: "tmdb", MediaType: SearchMediaType.Movie } movie || !Numeric(movie)) return null;
        var combined = new EnrichmentRead("tmdb", $"movie/{movie.Id}{CombinedMovieFields}");
        return key.Capability switch
        {
            EnrichmentCapability.MovieReleaseHistory => combined,
            EnrichmentCapability.MovieAliases when !attempted.Contains(combined) &&
                captures.TryGetValue(combined, out var capture) && MovieExactYearPriority.Aliases(capture, movie.Id).HasValue => combined,
            EnrichmentCapability.MovieAliases => new("tmdb", $"movie/{movie.Id}/alternative_titles"),
            _ => null
        };
    }
}
