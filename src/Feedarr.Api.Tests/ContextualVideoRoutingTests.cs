using Dapper;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;

namespace Feedarr.Api.Tests;

public sealed class ContextualVideoRoutingTests
{
    [Theory]
    [InlineData("Comedy.Class.Par.Eric.Et.Ramzy.S02.VFF.1080p.WEB.EAC3.5.1.H265-TFA")]
    [InlineData("Jamel.Comedy.Club.S15.VFF.2160p.WEB.EAC3.2.0.H265-UKDTV")]
    public void RecurringSpectacleWithContextQualifiesForTvSearch(string raw)
    {
        var row = new ReleaseForPoster { Title = raw, CategoryIds = "2020,102080", MediaType = "movie",
            UnifiedCategory = nameof(UnifiedCategory.Spectacle) };
        var route = PosterFetchService.InspectRouting(row, UnifiedCategory.Spectacle);
        Assert.Equal("movie", route.ParsedType);
        Assert.Equal(new[] { 2000 }, route.StandardFamilies);
        Assert.Equal("video", route.CatalogueFamily);
        Assert.Equal("recurring_programme", route.ProposedWorkType);
        Assert.Null(route.PreviousSearchType);
        Assert.Equal("tv", route.ProviderSearchType);
        Assert.Contains("episodic_scope_against_movies_category", route.Contradictions);
        Assert.Null(LocalIdentityReuse.Scope(row));
    }

    [Theory]
    [InlineData("Gala.S02", "2020")]
    [InlineData("Gala.S02.VFF.1080p.BluRay.x265-TEAM", "2020")]
    [InlineData("Gala.S02.VFF.1080p.WEB.x265-TEAM", "2020,5020")]
    [InlineData("Gala.S02.VFF.1080p.WEB.x265-TEAM", "4020")]
    [InlineData("Gala.S02E10.1080p.WEB.x265-TEAM", "2020")]
    [InlineData("Gala.S01.VFF.1080p.WEB.x265-TEAM", "2020")]
    public void WeakOrConflictingSpectacleStaysUnresolved(string title, string ids)
        => Assert.Null(PosterFetchService.ResolveVideoType(
            new ReleaseForPoster { Title = title, CategoryIds = ids }, UnifiedCategory.Spectacle));

    [Theory]
    [InlineData(UnifiedCategory.Film)]
    [InlineData(UnifiedCategory.Animation)]
    [InlineData(UnifiedCategory.Autre)]
    public void IsolatedSeasonEpisodeDoesNotProveVideoNamespace(UnifiedCategory category)
        => Assert.Null(PosterFetchService.ResolveVideoType(new ReleaseForPoster { Title = "Show.S02E10" }, category));

    [Theory]
    [InlineData(UnifiedCategory.Film, "Sacrifice.S02E10.MULTi.1080p.WEB.EAC3.5.1.H265-GL0P", "906", "series", "tv", null)]
    [InlineData(UnifiedCategory.Animation, "Dragon.Ball.Super.Beerus.S01E07.SUBFRENCH.1080p.CR.WEB-DL.AAC2.0.H.264-Tsundere-Raws", "2000", "series", "tv", "animation")]
    [InlineData(UnifiedCategory.Animation, "Film.2019.1080p.BluRay.x264", "2040", "film", "movie", "animation")]
    [InlineData(UnifiedCategory.Anime, "Show.[Movie].1080p.BluRay.x264", "2040", "film", "anime", "Movie")]
    [InlineData(UnifiedCategory.Film, "Interviews.[DOC].2023.1080p.WEB.x264", "2020", "film", "movie", "documentary")]
    [InlineData(UnifiedCategory.Spectacle, "Kokoriko.2023.VFF.1080p.WEB.EAC3.2.0.x264-MELLOWMAN", "2020", "standalone_spectacle_candidate", "movie", "spectacle")]
    public void FormAndProviderNamespaceAreSeparate(UnifiedCategory category, string raw,
        string ids, string workType, string route, string? form)
    {
        var result = PosterFetchService.InspectRouting(new ReleaseForPoster { Title = raw, CategoryIds = ids }, category);
        Assert.Equal(workType, result.ProposedWorkType);
        Assert.Equal(route, result.ProviderSearchType);
        Assert.Equal(form, result.Form);
    }

