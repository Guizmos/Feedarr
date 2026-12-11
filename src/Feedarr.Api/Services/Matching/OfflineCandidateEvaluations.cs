namespace Feedarr.Api.Services.Matching;

// One V3 decision pass. Separate provider rows sharing an identity retain
// their individual contradictions. Results cannot leak across attempts.
internal sealed class OfflineCandidateEvaluations(CandidateRankingContext context, CandidateRankingPolicy? policy,
    MatchingEvidenceVector evidence)
{
    private readonly CandidateRankingPolicy _policy = policy ?? new();
    private readonly Dictionary<ProviderSearchCandidate, RankedSearchCandidate?[]> _rows =
        new(ReferenceEqualityComparer.Instance);

    internal RankedSearchCandidate Read(ProviderSearchCandidate row, int queryIndex)
    {
        if (!_rows.TryGetValue(row, out var queries))
            _rows.Add(row, queries = new RankedSearchCandidate?[context.Queries.Count]);
        return queries[queryIndex] ??= SearchCandidateRanker.Evaluate(context, context.Queries[queryIndex],
            queryIndex, row, _policy, useRawScore: true, evidence);
    }
}
