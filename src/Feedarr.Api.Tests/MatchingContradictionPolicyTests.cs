using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class MatchingContradictionPolicyTests
{
    private static CandidateRankingContext Context(SearchMediaType type, UnifiedCategory category, int? year = null,
        CandidateYearEvidence yearEvidence = CandidateYearEvidence.Parsed) =>
        new([new("Alpha", year, year.HasValue ? yearEvidence : CandidateYearEvidence.None, SearchCandidateOrigin.Primary)], category, type);

    private static (CandidateRankingResult Ranking, ExactIdentityDecision Exact, FamilyDecision Family, IReadOnlyList<QualifiedContradiction> Findings)
        Run(string raw, CandidateRankingContext context, ProviderSearchCandidate[] rows, params ExactPremiereEvidence[] premieres)
    {
        var title = new TitleInterpretation(raw);
        var vector = new MatchingEvidenceVector();
        vector.RecordInput(title, context, true);
        var ranked = SearchCandidateRanker.RankRaw(context, rows, evidence: vector);
        var exact = ExactIdentityPolicy.Evaluate(title, context, rows, true, premieres: premieres);
        vector.RecordOutcome(ranked, exact, premieres);
        var observations = vector.Read();
        var family = MatchingFamilyPolicy.Decide(title, context, ranked, exact, observations);
        return (ranked, exact, family, MatchingContradictionPolicy.Qualify(title, context, ranked, exact, family, observations, premieres));
    }

    [Theory]
    [InlineData(null, 1963, "Alpha (1963).WEB.1080p", "candidate-work-year-unavailable", "Missing")]
    [InlineData(1962, 1963, "Alpha (1963).WEB.1080p", "nearby-work-years-without-scope-explanation", "Uncertain")]
    [InlineData(1962, 1963, "Alpha sortie française 1963", "date-in-a-different-scope", "Explained")]
    [InlineData(1962, 1963, "Alpha ressortie 1963", "date-in-a-different-scope", "Explained")]
    [InlineData(2007, 1963, "Alpha (1963).WEB.1080p", "candidate-work-year-incompatible", "Significant")]
    public void YearReadingsKeepScopeAndEvidenceStrength(int? observed, int requested, string raw, string reason, string grade)
    {
        var id = new SearchIdentity("tmdb", SearchMediaType.Movie, "1");
        var result = Run(raw, Context(SearchMediaType.Movie, UnifiedCategory.Film, requested), [new(id, "Alpha", observed)]);
        Assert.Contains(result.Findings, f => f.Reason == reason && f.Grade.ToString() == grade && f.Identity == id);
        if (observed == 2007)
            Assert.Contains(result.Findings, f => f.Grade == ContradictionGrade.Veto && f.Reason == "parsed-year-mismatch" && f.Binding);
    }

    [Fact]
    public void WrongScopeCannotCorroborateAHypothesisAndCopiesDoNotCreateAWitness()
    {
        var id = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        var witness = new SearchIdentity("tvmaze", SearchMediaType.Series, "2");
        var row = new ProviderSearchCandidate(id, "Alpha", 2022, OfficialTitles: [
            new("Alpha", id, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)
        ], KnownExternalIdentities: [witness],
            Television: new(id, null, null, CorroboratingIdentity: witness,
                AirDates: [new(witness, "2022-01-03")]));
        var context = Context(SearchMediaType.Series, UnifiedCategory.Serie, 2022, CandidateYearEvidence.Hypothesis);
        const string raw = "Alpha.2022.INTEGRALE.VFF.1080p.WEBRip";
        var repeated = Run(raw, context with { Queries = [context.Queries[0], context.Queries[0]] }, [row, row]);
        Assert.Contains(repeated.Findings, f => f.Grade == ContradictionGrade.Uncertain && f.Reason == "work-year-hypothesis-unverified");
        Assert.Equal(ExactIdentityOutcome.Abstain, repeated.Exact.Outcome);

        var legacyParsed = Run(raw, Context(SearchMediaType.Series, UnifiedCategory.Serie, 2022), [row]);
        Assert.Contains(legacyParsed.Findings, f => f.Grade == ContradictionGrade.Uncertain && f.Reason == "work-year-hypothesis-unverified");

        var confirmed = Run(raw, context, [row], new(id, witness, 2022), new(id, witness, 2022));
        Assert.Single(confirmed.Findings, f => f.Grade == ContradictionGrade.Corroborated);
        Assert.Equal(CandidateDecision.Accept, confirmed.Family.Decision);

        var conflict = Run(raw, context, [row], new ExactPremiereEvidence(id, witness, 2021));
        Assert.Contains(conflict.Findings, f => f.Grade == ContradictionGrade.Significant && f.Reason == "independent-work-premiere-conflicts");
        Assert.Equal(ExactIdentityOutcome.Abstain, conflict.Exact.Outcome);

        var unrelated = Run(raw, context, [row], new ExactPremiereEvidence(id, id, 2022));
        Assert.DoesNotContain(unrelated.Findings, f => f.Grade == ContradictionGrade.Corroborated);
        Assert.Equal(ExactIdentityOutcome.Abstain, unrelated.Exact.Outcome);
    }

    [Fact]
    public void VerifiedEpisodeIdentityCanSupplyMissingFlagsButNeverOverridesExplicitDenial()
    {
        var id = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        var context = Context(SearchMediaType.Series, UnifiedCategory.Serie) with
        { Season = 2, Episode = 3, TrustedIdentityHint = id };
        var row = new ProviderSearchCandidate(id, "Alpha", Season: 2, Episode: 3);
        var missing = Run("Alpha.S02E03.WEB.1080p", context, [row]);
        Assert.Equal(CandidateDecision.Accept, missing.Ranking.Decision);
        Assert.Equal("family-verified-season-missing", missing.Family.Reason);
        Assert.Contains(missing.Findings, f => f.Reason == "verified-season" && f.Grade == ContradictionGrade.Missing);
        Assert.Contains(missing.Findings, f => f.Reason == "verified-broadcast-date" && f.Grade == ContradictionGrade.NotApplicable);

        var typed = new TelevisionEvidence(id, null, null, EpisodeIdentity: new(id, 17, 2, 3));
        var verified = Run("Alpha.S02E03.WEB.1080p", context, [row with { Television = typed }]);
        Assert.Equal(ExactIdentityOutcome.ScoringAllowed, verified.Exact.Outcome);
        Assert.Equal(CandidateDecision.Accept, verified.Family.Decision);
        Assert.Equal(missing.Ranking.Candidates[0].EvidenceScore, verified.Ranking.Candidates[0].EvidenceScore);

        var negative = Run("Alpha.S02E03.WEB.1080p", context, [row with { Television = typed with { EpisodeExists = false } }]);
        Assert.Equal(CandidateDecision.Ambiguous, negative.Family.Decision);
        Assert.Contains(negative.Findings, f => f.Reason == "verified-episode" && f.Grade == ContradictionGrade.Significant && f.Binding);

        foreach (var proof in new[] { new ProviderEpisodeIdentity(id with { Id = "2" }, 17, 2, 3), new(id, 17, 2, 4) })
        {
            var unrelated = Run("Alpha.S02E03.WEB.1080p", context, [row with { Television = typed with { EpisodeIdentity = proof } }]);
            Assert.Equal(CandidateDecision.Ambiguous, unrelated.Family.Decision);
        }
    }

    [Fact]
    public void WorkWithNoYearCanAlreadyUseTrustedReleaseIdentity()
    {
        var id = new SearchIdentity("tmdb", SearchMediaType.Movie, "1");
        var row = new ProviderSearchCandidate(id, "Alpha", OfficialTitles: [
            new("Alpha", id, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)
        ]);
        var context = Context(SearchMediaType.Movie, UnifiedCategory.Film);
        Assert.Equal(CandidateDecision.Ambiguous, Run("Alpha.WEB.1080p", context, [row]).Family.Decision);
        var independentlyIdentified = Run("Alpha.WEB.1080p", context with { TrustedIdentityHint = id }, [row]);
        Assert.Equal(CandidateDecision.Accept, independentlyIdentified.Family.Decision);
        Assert.Contains(independentlyIdentified.Findings, f => f.Reason == "no-work-year-comparison-requested" && f.Grade == ContradictionGrade.NotApplicable);
    }

    [Fact]
    public void MissingPlatformAndGameRelationsAreNotPlatformOrEditionVetoes()
    {
        var id = new SearchIdentity("igdb", SearchMediaType.Game, "1");
        var context = Context(SearchMediaType.Game, UnifiedCategory.JeuWindows, 2024) with { GameEdition = "deluxe" };
        var row = new ProviderSearchCandidate(id, "Alpha", 2024, Game: new(id, null, "deluxe", []));
        var missing = Run("Alpha Deluxe Edition (2024)", context, [row]);
        Assert.Contains(missing.Findings, f => f.Reason == "pc-platform-unavailable" && f.Grade == ContradictionGrade.Missing);
        var wrong = Run("Alpha Deluxe Edition (2024)", context, [row with { Game = new(id, false, "ultimate", []) }]);
        Assert.Contains(wrong.Findings, f => f.Reason == "pc-platform-mismatch" && f.Grade == ContradictionGrade.Veto && f.Binding);
        Assert.Contains(wrong.Findings, f => f.Reason == "game-edition-mismatch" && f.Grade == ContradictionGrade.Veto && f.Binding);

        var high = Run("Alpha Deluxe Edition (2024)", context, [row with { Game = new(id, true, "ultimate", []) }]);
        Assert.True(high.Ranking.Candidates[0].EvidenceScore > 1);
        Assert.Equal(CandidateDecision.Reject, high.Family.Decision);
        var related = Run("Alpha Port Switch", Context(SearchMediaType.Game, UnifiedCategory.JeuWindows),
            [row with { Year = null, Game = new(id, true, null, [id with { Id = "2" }], "Port") }]);
        Assert.Contains(related.Findings, f => f.Reason == "game-related-editions-unresolved" && f.Grade == ContradictionGrade.Uncertain);
    }
}
