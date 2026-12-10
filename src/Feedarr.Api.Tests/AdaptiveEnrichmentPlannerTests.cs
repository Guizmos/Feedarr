using System.Text.Json;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class AdaptiveEnrichmentPlannerTests
{
    private static ProviderSearchCandidate Row(string id, SearchMediaType type, int? year = null, string provider = "tmdb")
    {
        var identity = new SearchIdentity(provider, type, id);
        return new(identity, "Alpha", year, OfficialTitles: [
            new("Alpha", identity, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)
        ]);
    }

    private static CandidateRankingContext Context(SearchMediaType type, UnifiedCategory category, int? year = null,
        CandidateYearEvidence yearEvidence = CandidateYearEvidence.Parsed) =>
        new([new("Alpha", year, year.HasValue ? yearEvidence : CandidateYearEvidence.None, SearchCandidateOrigin.Primary)], category, type);

    private static (AdaptiveEnrichmentPlan Plan, FamilyDecision Family, CandidateRankingResult Ranking) Run(
        string raw, CandidateRankingContext context, ProviderSearchCandidate[] rows, bool complete = true,
        ExactPremiereEvidence[]? premieres = null, EnrichmentReplayState? state = null)
    {
        var title = new TitleInterpretation(raw);
        var evidence = new MatchingEvidenceVector();
        evidence.RecordInput(title, context, complete);
        var ranking = SearchCandidateRanker.RankRaw(context, rows, evidence: evidence);
        var exact = ExactIdentityPolicy.Evaluate(title, context, rows, complete, premieres: premieres);
        evidence.RecordOutcome(ranking, exact, premieres);
        var facts = evidence.Read();
        var family = MatchingFamilyPolicy.Decide(title, context, ranking, exact, facts);
        return (AdaptiveEnrichmentPlanner.Create(title, context, rows, complete, ranking, exact, family, facts, premieres, state),
            family, ranking);
    }

    [Fact]
    public void ManualEstablishedResolvedAndIncompletePoolsDoNotRequestEnrichment()
    {
        var row = Row("1", SearchMediaType.Movie, 2024);
        var context = Context(SearchMediaType.Movie, UnifiedCategory.Film, 2024);
        foreach (var preserved in new[] { context with { HasManualCorrection = true },
                     context with { EstablishedIdentity = row.Identity }, context with { IsLocked = true } })
        {
            var protectedPlan = Run("Alpha (2024)", preserved, [row], complete: false).Plan;
            Assert.Equal(EnrichmentDisposition.Protected, protectedPlan.Disposition);
            Assert.Empty(protectedPlan.Needs);
        }
        var incomplete = Run("Alpha (2024)", context, [row], complete: false).Plan;
        Assert.Equal(EnrichmentDisposition.CoverageInsufficient, incomplete.Disposition);
        Assert.Equal(row.Identity, Assert.Single(incomplete.Rivals));
        Assert.Empty(incomplete.Needs);
        var resolved = Run("Alpha (2024)", context, [row]).Plan;
        Assert.Equal(EnrichmentDisposition.Resolved, resolved.Disposition);
        Assert.Empty(resolved.Needs);
    }

    [Fact]
    public void MovieHistoryTargetsOnlyPlausibleRivalsAndUsesExistingLimits()
    {
        var known = Row("1", SearchMediaType.Movie, 2024);
        var rival = Row("2", SearchMediaType.Movie, 2024);
        var distant = Row("3", SearchMediaType.Movie, 1994);
        var context = Context(SearchMediaType.Movie, UnifiedCategory.Film, 2024);
        var rows = new[] { known, rival, distant, known };
        var first = Run("Alpha (2024)", context, rows).Plan;
        Assert.Equal(EnrichmentDisposition.PotentiallyResolvable, first.Disposition);
        Assert.Equal(MovieTitleCandidates.MaximumIdentities, first.Budget.ExistingIdentityLimit);
        Assert.Equal(distant.Identity, Assert.Single(first.Excluded));
        Assert.Equal(2, first.Needs.Count);
        Assert.All(first.Needs, n => Assert.Equal(EnrichmentCapability.MovieReleaseHistory, n.Key.Capability));
        Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(Run("Alpha (2024)", context, rows.Reverse().ToArray()).Plan));

        var exhausted = Run("Alpha (2024)", context, rows, state: new(RemainingLogicalRequests: 1)).Plan;
        Assert.Equal("existing-budget-insufficient", exhausted.Reason);
        Assert.All(exhausted.Needs, n => Assert.Equal(EnrichmentState.BudgetUnavailable, n.State));
    }

    [Fact]
    public void TelevisionRequestsProgrammeBeforeEpisodeAndCombinesMissingFields()
    {
        var row = Row("1", SearchMediaType.Series) with { Season = 2, Episode = 3 };
        var context = Context(SearchMediaType.Series, UnifiedCategory.Serie) with { Season = 2, Episode = 3 };
        var first = Run("Alpha.S02E03.WEB.1080p", context, [row, row]).Plan;
        var programme = Assert.Single(first.Needs);
        Assert.Equal(EnrichmentCapability.TelevisionProgramme, programme.Key.Capability);
        Assert.Contains("verified-programme-before-episode-lookup", programme.MissingProofs);
        var ready = Run("Alpha.S02E03.WEB.1080p", context,
            [row with { Television = new(row.Identity, true, null) }]).Plan;
        var episode = Assert.Single(ready.Needs);
        Assert.Equal(EnrichmentCapability.TelevisionEpisode, episode.Key.Capability);
        Assert.Equal("season=2;episode=3;date=", episode.Key.Scope);
        Assert.Equal(new[] { "verified-episode" }, episode.MissingProofs);
        var denied = Run("Alpha.S02E03.WEB.1080p", context,
            [row with { Television = new(row.Identity, true, false) }]).Plan;
        Assert.Equal(EnrichmentDisposition.DefinitiveContradiction, denied.Disposition);
        Assert.Empty(denied.Needs);
    }

    [Fact]
    public void InsufficientOrContradictoryCaptureIsNotRetriedAndNewProofIsEvaluatedByTheExistingPolicy()
    {
        var winner = WithWitness(Row("1", SearchMediaType.Series, 2024), "30");
        var rival = WithWitness(Row("2", SearchMediaType.Series, 2023), "31");
        var context = Context(SearchMediaType.Series, UnifiedCategory.Serie, 2024, CandidateYearEvidence.Hypothesis);
        const string raw = "Alpha.2024.INTEGRALE.VFF.1080p.WEBRip";
        var first = Run(raw, context, [rival, winner]);
        Assert.Equal(EnrichmentDisposition.PotentiallyResolvable, first.Plan.Disposition);
        Assert.All(first.Plan.Needs, n => Assert.Equal(EnrichmentCapability.IndependentTelevisionPremiere, n.Key.Capability));
        var attempts = first.Plan.Needs.Select(n => new EnrichmentAttempt(n.Key, EnrichmentAttemptOutcome.Insufficient)).ToArray();
        var exhausted = Run(raw, context, [winner, rival], state: new([.. attempts, .. attempts])).Plan;
        Assert.Equal(EnrichmentDisposition.EvidenceUnavailable, exhausted.Disposition);
        Assert.All(exhausted.Needs, n => Assert.Equal(EnrichmentState.AlreadyAttempted, n.State));
        var stalled = Run(raw, context, [winner, rival], state: new([attempts[0]])).Plan;
        Assert.Equal(EnrichmentDisposition.EvidenceUnavailable, stalled.Disposition);
        Assert.Single(stalled.Needs, n => n.State == EnrichmentState.RivalEvidenceUnavailable);

        var winnerPremiere = new ExactPremiereEvidence(winner.Identity, winner.Television!.CorroboratingIdentity!, 2024);
        var rivalPremiere = new ExactPremiereEvidence(rival.Identity, rival.Television!.CorroboratingIdentity!, 2023);
        var half = Run(raw, context, [winner, rival], premieres: [winnerPremiere]);
        Assert.Equal(CandidateDecision.Ambiguous, half.Family.Decision);
        Assert.Equal(rival.Identity, Assert.Single(half.Plan.Needs).Key.Identity);
        var conflicting = Run(raw, context, [winner, rival], premieres: [winnerPremiere, rivalPremiere, rivalPremiere with { Year = 2024 }]);
        Assert.Equal(CandidateDecision.Ambiguous, conflicting.Family.Decision);
        Assert.Equal(EnrichmentState.ContradictoryCapture, Assert.Single(conflicting.Plan.Needs).State);
        var confirmed = Run(raw, context, [winner, rival], premieres: [winnerPremiere, rivalPremiere], state: new(attempts));
        Assert.Equal(winner.Identity, confirmed.Family.Identity);
        Assert.Equal(EnrichmentDisposition.Resolved, confirmed.Plan.Disposition);
        Assert.Empty(confirmed.Plan.Needs);
        Assert.Equal(first.Ranking.Candidates.Select(c => c.EvidenceScore), confirmed.Ranking.Candidates.Select(c => c.EvidenceScore));
    }

    [Fact]
    public void GameProofCanOnlyComeFromAvailableProjectionAndVetoDoesNotAskForAnotherCapture()
    {
        var row = Row("1", SearchMediaType.Game, provider: "igdb");
        var context = Context(SearchMediaType.Game, UnifiedCategory.JeuWindows) with { GameEdition = "deluxe" };
        const string raw = "Alpha Deluxe Edition";
        var absent = Run(raw, context, [row]).Plan;
        var need = Assert.Single(absent.Needs);
        Assert.Equal(EnrichmentDisposition.EvidenceUnavailable, absent.Disposition);
        Assert.Equal(EnrichmentState.CaptureUnavailable, need.State);
        Assert.Equal(new[] { "verified-pc-platform", "commercial-edition-or-standalone-content" }, need.MissingProofs);
        var available = Run(raw, context, [row], state: new(AvailableProjections: [need.Key, need.Key])).Plan;
        Assert.Equal(EnrichmentState.Proposed, Assert.Single(available.Needs).State);

        var contradicted = Run(raw, context, [row with { Game = new(row.Identity, false, "ultimate", []) }]);
        Assert.Equal(EnrichmentDisposition.DefinitiveContradiction, contradicted.Plan.Disposition);
        Assert.Empty(contradicted.Plan.Needs);
        var missingRelation = Run(raw, context, [row with { Game = new(row.Identity, true, null, [row.Identity with { Id = "2" }]) }]);
        Assert.Equal(EnrichmentDisposition.CoverageInsufficient, missingRelation.Plan.Disposition);
        Assert.Empty(missingRelation.Plan.Needs);
    }

    private static ProviderSearchCandidate WithWitness(ProviderSearchCandidate row, string id)
    {
        var witness = new SearchIdentity("tvmaze", SearchMediaType.Series, id);
        return row with { KnownExternalIdentities = [witness],
            Television = new(row.Identity, null, null, CorroboratingIdentity: witness) };
    }
}
