using System.Text.Json;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;
using Feedarr.Api.Services.Tmdb;

namespace Feedarr.Api.Services.Posters;

internal sealed record MovieHistoryObservation(SearchIdentity Identity, int? OriginalYear, string? ImdbId);
internal sealed record MovieEvidenceCollection(VideoSearchCollection Search, ProviderSearchCandidate[] Candidates,
    IReadOnlyList<MovieHistoryObservation> Histories, int HistoryRequests, int AliasRequests, string EvidenceStatus)
{
    internal bool Complete => Search.Complete && EvidenceStatus is not ("conflicting-movie-evidence" or "missing-movie-aliases");
}

// Offline: gather original-year observations without rewriting a candidate's
// primary year or feeding this plan into the active V2 publication path.
internal static class MovieEvidenceCollector
{
    internal static async Task<MovieEvidenceCollection> CollectAsync(TitleInterpretation title, CandidateRankingContext context,
        IEnumerable<string> locales,
        Func<string, string, int, int?, CancellationToken, Task<TmdbClient.VideoMatchingPage?>> page,
        Func<string, CancellationToken, Task<JsonElement?>> combined,
        Func<string, CancellationToken, Task<JsonElement?>> aliases, CancellationToken ct)
    {
        const int limit = VideoSearchCollector.MaximumPages;
        const string budgetError = "movie_evidence_budget_exhausted";
        var policy = new CandidateRankingPolicy(ContextualVideoDecision: true);
        if (context.ExpectedMediaType != SearchMediaType.Movie) throw new ArgumentException("movie_context_required", nameof(context));
        if (context.IsLocked || context.HasManualCorrection || context.EstablishedIdentity is not null)
            return new(new([], "protected", new(0, 0, 0, 0), 0), [], [], 0, 0, "protected");

        var search = await MovieYearSearchCollector.CollectAsync(context, locales, page, ct,
            maximumPageBudget: limit).ConfigureAwait(false);
        var candidates = TmdbShadowCandidateAdapter.Project(search.Observed, context);
        var historyRequests = 0;
        var aliasRequests = 0;
        var histories = new List<MovieHistoryObservation>();
        MovieEvidenceCollection Result(string reason) => new(search, candidates, histories, historyRequests, aliasRequests, reason);
        if (!search.Complete) return Result("search-incomplete");

        int Remaining() => limit - search.Counters.SearchRequests - historyRequests - aliasRequests;
        var exact = ExactIdentityPolicy.Evaluate(title, context, candidates, true, policy);
        if (exact.Reason is "conflicting-provider-records" or "conflicting-work-years") return Result("conflicting-movie-evidence");
        var aliasIds = MovieTitleCandidates.EvidenceIdentities(context, candidates);
        var contenders = exact.Reason == "plausible-identity-collision" &&
            ExactIdentityPolicy.SingleWorkYear(title.Read(context.Category).Temporal).HasValue
            ? exact.Contenders ?? [] : [];
        var requested = contenders.Concat(aliasIds).Distinct().Count();
        var historyIds = contenders.Count <= MovieTitleCandidates.MaximumIdentities && requested <= Remaining() ? contenders : [];
        var replies = new Dictionary<string, JsonElement?>(StringComparer.Ordinal);
        foreach (var id in historyIds)
        {
            ct.ThrowIfCancellationRequested();
            var underlying = candidates.Where(c => c.Identity == id).ToArray();
            if (id.Provider != "tmdb" || underlying.Length == 0) continue;
            historyRequests++;
            var response = await combined(id.Id, ct).ConfigureAwait(false);
            if (underlying.Any(row => MovieExactYearPriority.PositiveIdentityConflict(response, row, requireSamePrimaryYear: row.Year.HasValue)))
                return Result("conflicting-movie-evidence");
            var history = underlying.Select(row => MovieExactYearPriority.ReadOriginalHistory(response, row)).Distinct().ToArray();
            var (originalYear, imdbId) = history is [var single] ? single : (null, null);
            histories.Add(new(id, originalYear, imdbId));
            if (imdbId is not null && histories.Any(h => h.Identity != id && h.ImdbId == imdbId))
                return Result("conflicting-movie-evidence");
            replies.Add(id.Id, MovieExactYearPriority.Aliases(response, id.Id));
        }

        try
        {
            var titleIds = aliasIds.Concat(historyIds.Where(id => replies.GetValueOrDefault(id.Id).HasValue)).Distinct().ToArray();
            candidates = await MovieTitleCandidates.EnrichAsync(candidates, titleIds, async (id, token) =>
            {
                if (replies.TryGetValue(id, out var recorded) && recorded.HasValue) return recorded;
                if (Remaining() <= 0) throw new InvalidDataException(budgetError);
                aliasRequests++;
                return await aliases(id, token).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);
        }
        catch (InvalidDataException error) when (error.Message is budgetError or "movie_title_evidence_invalid")
        {
            // At full search budget, retain the pre-enrichment observations as
            // diagnostics. They cannot certify later alias coverage.
            return Result("missing-movie-aliases");
        }

        var after = ExactIdentityPolicy.Evaluate(title, context, candidates, true, policy);
        if (after.Reason is "conflicting-provider-records" or "conflicting-work-years") return Result("conflicting-movie-evidence");
        var relevant = (after.Contenders ?? []).Where(id => after.Homonyms?.Identities.Any(rival =>
            rival.Identity == id && rival.Standing == HomonymStanding.Excluded) != true).ToArray();
        if (contenders.Count == 0 || relevant.Length == 0) return Result("no-original-year-plan");
        if (historyIds.Count == 0) return Result("history-budget-insufficient");
        var qualified = histories.Where(h => h.OriginalYear.HasValue && relevant.Contains(h.Identity)).ToArray();
        if (qualified.Length != relevant.Length) return Result("history-unavailable-or-new-rival");
        var year = ExactIdentityPolicy.SingleWorkYear(title.Read(context.Category).Temporal);
        return Result(qualified.Count(h => h.OriginalYear == year) switch
        {
            > 1 => "original-year-shared",
            1 => "original-year-discriminates",
            _ => "original-year-not-corroborated"
        });
    }
}
