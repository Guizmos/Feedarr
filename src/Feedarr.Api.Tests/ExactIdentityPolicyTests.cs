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
