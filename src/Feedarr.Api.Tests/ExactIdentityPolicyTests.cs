using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class ExactIdentityPolicyTests
{
    private static ProviderSearchCandidate Movie(string id, int? year = 2023, string title = "Alpha",
        string? alias = null)
    {
        var identity = new SearchIdentity("tmdb", SearchMediaType.Movie, id);
        return new(identity, title, year, OfficialTitles: alias is null
            ? [new(title, identity, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)]
            : [new(alias, identity, ProviderTitleKind.Alternative, ProviderTitleSource.AlternativeTitlesEndpoint)]);
    }

    private static CandidateRankingContext Context(string title = "Alpha", int? year = 2023) =>
        new([new(title, year, year.HasValue ? CandidateYearEvidence.Parsed : CandidateYearEvidence.None,
            SearchCandidateOrigin.Primary)], UnifiedCategory.Film, SearchMediaType.Movie);

    private static ExactIdentityDecision Exact(ProviderSearchCandidate[] rows, bool complete = true,
        CandidateRankingContext? context = null, string raw = "Alpha.2023.FRENCH.1080p.WEB")
        => ExactIdentityPolicy.Evaluate(new(raw), context ?? Context(), rows, complete);

    [Fact]
    public void RssTmdbClaimWaivesSynopsisButDoesNotSupplyTitleYearOrScope()
    {
        var context = Context() with { RssEvidence = new(1, 1, null, null, null) };
        Assert.Equal(ExactIdentityOutcome.Admissible, Exact([Movie("1")], context: context).Outcome);
        Assert.Equal(ExactIdentityOutcome.ScoringAllowed, Exact([Movie("1", title: "Other")], context: context).Outcome);
        Assert.Equal(ExactIdentityOutcome.Abstain, Exact([Movie("1", null)], context: context).Outcome);
        Assert.Equal(ExactIdentityOutcome.Abstain, Exact([Movie("1", 1989)], context: context).Outcome);
        Assert.Equal(ExactIdentityOutcome.PreserveExisting, Exact([Movie("1")],
            context: context with { HasManualCorrection = true }).Outcome);

        var series = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        var wrongType = new ProviderSearchCandidate(series, "Alpha", 2023,
            OfficialTitles: [new("Alpha", series, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)]);
        Assert.Equal("exact-type-or-work-year-mismatch", Exact([wrongType], context: context).Reason);
    }

    [Fact]
    public void RssTmdbClaimNeverResolvesAHomonymOrOverridesConflictingClaims()
    {
        var context = Context() with { RssEvidence = new(1, 1, null, null, null) };
        Assert.Equal("plausible-identity-collision", Exact([Movie("1"), Movie("2")], context: context).Reason);
        Assert.Equal("plausible-identity-collision", Exact([Movie("2", null), Movie("1")], context: context).Reason);
        Assert.Equal(ExactIdentityOutcome.Abstain, Exact([Movie("2")], context: context).Outcome);
        Assert.Equal("invalid-or-conflicting-scope", Exact([Movie("1")],
            context: context with { RssEvidence = new(1, 1, null, null, null, ConflictingClaims: true) }).Reason);

        var linked = Movie("1") with { KnownExternalIdentities = [new("imdb", SearchMediaType.Movie, "tt1234567")] };
        Assert.Equal(ExactIdentityOutcome.Abstain, Exact([linked],
            context: context with { RssEvidence = new(1, 1, null, "tt7654321", null) }).Outcome);
        Assert.Equal(ExactIdentityOutcome.Abstain, Exact([linked],
            context: context with { RssEvidence = new(1, null, null, "tt1234567", null) }).Outcome);
    }

    [Fact]
    public void OwnedExactTakesPriorityAndUnknownYearCanBlockAnAcceptingRanker()
    {
        const string title = "Alpha Bravo Charlie Delta Echo Foxtrot Golf Hotel India Juliett";
        var exact = Movie("1", title: title);
        var fuzzy = Movie("2", title: title + " Kilo");
        var context = Context(title);
        Assert.Equal(CandidateDecision.Ambiguous, SearchCandidateRanker.Rank(context, [exact, fuzzy]).Decision);
        Assert.Equal(exact.Identity, Exact([exact, fuzzy], context: context, raw: title + " (2023)").Identity);

        var official = Movie("1");
        var rawOnly = Movie("2", null) with { OfficialTitles = null };
        Assert.Equal("plausible-identity-collision", Exact([official, rawOnly]).Reason);

        var unknown = Movie("3", null);
        Assert.Equal(CandidateDecision.Accept, SearchCandidateRanker.Rank(Context(), [official, unknown]).Decision);
        Assert.Equal("plausible-identity-collision", Exact([official, unknown]).Reason);
    }

    [Fact]
    public void TypedExactDoesNotBorrowANameFromAnotherFamily()
    {
        var movie = Movie("1");
        var tvId = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        var tv = movie with { Identity = tvId,
            OfficialTitles = [new(movie.Title, tvId, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)] };
        Assert.Equal("exact-type-or-work-year-mismatch", Exact([tv]).Reason);
        Assert.Equal(movie.Identity, Exact([tv, movie]).Identity);
    }

    [Fact]
    public void SameIdentityAliasesAndDuplicateQueriesDoNotBecomeRivals()
    {
        var context = Context();
        var result = Exact([Movie("1"), Movie("1", title: "Different translation", alias: "Alpha")],
            context: context with { Queries = [context.Queries[0], context.Queries[0]] });
        Assert.Equal(ExactIdentityOutcome.Admissible, result.Outcome);
        Assert.Equal("1", Assert.Single(result.Contenders!).Id);
    }

    [Fact]
    public void OnlyAnOwnedOfficialAliasCanOpenTheExactPath()
    {
        var own = Movie("1", title: "Other", alias: "Alpha");
        var foreign = Movie("2", title: "Other") with { OfficialTitles = own.OfficialTitles, AlternativeTitles = ["Alpha"] };
        Assert.Equal(ExactIdentityOutcome.Admissible, Exact([own]).Outcome);
        Assert.Equal(ExactIdentityOutcome.ScoringAllowed, Exact([foreign]).Outcome);
    }

    [Fact]
    public void ExactCollisionsKeepUnknownYearsAndAreIndependentOfPoolOrder()
    {
        var rows = new[] { Movie("3", null), Movie("1"), Movie("2") };
        var first = Exact(rows);
        var second = Exact(rows.Reverse().ToArray());
        Assert.Equal(ExactIdentityOutcome.Abstain, first.Outcome);
        Assert.Equal("plausible-identity-collision", first.Reason);
        Assert.Equal(new[] { "1", "2", "3" }, first.Contenders!.Select(c => c.Id));
        Assert.Equal(first.Contenders, second.Contenders);
    }

    [Fact]
    public void WorkYearExcludesDistantKnownNeighborButKeepsNearbyAndIncompleteRecords()
    {
        Assert.Equal(ExactIdentityOutcome.Admissible, Exact([Movie("1"), Movie("2", 1989)]).Outcome);
        Assert.Equal("plausible-identity-collision", Exact([Movie("1"), Movie("2", 2022)]).Reason);
        Assert.Equal("plausible-identity-collision", Exact([Movie("1"), Movie("2", 1989), Movie("2", null)]).Reason);
        Assert.Equal("conflicting-provider-records", Exact([Movie("1"), Movie("1", 2021)]).Reason);
        Assert.Equal(ExactIdentityOutcome.Abstain, Exact([Movie("1", 2007)]).Outcome);
    }

    [Fact]
    public void SharedExternalIdDoesNotMergeDistinctMovieIdentities()
    {
        var external = new SearchIdentity("imdb", SearchMediaType.Movie, "tt1234567");
        Assert.Equal("conflicting-provider-records", Exact([
            Movie("1") with { KnownExternalIdentities = [external] },
            Movie("2", 1989) with { KnownExternalIdentities = [external] }]).Reason);
    }

    [Fact]
    public void CoverageAndManualProtectionTakePrecedenceOverAnAcceptingScore()
    {
        Assert.Equal(CandidateDecision.Accept, SearchCandidateRanker.Rank(Context(), [Movie("1")]).Decision);
        Assert.Equal("incomplete-candidate-coverage", Exact([Movie("1")], complete: false).Reason);
        foreach (var context in new[]
        {
            Context() with { IsLocked = true },
            Context() with { HasManualCorrection = true },
            Context() with { EstablishedIdentity = Movie("2").Identity }
        })
            Assert.Equal(ExactIdentityOutcome.PreserveExisting, Exact([Movie("1")], false, context).Outcome);
    }

    [Fact]
    public void VerifiedSeriesScopeSupportsTheProgrammeWithoutProvingAHypotheticalYear()
    {
        var id = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        var witness = new SearchIdentity("tvmaze", SearchMediaType.Series, "2");
        var row = new ProviderSearchCandidate(id, "Alpha", 2024, Season: 1, KnownExternalIdentities: [witness],
            OfficialTitles: [new("Alpha", id, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)],
            Television: new(id, true, null, CorroboratingIdentity: witness));
        var title = new TitleInterpretation("Alpha.2023.S01.FRENCH.1080p.WEB.x264-GRP");
        var context = new CandidateRankingContext([new("Alpha", 2023, CandidateYearEvidence.Hypothesis, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Serie, SearchMediaType.Series, Season: 1);
        ExactIdentityDecision Evaluate(ProviderSearchCandidate[] rows, params ExactPremiereEvidence[] proofs) =>
            ExactIdentityPolicy.Evaluate(title, context, rows, true, new(ContextualVideoDecision: true), premieres: proofs);

        Assert.Equal(id, Evaluate([row]).Identity);
        Assert.Equal(id, Evaluate([row], new ExactPremiereEvidence(id, witness, 2024)).Identity);
        Assert.Equal(ExactIdentityOutcome.Abstain, Evaluate([row], new ExactPremiereEvidence(id, witness, 2023)).Outcome);
        Assert.Equal(ExactIdentityOutcome.Abstain, Evaluate([row with { Season = null, Television = null }]).Outcome);

        var rival = id with { Id = "3" };
        Assert.Equal("plausible-identity-collision", Evaluate([row, new(rival, "Alpha", 2024,
            OfficialTitles: [new("Alpha", rival, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)])]).Reason);
        Assert.Equal(ExactIdentityOutcome.Abstain, ExactIdentityPolicy.Evaluate(title,
            context with { RssEvidence = new(1, 3, null, null, null) }, [row], true, new(ContextualVideoDecision: true)).Outcome);
    }

    [Fact]
    public void ParsedPrimaryMovieYearRemainsUsableWithoutATemporalObservation()
    {
        var title = new TitleInterpretation("Una_lucertola_con_la_pelle_di_donna_1971_multi_vff_1080p_hdlight_ac3_x264-fz");
        var interpretation = title.Read(UnifiedCategory.Film);
        Assert.Empty(interpretation.Temporal);
        var query = new SearchCandidate(interpretation.Parsed.TitleClean!, 1971, CandidateYearEvidence.Parsed, SearchCandidateOrigin.Primary);
        var context = new CandidateRankingContext([query], UnifiedCategory.Film, SearchMediaType.Movie);
        var id = new SearchIdentity("tmdb", SearchMediaType.Movie, "1");
        var candidate = new ProviderSearchCandidate(id, "Carole", 1971, OfficialTitles:
            [new(query.Title, id, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)]);
        var decision = ExactIdentityPolicy.Evaluate(title, context, [candidate], true, new(ContextualVideoDecision: true));
        Assert.True(decision.DirectVideo);
        Assert.Equal(id, decision.Identity);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(null, false)]
    public void DatedProgrammeUsesVerifiedSeasonRangeWithoutClaimingEpisodeIdentity(bool? withinSeason, bool expected)
    {
        var id = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        var context = new CandidateRankingContext([new("Alpha", 2024, CandidateYearEvidence.Hypothesis, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Serie, SearchMediaType.Series, Season: 2, Episode: 4);
        var candidate = new ProviderSearchCandidate(id, "Alpha", 2024, Season: 2, OfficialTitles:
            [new("Alpha", id, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)],
            Television: new(id, true, null, EpisodeWithinSeason: withinSeason));
        var title = new TitleInterpretation("Alpha.2024.S02E04.MULTi.1080p.WEB.x264-GRP");
        var decision = ExactIdentityPolicy.Evaluate(title, context, [candidate], true, new(ContextualVideoDecision: true));
        Assert.Equal(expected, decision.DirectVideo);
        Assert.Equal(expected ? id : null, decision.Identity);
    }

    [Fact]
    public void ScopedTitleCanAdmitThroughItsAlternateYearReading()
    {
        var winner = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        ProviderSearchCandidate Row(SearchIdentity owner, int year, bool? episode) => new(owner, "Alpha", year,
            Season: 1, Episode: episode == true ? 4 : null,
            OfficialTitles: [new("Alpha", owner, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)],
            Television: new(owner, true, episode));
        var context = new CandidateRankingContext([
            new("Alpha 2023", null, CandidateYearEvidence.None, SearchCandidateOrigin.Primary),
            new("Alpha", 2023, CandidateYearEvidence.Hypothesis, SearchCandidateOrigin.AmbiguousTrailingNumber)],
            UnifiedCategory.Serie, SearchMediaType.Series, Season: 1, Episode: 4);
        var decision = ExactIdentityPolicy.Evaluate(new("Alpha.2023.S01E04.VOF.2160p.WEB.x265-GRP"), context,
            [Row(winner, 2023, true), Row(winner with { Id = "2" }, 2015, null)], true, new(ContextualVideoDecision: true));
        Assert.True(decision.DirectVideo);
        Assert.Equal(winner, decision.Identity);
        Assert.Equal(1, decision.QueryIndex);
    }

    [Theory]
    [InlineData(UnifiedCategory.Film)]
    [InlineData(UnifiedCategory.Serie)]
    [InlineData(UnifiedCategory.Animation)]
    [InlineData(UnifiedCategory.Emission)]
    [InlineData(UnifiedCategory.Spectacle)]
    public void DirectVideoAdmissionUsesTheSamePositiveContractForLocalizedTitles(UnifiedCategory category)
    {
        var type = category is UnifiedCategory.Serie or UnifiedCategory.Emission ? SearchMediaType.Series : SearchMediaType.Movie;
        var winner = new SearchIdentity("tmdb", type, "1");
        ProviderSearchCandidate Row(SearchIdentity owner, int? year) => new(owner, "Alpha", year, OfficialTitles:
            [new("Original", owner, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle, "de"),
             new("Alpha", owner, ProviderTitleKind.Localized, ProviderTitleSource.SearchTitle, "fr-FR"),
             new("Alpha", owner, ProviderTitleKind.Localized, ProviderTitleSource.SearchTitle, "en-US")]);
        var context = new CandidateRankingContext([new("Alpha", 2023, CandidateYearEvidence.Parsed, SearchCandidateOrigin.Primary)], category, type,
            ConfirmedYear: 2023);
        var title = new TitleInterpretation("Alpha.(2023).FRENCH.1080p.WEB.x264-GRP");
        var policy = new CandidateRankingPolicy(ContextualVideoDecision: true);
        var decision = ExactIdentityPolicy.Evaluate(title, context, [Row(winner, 2023), Row(winner with { Id = "2" }, null)], true, policy);
        Assert.True(decision.DirectVideo);
        Assert.Equal(winner, decision.Identity);
        var collision = ExactIdentityPolicy.Evaluate(title, context, [Row(winner, 2023), Row(winner with { Id = "2" }, 2023)], true, policy);
        Assert.Equal(ExactIdentityOutcome.Abstain, collision.Outcome);
    }

    [Theory]
    [InlineData(2023, 2022, null, false, "1")]
    [InlineData(2022, 1982, 1996, false, "1")]
    [InlineData(2022, 2024, 1996, false, null)]
    [InlineData(2023, 2023, 1996, false, null)]
    [InlineData(2023, 1974, null, true, "1")]
    [InlineData(2023, 1974, null, false, null)]
    public void LocalizedOfficialFilmTitleUsesExactThenNearYear(
        int leadYear, int rivalYear, int? thirdYear, bool supportingClaim, string? winner)
    {
        var lead = new SearchIdentity("tmdb", SearchMediaType.Movie, "1");
        ProviderSearchCandidate Row(string id, int? year)
        {
            var owner = lead with { Id = id };
            return new(owner, "Alpha", year, OfficialTitles:
                [new("Original", owner, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle),
                 new("Alpha", owner, ProviderTitleKind.Localized, ProviderTitleSource.SearchTitle, "fr-FR")]);
        }
        ProviderSearchCandidate[] rows = [Row("1", leadYear), Row("2", rivalYear), Row("3", thirdYear)];
        if (thirdYear is null && leadYear == 2023 && rivalYear == 2022)
            rows = rows[..2];
        var context = new CandidateRankingContext([new("Alpha", 2023, CandidateYearEvidence.Parsed, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Film, SearchMediaType.Movie, RssEvidence: supportingClaim ? new(1, 1, null, null, null) : null);
        var decision = ExactIdentityPolicy.Evaluate(new("Alpha.(2023).FRENCH.1080p.WEB.x264-GRP"),
            context, rows, true, new(ContextualVideoDecision: true));
        Assert.Equal(winner, decision.Identity?.Id);
        if (winner is not null && leadYear != 2023)
            Assert.Equal("qualified-near-year-exact-identity", decision.Reason);
        var conflict = ExactIdentityPolicy.Evaluate(new("Alpha.(2023).FRENCH.1080p.WEB.x264-GRP"),
            context, [.. rows, Row("1", leadYear + 1)], true, new(ContextualVideoDecision: true));
        Assert.Equal("conflicting-provider-records", conflict.Reason);
    }

    [Theory]
    [InlineData(2022, true)]
    [InlineData(2023, false)]
    [InlineData(null, false)]
    public void QualifiedMovieYearTakesPriorityOverOnlyAdjacentDatedRivals(int? rivalYear, bool accepted)
    {
        var winner = new SearchIdentity("tmdb", SearchMediaType.Movie, "1");
        ProviderSearchCandidate Row(SearchIdentity id, int? year) => new(id, "Alpha", year,
            OfficialTitles: [new("Alpha", id, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)]);
        var context = new CandidateRankingContext([new("Alpha", 2023, CandidateYearEvidence.Parsed, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Film, SearchMediaType.Movie);
        var decision = ExactIdentityPolicy.Evaluate(new("Alpha.(2023).FRENCH.1080p.BluRay.x264-GRP"), context,
            [Row(winner, 2023), Row(winner with { Id = "2" }, rivalYear)],
            true, new(ContextualVideoDecision: true));
        Assert.Equal(accepted ? winner : null, decision.Identity);
    }

    [Theory]
    [InlineData(2022, 1, true, true, true)]
    [InlineData(2023, 1, true, true, false)]
    [InlineData(null, 1, true, true, false)]
    [InlineData(2022, 2, true, true, false)]
    [InlineData(2022, 1, false, true, false)]
    [InlineData(2022, 1, true, false, false)]
    public void RssAndVerifiedSeasonDiscriminateOnlyAnObservedDifferentPremiere(
        int? rivalYear, int claim, bool season, bool linkAgrees, bool accepted)
    {
        var winner = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        var rival = winner with { Id = "2" };
        ProviderSearchCandidate Row(SearchIdentity identity, int? year, bool? verified, string imdb) =>
            new(identity, "Alpha", year, Season: verified == true ? 1 : null,
                KnownExternalIdentities: [new("imdb", SearchMediaType.Series, imdb)],
                OfficialTitles: [new("Alpha", identity, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)],
                Television: new(identity, verified, null));
        var context = new CandidateRankingContext([new("Alpha", 2023, CandidateYearEvidence.Hypothesis, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Serie, SearchMediaType.Series, Season: 1, RssEvidence: new(1, claim, null, "tt1234567", null));
        var result = ExactIdentityPolicy.Evaluate(new("Alpha.2023.S01.FRENCH.1080p.WEB.x264-GRP"), context,
            [Row(winner, 2023, season ? true : null, linkAgrees ? "tt1234567" : "tt1234568"),
             Row(rival, rivalYear, true, "tt9876543")], true, new(ContextualVideoDecision: true));
        Assert.Equal(accepted ? winner : null, result.Identity);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public void UndatedExactProgrammeRequiresCoverageAndNoHomonym(bool complete, bool homonym, bool accepted)
    {
        var winner = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        ProviderSearchCandidate Row(SearchIdentity id) => new(id, "H", 1998,
            OfficialTitles: [new("H", id, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)]);
        var context = new CandidateRankingContext([new("H", null, CandidateYearEvidence.None, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Serie, SearchMediaType.Series);
        var decision = ExactIdentityPolicy.Evaluate(new("H.iNTEGRALE.FRENCH.576p.DVDRip.x264-SLM"), context,
            homonym ? [Row(winner), Row(winner with { Id = "2" })] : [Row(winner)], complete, new(ContextualVideoDecision: true));
        Assert.Equal(accepted ? winner : null, decision.Identity);
    }

    [Theory]
    [InlineData(2015, true, true, true)]
    [InlineData(2023, true, true, false)]
    [InlineData(2022, true, true, false)]
    [InlineData(null, true, true, false)]
    [InlineData(2015, false, true, false)]
    [InlineData(2015, true, false, false)]
    public void FirstSeasonPremiereCanDiscriminateDistantHomonymsWithoutRss(
        int? rivalYear, bool verifiedSeason, bool complete, bool accepted)
    {
        var winner = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        ProviderSearchCandidate Row(SearchIdentity id, int? year, bool? season) =>
            new(id, "Alpha", year, Season: season == true ? 1 : null,
                OfficialTitles: [new("Alpha", id, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)],
                Television: new(id, season, null));
        var context = new CandidateRankingContext([new("Alpha", 2023, CandidateYearEvidence.Hypothesis, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Serie, SearchMediaType.Series, Season: 1);
        var result = ExactIdentityPolicy.Evaluate(new("Alpha.2023.S01.FRENCH.1080p.WEB.x264-GRP"), context,
            [Row(winner, 2023, verifiedSeason ? true : null), Row(winner with { Id = "2" }, rivalYear, true)],
            complete, new(ContextualVideoDecision: true));
        Assert.Equal(accepted ? winner : null, result.Identity);
        if (accepted) Assert.True(result.DirectVideo);
    }

    [Theory]
    [InlineData(null, false, true)]
    [InlineData(2023, false, false)]
    [InlineData(2022, true, false)]
    public void ContextualMarginRequiresEpisodeProofAndKeepsCompetitiveSeriesRivals(int? rivalYear, bool rivalEpisode, bool accepted)
    {
        var id = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        ProviderSearchCandidate Row(SearchIdentity identity, int? year, bool verified) =>
            new(identity, "Alpha", year, Season: verified ? 1 : null, Episode: verified ? 2 : null,
                OfficialTitles: [new("Alpha", identity, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)],
                Television: verified ? new(identity, true, true) : null);
        var context = new CandidateRankingContext([new("Alpha", 2023, CandidateYearEvidence.Hypothesis, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Serie, SearchMediaType.Series, Season: 1, Episode: 2);
        var result = ExactIdentityPolicy.Evaluate(new("Alpha.2023.S01E02.FRENCH.1080p.WEB.x264-GRP"), context,
            [Row(id, 2023, true), Row(id with { Id = "2" }, rivalYear, rivalEpisode)], true, new(ContextualVideoDecision: true));
        Assert.Equal(accepted ? id : null, result.Identity);
        Assert.Equal(accepted ? "qualified-exact-year-discriminates" : "plausible-identity-collision", result.Reason);
    }

    [Fact]
    public void TvHypothesisRequiresAnObservedEqualPremiereFromTheVerifiedOtherCatalogue()
    {
        var id = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        var witness = new SearchIdentity("tvmaze", SearchMediaType.Series, "2");
        var row = new ProviderSearchCandidate(id, "L’Impératrice", 2022, KnownExternalIdentities: [witness],
            OfficialTitles: [new("L’Impératrice", id, ProviderTitleKind.Localized, ProviderTitleSource.SearchTitle)],
            Television: new(id, null, null, CorroboratingIdentity: witness));
        var title = new TitleInterpretation("L.Imperatrice.2022.INTEGRALE.VFF.1080p.WEBRip");
        var context = new CandidateRankingContext([new("L Imperatrice", 2022, CandidateYearEvidence.Hypothesis, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Serie, SearchMediaType.Series);
        ExactIdentityDecision Evaluate(ProviderSearchCandidate[] rows, params ExactPremiereEvidence[] proofs) =>
            ExactIdentityPolicy.Evaluate(title, context, rows, true, premieres: proofs);
        Assert.Equal(ExactIdentityOutcome.Abstain, Evaluate([row, row]).Outcome);
        Assert.Equal(ExactIdentityOutcome.Abstain, Evaluate([row], new ExactPremiereEvidence(id, witness, 2021)).Outcome);
        Assert.Equal(ExactIdentityOutcome.Abstain, Evaluate([row], new ExactPremiereEvidence(id, id, 2022)).Outcome);
        Assert.Equal(ExactIdentityOutcome.Admissible, Evaluate([row], new ExactPremiereEvidence(id, witness, 2022), new ExactPremiereEvidence(id, witness, 2022)).Outcome);
        Assert.Equal(ExactIdentityOutcome.Abstain, Evaluate([row], new ExactPremiereEvidence(id, witness, 2022), new ExactPremiereEvidence(id, witness, 2021)).Outcome);

        var rival = id with { Id = "3" };
        Assert.Equal("plausible-identity-collision", Evaluate([row, new(rival, row.Title,
            OfficialTitles: [new(row.Title, rival, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)])],
            new ExactPremiereEvidence(id, witness, 2022)).Reason);
        Assert.Equal(ExactIdentityOutcome.Abstain, Exact([row], context: context with { Season = 2 }, raw: title.Raw).Outcome);
    }

    [Fact]
    public void PlatformAndEditionVetoesRemainBinding()
    {
        var identity = new SearchIdentity("igdb", SearchMediaType.Game, "1");
        var row = new ProviderSearchCandidate(identity, "Alpha",
            OfficialTitles: [new("Alpha", identity, ProviderTitleKind.Original, ProviderTitleSource.ProviderTitles)],
            Game: new(identity, true, "deluxe", []));
        var context = Context(year: null) with { Category = UnifiedCategory.JeuWindows, ExpectedMediaType = SearchMediaType.Game, GameEdition = "deluxe" };
        Assert.Equal(ExactIdentityOutcome.Admissible, Exact([row], context: context, raw: "Alpha Deluxe Edition").Outcome);
        Assert.Equal(ExactIdentityOutcome.Abstain, Exact([row with { Game = row.Game! with { Pc = false } }], context: context).Outcome);
        Assert.Equal(ExactIdentityOutcome.Abstain, Exact([row], context: context with { GameEdition = "ultimate" }).Outcome);
    }

    [Fact]
    public void LocalReleaseYearDoesNotBecomeOriginalAndNumericTitleHasItsVeto()
    {
        Assert.Equal(ExactIdentityOutcome.Abstain, Exact([Movie("1", 1963)], context: Context(year: 1963),
            raw: "Alpha sortie française 1963").Outcome);
        Assert.Equal(ExactIdentityOutcome.Abstain, Exact([Movie("1", 1998, "23")], context: Context("23", 1998),
            raw: "23.1998.CUSTOM.GERMAN.1080p").Outcome);
    }
}
