using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class MatchingFamilyPolicyTests
{
    private static CandidateRankingContext Context(UnifiedCategory category, SearchMediaType type, int? year = null)
        => new([new("Alpha", year, year.HasValue ? CandidateYearEvidence.Parsed : CandidateYearEvidence.None,
            SearchCandidateOrigin.Primary)], category, type);

    private static (CandidateRankingResult Scores, ExactIdentityDecision Exact, FamilyDecision Family) Compare(
        string raw, CandidateRankingContext context, ProviderSearchCandidate[] rows, bool complete = true, RoutingQualification? routing = null)
    {
        var title = new TitleInterpretation(raw);
        var evidence = new MatchingEvidenceVector();
        evidence.RecordInput(title, context, complete, routing);
        var scored = SearchCandidateRanker.RankRaw(context, rows, evidence: evidence);
        var exact = ExactIdentityPolicy.Evaluate(title, context, rows, complete);
        evidence.RecordOutcome(scored, exact, null);
        return (scored, exact, MatchingFamilyPolicy.Decide(title, context, scored, exact, evidence.Read(), routing));
    }

    private static ProviderSearchCandidate Candidate(string provider, SearchMediaType type, bool official = false, int? year = null)
    {
        var identity = new SearchIdentity(provider, type, "1");
        return new(identity, "Alpha", year, OfficialTitles: official ?
            [new("Alpha", identity, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)] : null);
    }

    [Theory]
    [InlineData(UnifiedCategory.Film, "Film")]
    [InlineData(UnifiedCategory.Animation, "Film")]
    [InlineData(UnifiedCategory.Spectacle, "UnitaryShow")]
    public void FilmAndUnitaryShowsUseOwnedTitleAndWorkYear(UnifiedCategory category, string scope)
    {
        var context = Context(category, SearchMediaType.Movie, 2024);
        var movie = Candidate("tmdb", SearchMediaType.Movie, true, 2024);
        var positive = Compare("Alpha (2024).WEB.1080p", context, [movie]);
        Assert.Equal(ExactIdentityOutcome.Admissible, positive.Exact.Outcome);
        Assert.Equal(CandidateDecision.Accept, positive.Family.Decision);
        Assert.Equal(scope, positive.Family.Scope.ToString());

        var missing = Compare("Alpha (2024).WEB.1080p", context, [movie with { OfficialTitles = null }]);
        Assert.Equal(CandidateDecision.Accept, missing.Scores.Decision);
        Assert.Equal(CandidateDecision.Ambiguous, missing.Family.Decision);
        Assert.Contains(missing.Family.Checks, c => c.Requirement == "official-title-or-release-identity" && c.State == FamilyCheckState.Unresolved);
    }

    [Theory]
    [InlineData(UnifiedCategory.Serie, "Series")]
    [InlineData(UnifiedCategory.Emission, "Programme")]
    [InlineData(UnifiedCategory.Spectacle, "RecurringShow")]
    public void TvRequiresVerifiedEpisodeOnlyWhenRequested(UnifiedCategory category, string scope)
    {
        var context = Context(category, SearchMediaType.Series) with { Season = 2, Episode = 3 };
        var show = Candidate("tmdb", SearchMediaType.Series, true);
        show = show with { Season = 2, Episode = 3, Television = new(show.Identity, true, true) };
        var complete = Compare("Alpha.S02E03.WEB.1080p", context, [show]);
        Assert.Equal(CandidateDecision.Accept, complete.Family.Decision);
        Assert.Equal(scope, complete.Family.Scope.ToString());
        Assert.Contains(complete.Family.Checks, c => c.Requirement == "verified-broadcast-date" && c.State == FamilyCheckState.NotApplicable);

        var partialContext = Context(category, SearchMediaType.Series, 2024) with { Season = 2, Episode = 3 };
        var partial = Compare("Alpha.S02E03.WEB.1080p", partialContext, [show with { OfficialTitles = null, Television = null, Year = 2024 }]);
        Assert.Equal(CandidateDecision.Accept, partial.Scores.Decision);
        Assert.Equal("family-verified-season-missing", partial.Family.Reason);
    }

    [Fact]
    public void CapturedRouteCanSequesterAVideoProposal()
    {
        var context = Context(UnifiedCategory.Spectacle, SearchMediaType.Movie, 2024);
        var movie = Candidate("tmdb", SearchMediaType.Movie, true, 2024);
        var route = new RoutingQualification(UnifiedCategory.Spectacle, "movie", [], "video", "recurring_programme",
            "tv", null, "search", "fixture", RoutingConfidence.Contextual, [], []);
        var result = Compare("Alpha (2024).WEB.1080p", context, [movie], routing: route);
        Assert.Equal(ExactIdentityOutcome.Admissible, result.Exact.Outcome);
        Assert.Equal("family-qualified-video-route-contradictory", result.Family.Reason);
    }

    [Fact]
    public void AnimeFormatAndStructureAreScoped()
    {
        var context = Context(UnifiedCategory.Anime, SearchMediaType.Anime, 2024);
        var anime = Candidate("jikan", SearchMediaType.Anime, year: 2024);
        anime = anime with { Anime = new(anime.Identity, "Movie", 1, null, null, false, []) };
        var movie = Compare("Alpha (2024)", context, [anime]);
        Assert.Equal(CandidateDecision.Accept, movie.Family.Decision);
        Assert.Contains(movie.Family.Checks, c => c.Requirement == "anime-episode" && c.State == FamilyCheckState.NotApplicable);
        var incompatible = Compare("Alpha.S01E01", context with { AnimeFormat = "TV", Episode = 1 }, [anime]);
        Assert.NotEqual(CandidateDecision.Accept, incompatible.Family.Decision);

        var tv = anime with { Episode = 3, Season = 2, Anime = new(anime.Identity, "TV", 12, null, 2, true, []) };
        Assert.Equal(CandidateDecision.Accept,
            Compare("Alpha.S02E03", context with { AnimeFormat = "TV", Season = 2, Episode = 3 }, [tv]).Family.Decision);
    }

    [Theory]
    [InlineData("Alpha Deluxe Edition", "deluxe", null)]
    [InlineData("Alpha Remake", "remake", "Remake")]
    [InlineData("Alpha Remaster", "remaster", "Remaster")]
    [InlineData("[DLC: Alpha]", "dlc", "DLC")]
    public void GameEditionAndStandaloneContentMustSurviveTheSearchContext(string raw, string edition, string? kind)
    {
        var context = Context(UnifiedCategory.JeuWindows, SearchMediaType.Game, 2024);
        var game = Candidate("igdb", SearchMediaType.Game, year: 2024);
        var claimedEdition = edition is "remake" or "remaster" ? null : edition;
        game = game with { Game = new(game.Identity, true, claimedEdition, [], kind) };

        Assert.Equal(CandidateDecision.Accept, Compare(raw, context with { GameEdition = edition }, [game]).Family.Decision);
        var bare = game with { Game = new(game.Identity, true, null, []) };
        Assert.Equal("family-game-edition-context-unresolved", Compare(raw, context, [bare]).Family.Reason);
    }

    [Fact]
    public void PortAndIncludedDlcAreNotPlatformOrEditionProofs()
    {
        var context = Context(UnifiedCategory.JeuWindows, SearchMediaType.Game, 2024);
        var game = Candidate("igdb", SearchMediaType.Game, year: 2024);
        game = game with { Game = new(game.Identity, true, null, [], "Port") };
        var result = Compare("Alpha Port Switch 2 DLCs", context, [game]);
        Assert.Equal(CandidateDecision.Accept, result.Family.Decision);
        Assert.Contains(result.Family.Checks, c => c.Requirement == "game-edition-or-content" && c.State == FamilyCheckState.NotApplicable);
        var missing = Compare("Alpha Port Switch 2 DLCs", context, [game with { Game = game.Game! with { Pc = null } }]);
        Assert.NotEqual(CandidateDecision.Accept, missing.Family.Decision);
    }

    [Fact]
    public void AudioArtistAndPublicationFormRemainBinding()
    {
        var context = Context(UnifiedCategory.Audio, SearchMediaType.Audio) with { AudioArtist = "Artist", AudioKind = "album" };
        var audio = Candidate("musicbrainz", SearchMediaType.Audio);
        audio = audio with { Audio = new(audio.Identity, "Artist", "album", null) };
        var positive = Compare("Artist - Alpha", context, [audio]);
        Assert.Equal(CandidateDecision.Accept, positive.Family.Decision);
        Assert.Contains(positive.Family.Checks, c => c.Requirement == "audio-edition" && c.State == FamilyCheckState.NotApplicable);
        Assert.NotEqual(CandidateDecision.Accept,
            Compare("Artist - Alpha", context, [audio with { Audio = audio.Audio! with { Kind = "track" } }]).Family.Decision);
    }

    [Fact]
    public void PrintRequiresAClaimAtTheRightScope()
    {
        var context = Context(UnifiedCategory.Book, SearchMediaType.Book, 2024);
        var book = Candidate("openlibrary", SearchMediaType.Book, year: 2024);
        book = book with { Print = new(book.Identity, "work", ["Author"], [], null, null, null, null, null) };
        var underspecified = Compare("Alpha (2024)", context, [book]);
        Assert.Equal(CandidateDecision.Accept, underspecified.Scores.Decision);
        Assert.Equal("family-print-discriminator-missing", underspecified.Family.Reason);
        Assert.Equal(CandidateDecision.Accept, Compare("Alpha (2024)", context with { PrintAuthor = "Author" }, [book]).Family.Decision);
        Assert.NotEqual(CandidateDecision.Accept, Compare("Alpha (2024)", context with { PrintIsbn = "123" }, [book]).Family.Decision);
        var edition = book with { Print = book.Print! with { Scope = "edition", Isbns = ["123"], Language = "fr" } };
        Assert.Equal(CandidateDecision.Accept,
            Compare("Alpha (2024)", context with { PrintIsbn = "123", PrintLanguage = "fr" }, [edition]).Family.Decision);

        var comic = Candidate("comicvine", SearchMediaType.Comic, year: 2024);
        comic = comic with { Print = new(comic.Identity, "issue", [], [], null, "2", null, "Alpha", null) };
        Assert.Equal(CandidateDecision.Accept, Compare("Alpha #2", Context(UnifiedCategory.Comic, SearchMediaType.Comic)
            with { PrintScope = "issue", PrintNumber = "2" }, [comic]).Family.Decision);
    }

    [Fact]
    public void ExactCollisionCoverageAndExistingIdentityTakePrecedence()
    {
        var context = Context(UnifiedCategory.JeuWindows, SearchMediaType.Game, 2024);
        var a = Candidate("igdb", SearchMediaType.Game, true, 2024);
        a = a with { Game = new(a.Identity, true, null, []) };
        var bId = a.Identity with { Id = "2" };
        var b = a with { Identity = bId, Year = null, Game = new(bId, true, null, []),
            OfficialTitles = [new("Alpha", bId, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)] };
        foreach (var rows in new[] { new[] { a, b }, new[] { b, a } })
        {
            var collision = Compare("Alpha (2024)", context, rows);
            Assert.Equal(CandidateDecision.Accept, collision.Scores.Decision);
            Assert.Equal("plausible-identity-collision", collision.Family.Reason);
            Assert.Null(collision.Family.Identity);
        }
        Assert.Equal("incomplete-candidate-coverage", Compare("Alpha (2024)", context, [a], complete: false).Family.Reason);
        Assert.Equal(ExactIdentityOutcome.PreserveExisting, Compare("Alpha (2024)", context with { HasManualCorrection = true }, [a]).Exact.Outcome);
    }
}
