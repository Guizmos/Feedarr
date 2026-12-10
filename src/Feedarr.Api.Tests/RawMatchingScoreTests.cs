using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;

namespace Feedarr.Api.Tests;

public sealed class RawMatchingScoreTests
{
    private static CandidateRankingContext GameContext() => new(
        [new("Shared Title", 2024, CandidateYearEvidence.Parsed, SearchCandidateOrigin.Primary)],
        UnifiedCategory.JeuWindows, SearchMediaType.Game);

    private static ProviderSearchCandidate Game(string id, int? year, bool? pc = true)
    {
        var identity = new SearchIdentity("igdb", SearchMediaType.Game, id);
        return new(identity, "Shared Title", year, Game: new(identity, pc, null, []));
    }

    [Fact]
    public void RawRankingSeparatesSaturatedScoresWithoutChangingTheThreshold()
    {
        var pool = new[] { Game("1", 2023), Game("2", 2024) };
        var legacy = SearchCandidateRanker.Rank(GameContext(), pool);
        var raw = SearchCandidateRanker.RankRaw(GameContext(), pool);

        Assert.Equal("1", legacy.Candidates[0].Identity.Id);
        Assert.Equal(0d, SearchCandidateRanker.Margin(legacy.Candidates));
        Assert.Equal("2", raw.Candidates[0].Identity.Id);
        Assert.All(raw.Candidates, c => Assert.Equal(1d, c.Confidence));
        Assert.Equal(1.10, raw.Candidates[0].EvidenceScore!.Value, 12);
        Assert.Equal(1.06, raw.Candidates[1].EvidenceScore!.Value, 12);
        Assert.Equal(.04, SearchCandidateRanker.Margin(raw.Candidates)!.Value, 12);
        Assert.Equal(CandidateDecision.Ambiguous, raw.Decision);
    }

    [Fact]
    public void UnknownYearRemainsARivalAndUsableMarginCanAllowScoringAcceptance()
    {
        var pool = new[] { Game("1", null), Game("2", 2024) };
        var legacy = SearchCandidateRanker.Rank(GameContext(), pool);
        var raw = SearchCandidateRanker.RankRaw(GameContext(), pool);

        Assert.Equal(CandidateDecision.Ambiguous, legacy.Decision);
        Assert.Equal(CandidateDecision.Accept, raw.Decision);
        Assert.Equal("2", raw.SelectedIdentity!.Id);
        Assert.Equal(.10, SearchCandidateRanker.Margin(raw.Candidates)!.Value, 12);
        Assert.Contains(raw.Candidates[1].Contradictions, c => c.Code == "provider-year-unavailable");
    }

    [Fact]
    public void RealTieDoesNotUseIdentityOrderAsEvidence()
    {
        var pool = new[] { Game("2", 2024), Game("1", 2024) };
        foreach (var rows in new[] { pool, pool.Reverse().ToArray() })
        {
            var raw = SearchCandidateRanker.RankRaw(GameContext(), rows);
            Assert.Equal(new[] { "1", "2" }, raw.Candidates.Select(c => c.Identity.Id));
            Assert.Equal(0d, SearchCandidateRanker.Margin(raw.Candidates));
            Assert.Equal(CandidateDecision.Ambiguous, raw.Decision);
            Assert.Null(raw.SelectedIdentity);
        }
    }

    [Fact]
    public void DecisionMarginKeepsPrecisionEvenWhenDisplayRoundsToTheSameValue()
    {
        var legacyA = SearchCandidateRanker.ProjectScores(.93999989, false, false);
        var legacyB = SearchCandidateRanker.ProjectScores(.93999952, false, false);
        var rawA = SearchCandidateRanker.ProjectScores(.93999989, false, true);
        var rawB = SearchCandidateRanker.ProjectScores(.93999952, false, true);
        RankedSearchCandidate Row(string id, (double Evidence, double Display, double Decision) score) =>
            new(new("tmdb", SearchMediaType.Movie, id), 0, score.Display, [], [], CandidateDecision.Accept, EvidenceScore: score.Evidence);

        Assert.Equal(0d, SearchCandidateRanker.Margin([Row("1", legacyA), Row("2", legacyB)]));
        Assert.Equal(rawA.Display, rawB.Display);
        Assert.Equal(.00000037, SearchCandidateRanker.Margin([Row("1", rawA), Row("2", rawB)])!.Value, 12);
    }

    [Fact]
    public void RssAddsOnceBeforeDisplayAndCannotRestoreAContradictedCandidate()
    {
        const string plot = "A young cartographer leaves a remote harbour to trace forgotten railways, returning years later with evidence that the valley's disputed borders conceal a network of abandoned stations and a village erased from the official maps.";
        var identity = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        var other = new SearchIdentity("tvmaze", SearchMediaType.Series, "2");
        var candidate = new ProviderSearchCandidate(identity, "Shared Title", 2024, KnownExternalIdentities: [other],
            Television: new(identity, null, null, CorroboratingIdentity: other), OfficialOverviews: [plot, plot]);
        var context = new CandidateRankingContext(GameContext().Queries, UnifiedCategory.Serie, SearchMediaType.Series,
            RssEvidence: new(1, 1, null, null, plot));
        Assert.Equal(1.10, SearchCandidateRanker.Rank(context, [candidate]).Candidates[0].EvidenceScore!.Value, 12);
        var raw = SearchCandidateRanker.RankRaw(context, [candidate, candidate]);
        Assert.Equal(1.20, Assert.Single(raw.Candidates).EvidenceScore!.Value, 12);
        Assert.Equal(1d, raw.Candidates[0].Confidence);

        var mismatch = SearchCandidateRanker.RankRaw(context with { Season = 2 },
            [candidate with { Season = 1 }, candidate with { Identity = identity with { Id = "3" }, Season = 2 }]);
        Assert.Equal(CandidateDecision.Reject, mismatch.Candidates[1].Decision);
        Assert.Contains(mismatch.Candidates[1].Contradictions, c => c.Code == "season-mismatch" && c.IsStrong);
        Assert.Null(SearchCandidateRanker.Margin(mismatch.Candidates));
    }
}
