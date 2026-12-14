using System.Text.Json;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;
using Feedarr.Api.Services.Tmdb;

namespace Feedarr.Api.Services.Posters;

internal sealed record MovieHistoryObservation(SearchIdentity Identity, int? OriginalYear, string? ImdbId, bool TitlesChecked = false, int? RuntimeMinutes = null, bool? MatchingDistribution = null);
internal sealed record MovieEvidenceCollection(VideoSearchCollection Search, ProviderSearchCandidate[] Candidates,
    IReadOnlyList<MovieHistoryObservation> Histories, string? Failure = null);

// V3 only. Search and targeted evidence share the existing movie budget.
internal static class MovieEvidenceCollector
{
    internal static async Task<MovieEvidenceCollection> CollectAsync(TitleInterpretation title, CandidateRankingContext context,
        IEnumerable<string> locales,
        Func<string, string, int, int?, CancellationToken, Task<TmdbClient.VideoMatchingPage?>> page,
        Func<string, CancellationToken, Task<JsonElement?>> combined, CancellationToken ct,
        Func<string, CancellationToken, Task<JsonElement?>>? readAliases = null)
    {
        const int limit = VideoSearchCollector.MaximumPages;
        const string conflict = "conflicting-provider-records";
        if (context.ExpectedMediaType != SearchMediaType.Movie) throw new ArgumentException("movie_context_required", nameof(context));
        if (context.IsLocked || context.HasManualCorrection || context.EstablishedIdentity is not null)
            return new(new([], "protected", new(0, 0, 0, 0), 0), [], [], "protected");

        var policy = new CandidateRankingPolicy(ContextualVideoDecision: true);
        var reading = title.Read(context.Category);
        var workYear = ExactIdentityPolicy.WorkYear(reading.Temporal, context);
        var titles = context.Queries.Select(q => q.Title).ToArray();
        var languages = locales.ToArray();
        var targeted = workYear is >= 1801 and <= 2099 && context.Queries is [{ YearEvidence: CandidateYearEvidence.Parsed } query] &&
            query.Year == workYear && query.Title == reading.Parsed.TitleClean && reading.Parsed.Edition is null &&
            reading.Parsed.Season is null && context.Season is null && context.Episode is null && context.AirDate is null &&
            context.ConfirmedYear is null && context.TrustedIdentityHint is null &&
            context.RssEvidence is not ({ TmdbId: not null } or { ImdbId: not null } or { ConflictingClaims: true });

        Task<VideoSearchCollection> General(int remaining) => VideoSearchCollector.CollectAsync(titles, languages,
            (q, locale, number, t) => page(q, locale, number, null, t), ct, remaining, maximumPageBudget: remaining, reconcileLocaleDrift: true);
        var search = targeted
            ? await VideoSearchCollector.CollectYearsAsync(titles, languages, [workYear!.Value], page, ct, maximumPageBudget: limit, reconcileLocaleDrift: true)
            : await General(limit);
        var candidates = TmdbShadowCandidateAdapter.Project(search.Observed);
        var histories = new List<MovieHistoryObservation>();
        MovieEvidenceCollection Result(string? failure = null) => new(search, candidates, histories, failure ?? search.FailureReason);
        if (!search.Complete && !targeted && search.FailureReason == "not_evaluable_search_budget" &&
            workYear is >= 1801 and <= 2099 && context.Queries is [{ YearEvidence: CandidateYearEvidence.Parsed } dated] &&
            dated.Year == workYear &&
            limit - search.Counters.SearchRequests >= languages.Length)
        {
            var general = search;
            var partial = general.BudgetObservations;
            await Append(VideoSearchCollector.CollectYearsAsync(titles, languages, [workYear.Value], page, ct,
                maximumPageBudget: limit - search.Counters.SearchRequests, reconcileLocaleDrift: true));
            var observed = search.Observed.Concat(search.BudgetObservations).Concat(partial.Where(row =>
                row.Result.Year is null || Math.Abs(row.Result.Year.Value - workYear.Value) <= policy.ParsedYearTolerance)).ToArray();
            if (search.Complete)
            {
                candidates = TmdbShadowCandidateAdapter.Project(observed, context);
                var narrowed = ExactIdentityPolicy.Evaluate(title, context, candidates, true, policy);
                if (narrowed.DirectVideo) return Result();
            }
            // Preserve all valid observations for the existing verified-link fallback.
            search = general with { Counters = search.Counters, BudgetObservations = observed };
            return Result();
        }
        if (!search.Complete) return Result();

        if (targeted && candidates.Any(row => ExactIdentityPolicy.OfficialExact(titles[0], row) &&
                (row.Year != workYear || row.Identity.MediaType != SearchMediaType.Movie)))
            return Result(conflict);

        candidates = SearchCandidateRanker.PruneMovieYearContradictionsBeforeBudget(context, candidates);
        var exact = ExactIdentityPolicy.Evaluate(title, context, candidates, true, policy);
        if (targeted && exact.Reason == "no-official-exact-title")
        {
            // Missing exact title is the only reason to expand this window. A collision
            // already supplies the identities to compare. Never request the first plans again.
            var year = workYear!.Value;
            var adjacent = Enumerable.Range(year - policy.ParsedYearTolerance, 2 * policy.ParsedYearTolerance + 1)
                .Where(y => y != year);
            await Append(VideoSearchCollector.CollectYearsAsync(titles, languages, adjacent, page, ct,
                maximumPageBudget: limit - search.Counters.SearchRequests));
            if (!search.Complete) return Result();
            exact = ExactIdentityPolicy.Evaluate(title, context, candidates, true, policy);
            if (exact.Reason == "no-official-exact-title")
            {
                await Append(General(limit - search.Counters.SearchRequests));
                if (!search.Complete) return Result();
                exact = ExactIdentityPolicy.Evaluate(title, context, candidates, true, policy);
            }
        }

        if (exact.Reason is "conflicting-provider-records" or "conflicting-work-years") return Result(exact.Reason);
        if (exact.Reason == "no-official-exact-title" && readAliases is not null)
        {
            var identities = MovieTitleCandidates.EvidenceIdentities(context, candidates,
                SearchCandidateRanker.RankRaw(context, candidates, policy));
            if (identities.Length <= limit - search.Counters.SearchRequests)
                candidates = await MovieTitleCandidates.EnrichAsync(candidates, identities, readAliases, ct).ConfigureAwait(false);
        }
        if (exact.Reason != "plausible-identity-collision") return Result();
        var rivals = exact.Contenders ?? [];
        var rivalRows = candidates.Where(c => rivals.Contains(c.Identity)).ToArray();
        var compareAliases = MovieTitleCandidates.ReleaseAlias(title, context.Category) is not null &&
            rivalRows.All(c => c.Year == workYear);
        // Original dates can clarify a reissue, or a difference already visible
        // in the covered canonical rivals. A same-year tie alone supplies neither signal.
        var compareHistory = rivalRows.All(c => c.Year.HasValue) && rivalRows.Any(c => c.Year == workYear) &&
            (reading.Parsed.Edition is not null || reading.Temporal.Any(o => o.Interpretations.Any(i =>
                i.Role is TemporalRole.LocalReleaseYear or TemporalRole.ReissueYear or TemporalRole.EditionYear)) ||
             rivalRows.Select(c => c.Year).Distinct().Skip(1).Any());
        // A declared physical source can distinguish a catalogued feature
        // from same-year shorts. A digital source alone is too broad.
        var physical = reading.Parsed.Source is "BluRay" or "DVD" or "DVDRip" &&
            rivalRows.All(row => row.Year == workYear) &&
            (rivalRows.Select(row => row.OfficialOverviews?.Count > 0).Distinct().Skip(1).Any() ||
                rivalRows.SelectMany(OfficialCompoundTitle.Verified).Where(t => t.Kind == ProviderTitleKind.Original)
                    .Select(t => t.Language).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any());
        if (!workYear.HasValue || (!compareAliases && !compareHistory && !physical) ||
            rivals.Count > MovieTitleCandidates.MaximumIdentities ||
            rivals.Count > limit - search.Counters.SearchRequests)
            return Result(exact.Reason);

        var replies = new Dictionary<string, JsonElement?>(StringComparer.Ordinal);
        foreach (var id in rivals)
        {
            var response = await combined(id.Id, ct);
            var underlying = candidates.Where(c => c.Identity == id).ToArray();
            if (underlying.Any(row => MovieExactYearPriority.PositiveIdentityConflict(response, row, requireSamePrimaryYear: true)))
                return Result(conflict);
            var aliases = compareAliases ? MovieExactYearPriority.Aliases(response, id.Id) : null;
            if (compareAliases && !aliases.HasValue) return Result("missing-movie-aliases");
            var history = underlying.Select(row => MovieExactYearPriority.ReadOriginalHistory(response, row)).Distinct().ToArray();
            var (originalYear, imdbId) = history is [var single] ? single : (null, null);
            if (imdbId is not null && histories.Any(h => h.ImdbId == imdbId)) return Result(conflict);
            var (runtime, distribution) = physical && response is { } evidence
                ? MovieExactYearPriority.ReadPhysicalScope(evidence, underlying[0]) : (null, null);
            histories.Add(new(id, originalYear, imdbId, TitlesChecked: compareAliases,
                RuntimeMinutes: runtime, MatchingDistribution: distribution));
            if (compareAliases) replies.Add(id.Id, aliases);
        }

        if (compareAliases)
            candidates = await MovieTitleCandidates.EnrichAsync(candidates, rivals.ToArray(),
                (id, _) => Task.FromResult(replies[id]), ct);
        return Result();

        async Task Append(Task<VideoSearchCollection> next)
        {
            var expanded = await next;
            var observed = search.Observed.Concat(expanded.Observed).Distinct().ToArray();
            search = expanded with
            {
                Observed = observed,
                Counters = new(search.Counters.SearchQueries + expanded.Counters.SearchQueries,
                    search.Counters.SearchRequests + expanded.Counters.SearchRequests,
                    search.Counters.PagesReceived + expanded.Counters.PagesReceived, observed.Length),
                RequiredPages = search.Counters.SearchRequests + expanded.RequiredPages,
                PageLimit = limit,
            };
            candidates = TmdbShadowCandidateAdapter.Project(observed, context);
        }
    }
}
