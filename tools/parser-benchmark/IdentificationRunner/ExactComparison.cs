using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Titles;

internal sealed record ExactReplayInput(string Id, string Raw, CandidateRankingContext Context,
    ProviderSearchCandidate[] Candidates, bool Complete, CandidateRankingPolicy? Policy = null,
    ExactPremiereEvidence[]? Premieres = null, RoutingQualification? Routing = null, EnrichmentReplayState? EnrichmentState = null);

internal static class ExactComparison
{
    internal static object Evaluate(ExactReplayInput input)
    {
        var v2 = SearchCandidateRanker.Rank(input.Context, input.Candidates, input.Policy);
        var title = new TitleInterpretation(input.Raw);
        var evidence = new MatchingEvidenceVector();
        evidence.RecordInput(title, input.Context, input.Complete, input.Routing);
        var evaluations = new OfflineCandidateEvaluations(input.Context, input.Policy, evidence);
        var rawRanking = SearchCandidateRanker.RankRaw(input.Context, input.Candidates, input.Policy, evidence, evaluations);
        var exact = ExactIdentityPolicy.Evaluate(title, input.Context,
            input.Candidates, input.Complete, input.Policy, input.Premieres, evaluations: evaluations);
        evidence.RecordOutcome(rawRanking, exact, input.Premieres);
        var observations = evidence.Read();
        var family = MatchingFamilyPolicy.Decide(title, input.Context, rawRanking, exact, observations, input.Routing);
        var contradictions = MatchingContradictionPolicy.Qualify(title, input.Context, rawRanking, exact, family,
            observations, input.Premieres);
        var enrichment = AdaptiveEnrichmentPlanner.Create(title, input.Context, input.Candidates, input.Complete, rawRanking,
            exact, family, observations, input.Premieres, input.EnrichmentState);
        return new
        {
            input.Id, input.Complete, V2 = v2, V2Margin = SearchCandidateRanker.Margin(v2.Candidates),
            V3 = new { rawRanking.Decision, rawRanking.SelectedIdentity, rawRanking.Reasons,
                Margin = SearchCandidateRanker.Margin(rawRanking.Candidates),
                Scores = rawRanking.Candidates.Select(c => new { c.Identity, RawScore = c.EvidenceScore,
                    DisplayScore = c.Confidence, c.Decision, c.Contradictions }) },
            Exact = exact, Homonyms = exact.Homonyms, Family = family, Decision = family.Decision, SelectedIdentity = family.Identity, Evidence = observations, Contradictions = contradictions, Enrichment = enrichment
        };
    }
}
