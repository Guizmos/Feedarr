using System.Text.Json;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class HomonymPolicyTests
{
    private static ProviderSearchCandidate Row(string id, SearchMediaType type, int? year = null, string provider = "tmdb")
    {
        var identity = new SearchIdentity(provider, type, id);
        return new(identity, "Alpha", year, OfficialTitles: [
            new("Alpha", identity, ProviderTitleKind.Alternative, ProviderTitleSource.AlternativeTitlesEndpoint)
        ]);
    }

    private static CandidateRankingContext Context(SearchMediaType type, UnifiedCategory category, int? year = null,
        CandidateYearEvidence yearEvidence = CandidateYearEvidence.Parsed) =>
        new([new("Alpha", year, year.HasValue ? yearEvidence : CandidateYearEvidence.None, SearchCandidateOrigin.Primary)], category, type);

    private static ExactIdentityDecision Run(string raw, CandidateRankingContext context, ProviderSearchCandidate[] rows,
        ExactPremiereEvidence[]? premieres = null, bool complete = true)
        => ExactIdentityPolicy.Evaluate(new(raw), context, rows, complete, premieres: premieres);

    [Fact]
    public void QualifiedOriginalYearCanExcludeAProvenIncompatibleYearButKeepsUnknownOrNearbyRival()
    {
        var context = Context(SearchMediaType.Movie, UnifiedCategory.Film, 2024);
        var selected = Row("1", SearchMediaType.Movie, 2024);
        var distant = Row("2", SearchMediaType.Movie, 1984);
        const string raw = "Alpha (2024).WEB.1080p";
        var exact = Run(raw, context, [selected, distant]);
        Assert.Equal(ExactIdentityOutcome.Admissible, exact.Outcome);
        Assert.Equal(HomonymOutcome.Discriminated, exact.Homonyms!.Outcome);
        Assert.Contains(exact.Homonyms.Identities, i => i.Identity == distant.Identity &&
            i.Standing == HomonymStanding.Excluded && i.Reason == "qualified-work-year-mismatch");

        foreach (var year in new int?[] { null, 2023 })
        {
            var withoutExclusion = Run(raw, context, [distant with { Year = year }, selected]);
            Assert.Equal(ExactIdentityOutcome.Abstain, withoutExclusion.Outcome);
            Assert.Equal(HomonymOutcome.Favoured, withoutExclusion.Homonyms!.Outcome);
            Assert.Contains(withoutExclusion.Homonyms.Identities, i => i.Identity == distant.Identity && i.Standing == HomonymStanding.Plausible);
        }

        Assert.Equal(ExactIdentityOutcome.Abstain,
            Run("Alpha sortie française 2024", context, [selected, distant]).Outcome);
    }

    [Theory]
    [InlineData(12, false, true)]
    [InlineData(12, true, false)]
    [InlineData(95, false, false)]
    [InlineData(null, false, false)]
    public void PhysicalDistributionAndFeatureRuntimeDiscriminateOnlyDocumentedShorts(
        int? rivalRuntime, bool? rivalPhysical, bool accepted)
    {
        var feature = Row("1", SearchMediaType.Movie, 2024);
        var rival = Row("2", SearchMediaType.Movie, 2024);
        var context = Context(SearchMediaType.Movie, UnifiedCategory.Film, 2024);
        var result = ExactIdentityPolicy.Evaluate(new("Alpha.(2024).1080p.BluRay"), context, [feature, rival], true,
            movieHistories: [new(feature.Identity, 2024, null, RuntimeMinutes: 105, MatchingDistribution: true),
                new(rival.Identity, 2024, null, RuntimeMinutes: rivalRuntime, MatchingDistribution: rivalPhysical)]);
        Assert.Equal(accepted ? feature.Identity : null, result.Identity);
    }

    [Fact]
    public void StrongIndependentPremieresCanResolveCloseHomonymsEvenWhenScoringTies()
    {
        var (winner, winnerWitness) = Television("1", "30", 2024);
        var (rival, rivalWitness) = Television("2", "31", 2023);
        var context = Context(SearchMediaType.Series, UnifiedCategory.Serie, 2024);
        const string raw = "Alpha (2024).WEB.1080p";
        ExactPremiereEvidence[] premises = [new(winner.Identity, winnerWitness, 2024), new(rival.Identity, rivalWitness, 2023)];
        var forward = Run(raw, context, [winner, rival], premises);
        Assert.Equal(ExactIdentityOutcome.Admissible, forward.Outcome);
        Assert.Equal(winner.Identity, forward.Identity);
        Assert.Equal("homonym-discriminated-by-established-evidence", forward.Reason);
        Assert.Contains(forward.Homonyms!.Identities, i => i.Identity == rival.Identity && i.Reason == "independently-verified-work-year-mismatch");
        Assert.Equal(CandidateDecision.Ambiguous, SearchCandidateRanker.RankRaw(context, [winner, rival]).Decision);
        var reverse = Run(raw, context, [rival, winner], premises.Reverse().ToArray());
        Assert.Equal(JsonSerializer.Serialize(forward.Homonyms), JsonSerializer.Serialize(reverse.Homonyms));
    }

    [Fact]
    public void HypothesisAbsentFromProviderQueryStillUsesVerifiedPremieres()
    {
        var (winner, witness) = Television("1", "30", 2024);
        var (rival, otherWitness) = Television("2", "31", 2023);
        var context = Context(SearchMediaType.Series, UnifiedCategory.Serie);
        const string raw = "Alpha.2024.INTEGRALE.VFF.1080p.WEBRip";
        ExactPremiereEvidence first = new(winner.Identity, witness, 2024);
        ExactPremiereEvidence second = new(rival.Identity, otherWitness, 2023);

        Assert.Null(Assert.Single(context.Queries).Year);
        Assert.Equal(ExactIdentityOutcome.Abstain, Run(raw, context, [winner, rival], [first]).Outcome);
        Assert.Equal(winner.Identity, Run(raw, context, [winner, rival], [first, second]).Identity);
        Assert.Equal(rival.Identity, Run(raw, context, [rival], [second]).Identity);
    }

    [Fact]
    public void EpisodeYearWithCompetingWorkReadingDoesNotTargetPremieres()
    {
        const string raw = "The.Walking.Dead.S02E13.2010.MULTi.1080p.WEB-DL.AC3.H265";
        var reading = new TitleInterpretation(raw).Read(UnifiedCategory.Serie);

        Assert.Equal(2010, reading.Parsed.BroadcastYear);
        Assert.Contains(reading.Temporal, occurrence => occurrence.Value == "2010" &&
            occurrence.Interpretations.Any(i => i.Role == TemporalRole.WorkYearHypothesis));
        Assert.Null(HomonymPolicy.SingleHypothesis(reading.Temporal));
    }

    [Fact]
    public void ScopedTvAlternateCorroboratesBothNamesWithoutEliminatingRival()
    {
        const string raw = "The.Ministry.of.Time.S01.FRENCH.1080p.WEB.H265-FW (Le Ministère du Temps)";
        var context = new CandidateRankingContext([new("The Ministry of Time", null, CandidateYearEvidence.None,
            SearchCandidateOrigin.Primary)], UnifiedCategory.Serie, SearchMediaType.Series, Season: 1);
        ProviderSearchCandidate Candidate(string id, bool alternate)
        {
            var identity = new SearchIdentity("tmdb", SearchMediaType.Series, id);
            var titles = new List<OfficialProviderTitle> { new("The Ministry of Time", identity,
                ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle) };
            if (alternate) titles.Add(new("Le Ministère du Temps", identity,
                ProviderTitleKind.Alternative, ProviderTitleSource.AlternativeTitlesEndpoint));
            return new(identity, "The Ministry of Time", 2015, OfficialTitles: titles, Season: 1,
                Television: new(identity, true, null));
        }

        var winner = Candidate("62099", true);
        var rival = Candidate("99999", false);
        var decision = ExactIdentityPolicy.Evaluate(new(raw), context, [winner, rival], true,
            new(ContextualVideoDecision: true));

        Assert.Equal(ExactIdentityOutcome.Abstain, decision.Outcome);
        Assert.Equal(winner.Identity, decision.Homonyms!.Preferred);
        Assert.Contains(decision.Homonyms.Identities, i => i.Identity == winner.Identity &&
            i.Proofs.Contains(HomonymProof.VerifiedReleaseAlias));
        Assert.Contains(decision.Homonyms.Identities, i => i.Identity == rival.Identity && i.Standing == HomonymStanding.Plausible);
    }

    [Fact]
    public void HypothesisNeedsTwoScopedPremieresAndDuplicatesCannotReplaceRivalEvidence()
    {
        var (winner, witness) = Television("1", "30", 2024);
        var (rival, otherWitness) = Television("2", "31", 2023);
        var context = Context(SearchMediaType.Series, UnifiedCategory.Serie, 2024, CandidateYearEvidence.Hypothesis);
        const string raw = "Alpha.2024.INTEGRALE.VFF.1080p.WEBRip";
        var proof = new ExactPremiereEvidence(winner.Identity, witness, 2024);
        var nonProof = Run(raw, context with { Queries = [context.Queries[0], context.Queries[0]] },
            [winner, rival, winner], [proof, proof]);
        Assert.Equal(ExactIdentityOutcome.Abstain, nonProof.Outcome);
        Assert.Equal(HomonymOutcome.Favoured, nonProof.Homonyms!.Outcome);
        Assert.Equal(winner.Identity, nonProof.Homonyms.Preferred);
        Assert.Equal(2, nonProof.Homonyms.Identities.Count);

        var opponent = new ExactPremiereEvidence(rival.Identity, otherWitness, 2023);
        Assert.Equal(winner.Identity, Run(raw, context, [winner, rival], [proof, opponent]).Identity);
        Assert.Equal(ExactIdentityOutcome.Abstain, Run(raw, context, [winner, rival],
            [proof, opponent, opponent with { Year = 2024 }]).Outcome);
        Assert.Equal(ExactIdentityOutcome.Abstain, Run(raw, context, [winner, rival],
            [proof, opponent with { Witness = witness }]).Outcome);
        var unknown = Row("3", SearchMediaType.Series);
        var remaining = Run(raw, context, [winner, rival, unknown], [proof, opponent]);
        Assert.Equal(ExactIdentityOutcome.Abstain, remaining.Outcome);
        Assert.Contains(remaining.Homonyms!.Identities, i => i.Identity == rival.Identity && i.Standing == HomonymStanding.Excluded);
        Assert.Contains(remaining.Homonyms.Identities, i => i.Identity == unknown.Identity && i.Standing == HomonymStanding.Plausible);
    }

    [Fact]
    public void VerifiedIdentityExcludesKnownDistinctIdentityButNotAClaimInAnotherNamespace()
    {
        var winner = Row("1", SearchMediaType.Movie);
        var rival = Row("2", SearchMediaType.Movie);
        var context = Context(SearchMediaType.Movie, UnifiedCategory.Film) with { TrustedIdentityHint = winner.Identity };
        var chosen = Run("Alpha", context, [winner, rival]);
        Assert.Equal(winner.Identity, chosen.Identity);
        Assert.Contains(chosen.Homonyms!.Identities, i => i.Identity == rival.Identity && i.Reason == "verified-release-identity-mismatch");
        Assert.Equal(ExactIdentityOutcome.Abstain, Run("Alpha", context, [winner, Row("2", SearchMediaType.Movie, provider: "other")]).Outcome);
        Assert.Equal(ExactIdentityOutcome.PreserveExisting, Run("Alpha", context with { HasManualCorrection = true }, [winner, rival]).Outcome);
        Assert.Equal("incomplete-candidate-coverage", Run("Alpha", context, [winner, rival], complete: false).Reason);
    }

    [Fact]
    public void SharedAliasIsNotIndependentAndSharedExternalIdentityIsNotAMerger()
    {
        var winner = Row("1", SearchMediaType.Movie, 2024);
        var rival = Row("2", SearchMediaType.Movie, 2024);
        var context = Context(SearchMediaType.Movie, UnifiedCategory.Film, 2024);
        var tied = Run("Alpha (2024)", context, [winner, rival, winner]);
        Assert.Equal(HomonymOutcome.Collision, tied.Homonyms!.Outcome);
        Assert.All(tied.Homonyms.Identities, row => Assert.Equal(HomonymStanding.Plausible, row.Standing));

        var imdb = new SearchIdentity("imdb", SearchMediaType.Movie, "tt1234567");
        var linked = Run("Alpha (2024)", context with { TrustedIdentityHint = winner.Identity },
            [winner with { KnownExternalIdentities = [imdb] }, rival with { KnownExternalIdentities = [imdb] }]);
        Assert.Equal("conflicting-provider-records", linked.Reason);
    }

    [Fact]
    public void SharedEditionPredicateMatchesTheLegacyRankerTruthTable()
    {
        var id = new SearchIdentity("igdb", SearchMediaType.Game, "1");
        string?[] editions = [null, "", "remake", "remaster", "deluxe", "Remake", "dlc|deluxe"];
        string?[] kinds = [null, "Main Game", "Remake", "remaster", "Bundle"];
        int?[] years = [null, 2023, 2024];
        var proofs = from edition in editions from kind in kinds
                     select new GameEvidence(id, true, edition, [], kind);
        foreach (var proof in proofs.Cast<GameEvidence?>().Append(null))
        foreach (var requested in editions)
        foreach (var confirmed in years)
        foreach (var queried in years)
        foreach (var candidate in years)
        {
            var legacyEdition = GameCandidateAdapter.CandidateEdition(proof, requested);
            var expected = !(requested != legacyEdition && !(requested is null && proof?.Edition is "remake" or "remaster" &&
                (confirmed ?? queried) is { } year && candidate == year));
            Assert.Equal(expected, GameRivalScope.MatchesEdition(proof, requested, confirmed ?? queried, candidate));
        }
    }

    [Fact]
    public void KnownDeluxeBundlesDoNotBlockAnUnqualifiedBaseGame()
    {
        const string raw = "Alan.Wake.2-Mephisto";
        var context = GameCandidateAdapter.Context(raw);
        var rows = GameCandidateAdapter.Project("igdb", JsonSerializer.Deserialize<JsonElement>("""
            [
              {"id":185246,"name":"Alan Wake II","alternative_names":[{"name":"Alan Wake 2"}],"platforms":[6]},
              {"id":250806,"name":"Alan Wake II: Deluxe Edition","alternative_names":[{"name":"Alan Wake 2"}],
                "platforms":[6],"version_title":"Deluxe Edition","version_parent":185246,"game_type":{"type":"Bundle"}},
              {"id":311975,"name":"Alan Wake II: Deluxe Edition","alternative_names":[{"name":"Alan Wake 2"}],
                "platforms":[6],"version_title":"Deluxe Edition","version_parent":185246,"game_type":{"type":"Bundle"}}
            ]
            """)).Select(row => row.Candidate).ToArray();

        foreach (var pool in new[] { rows, rows.Reverse().ToArray() })
        {
            var rank = SearchCandidateRanker.RankRaw(context, pool);
            var exact = Run(raw, context, pool);
            Assert.Equal(rows[0].Identity, rank.SelectedIdentity);
            Assert.Equal(rows[0].Identity, exact.Identity);
            Assert.Equal(ExactIdentityOutcome.Admissible, exact.Outcome);
            Assert.Equal(2, exact.Homonyms!.Identities.Count(i => i.Standing == HomonymStanding.Excluded));
            Assert.Equal(ExactIdentityOutcome.Abstain, Run(raw, context, pool, complete: false).Outcome);
        }

        var bundle = rows[1];
        var unknown = bundle with { Game = bundle.Game! with { Edition = null } };
        Assert.Equal(ExactIdentityOutcome.Abstain, Run(raw, context, [rows[0], unknown, rows[2]]).Outcome);
        var conflicting = bundle with { Game = bundle.Game! with { Edition = "ultimate" } };
        Assert.Equal("conflicting-provider-records", Run(raw, context, [.. rows, conflicting]).Reason);
    }

    [Fact]
    public void GameEditionOrPlatformHasToBeKnownAndUncollectedRelationPreventsResolution()
    {
        var winner = Row("1", SearchMediaType.Game, provider: "igdb");
        var rival = Row("2", SearchMediaType.Game, provider: "igdb");
        winner = winner with { Game = new(winner.Identity, true, "deluxe", [rival.Identity]) };
        var context = Context(SearchMediaType.Game, UnifiedCategory.JeuWindows) with { GameEdition = "deluxe" };
        const string raw = "Alpha Deluxe Edition";
        var wrongEdition = rival with { Game = new(rival.Identity, true, "ultimate", [winner.Identity]) };
        var wrongPlatform = rival with { Game = new(rival.Identity, false, "deluxe", []) };
        foreach (var incompatible in new[] { wrongEdition, wrongPlatform })
        {
            var selected = Run(raw, context, [winner, incompatible]);
            Assert.Equal(winner.Identity, selected.Identity);
            Assert.Contains(selected.Homonyms!.Identities, i => i.Identity == incompatible.Identity &&
                i.Reason == "verified-specialized-scope-mismatch");
        }
        foreach (var missing in new[] { rival, rival with { Game = new(rival.Identity, true, null, []) },
            rival with { OfficialTitles = null, Game = new(rival.Identity, true, null, []) } })
            Assert.Equal(ExactIdentityOutcome.Abstain, Run(raw, context, [winner, missing]).Outcome);
        var unseen = winner with { Game = winner.Game! with { RelatedIdentities = [rival.Identity with { Id = "3" }] } };
        Assert.Equal(ExactIdentityOutcome.Abstain, Run(raw, context, [unseen, wrongEdition]).Outcome);
    }

    [Fact]
    public void TvBroadcastDateDiscriminatesOnlyAtTheSameVerifiedEpisodeScope()
    {
        var winner = Row("1", SearchMediaType.Series);
        var rival = Row("2", SearchMediaType.Series);
        static ProviderSearchCandidate WithDate(ProviderSearchCandidate row, string date) => row with
        {
            Season = 2, Episode = 3,
            Television = new(row.Identity, true, true, date, EpisodeIdentity: new(row.Identity, 9, 2, 3))
        };
        winner = WithDate(winner, "2024-01-03");
        rival = WithDate(rival, "2024-02-02");
        var context = Context(SearchMediaType.Series, UnifiedCategory.Serie) with { Season = 2, Episode = 3, AirDate = "2024-01-03" };
        Assert.Equal(winner.Identity, Run("Alpha.S02E03", context, [winner, rival]).Identity);
        Assert.Equal(ExactIdentityOutcome.Abstain, Run("Alpha.S02E03", context,
            [winner, rival with { Television = rival.Television! with { SeasonExists = null, EpisodeExists = null, EpisodeIdentity = null } }]).Outcome);
    }

    private static (ProviderSearchCandidate Row, SearchIdentity Witness) Television(string id, string witnessId, int? year)
    {
        var row = Row(id, SearchMediaType.Series, year);
        var witness = new SearchIdentity("tvmaze", SearchMediaType.Series, witnessId);
        return (row with { KnownExternalIdentities = [witness],
            Television = new(row.Identity, null, null, CorroboratingIdentity: witness) }, witness);
    }
}