    [Theory]
    [InlineData("Gran_Turismo_6_PC.[PORTAGE.PS3]", "console_port", "windows_and_console", null, "unspecified")]
    [InlineData("Astro.Bot.v01.019.000.RECOMPiLED.WIN.FRENCH.MULTi29-ElAmigos", "recompiled", "windows", null, "unspecified")]
    [InlineData("Game.Deluxe.Edition.v1.4.incl.2.DLC", "unspecified", null, "deluxe", "included_dlcs")]
    [InlineData("DLC: Game - Expansion Title", "unspecified", null, null, "dlc")]
    public void GamesDescribeScopeWithoutChangingProviderRoute(string raw, string origin, string? platform, string? edition, string content)
    {
        var route = PosterFetchService.InspectRouting(new ReleaseForPoster { Title = raw }, UnifiedCategory.JeuWindows);
        Assert.Equal("games", route.CatalogueFamily);
        Assert.Equal("game", route.ProviderSearchType);
        Assert.Equal(origin, route.PlatformOrigin);
        Assert.Equal(platform, route.PlatformClaim);
        Assert.Equal(edition, route.Edition);
        Assert.Equal(content, route.Content);
    }

    [Fact]
    public async Task MoviesClassifiedRomCollectionNeverQueriesOneFilmOrGame()
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit,
            tmdbResponse: (_, _) => throw new InvalidOperationException("No search expected"));
        var id = rig.IngestRelease("Nintendo-DS.ROMs.Set.selection.2026.MULTi-B10B", UnifiedCategory.Film);
        var row = rig.GetReleaseForPoster(id)!;
        var route = PosterFetchService.InspectRouting(row, UnifiedCategory.Film);
        Assert.Equal("rom_collection", route.ProposedWorkType);
        Assert.Equal("abstain", route.Decision);
        Assert.Null(LocalIdentityReuse.Scope(row));
        var result = await rig.FetchAsync(id);
        Assert.Equal(422, result.StatusCode);
        Assert.Empty(rig.TmdbSearchRequests);
        Assert.Empty(rig.IgdbSearchRequests);
        Assert.Equal("Film", rig.GetReleaseForPoster(id)!.UnifiedCategory);
        Assert.Equal("movie", PosterFetchService.ResolveVideoType(
            new ReleaseForPoster { Title = "The.ROM.Set.Story.2020.VFF.1080p.BluRay.x264" }, UnifiedCategory.Film));
        Assert.Equal("movie", PosterFetchService.ResolveVideoType(
            new ReleaseForPoster { Title = "Nintendo.ROM.Collection.Story.2020.VFF.1080p.BluRay.x264" }, UnifiedCategory.Film));
    }

    [Fact]
    public async Task RecoveredSpectacleEntersTheExistingTvCollectorWithoutChangingCategory()
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit,
            tmdbResponse: (request, _) =>
            {
                Assert.DoesNotContain("/movie/", request.RequestUri!.AbsolutePath);
                return Task.FromResult<HttpResponseMessage?>(null);
            });
        var id = rig.IngestRelease("Show.Tvmaze.Hit.S02.VFF.1080p.WEB.EAC3.5.1.H265-GRP", UnifiedCategory.Spectacle);
        using (var conn = rig.Database.Open())
            conn.Execute("UPDATE releases SET category_id=102080, std_category_id=2020, category_ids='2020,102080' WHERE id=@id", new { id });

        await rig.FetchAsync(id);

        Assert.NotEmpty(rig.TmdbSearchRequests);
        Assert.All(rig.TmdbSearchRequests, uri => Assert.EndsWith("/search/tv", uri.AbsolutePath));
        Assert.Equal("Spectacle", rig.GetReleaseForPoster(id)!.UnifiedCategory);
    }

    [Theory]
    [InlineData("Jamel.Comedy.Club.S15.VFF.2160p.WEB.EAC3.2.0.H265-UKDTV", "movie", null)]
    [InlineData("Nintendo-SNES.ROMs.Set.selection.2026.MULTi-B10B", "movie", "tmdb")]
    public void ExistingIdentityIsNotReopened(string raw, string type, string? manual)
    {
        var row = new ReleaseForPoster { Title = raw, TmdbMediaType = type, TmdbId = 99, ManualMatchProvider = manual, CategoryIds = "2020" };
        var route = PosterFetchService.InspectRouting(row, UnifiedCategory.Spectacle);
        Assert.Equal("preserve_identity", route.Decision);
        Assert.Null(route.ProviderSearchType);
        Assert.Equal(type, route.EstablishedSearchType);
        Assert.Equal(99, row.TmdbId);
    }
}
