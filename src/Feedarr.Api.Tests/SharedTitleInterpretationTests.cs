using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class SharedTitleInterpretationTests
{
    [Fact]
    public void QueryAndRoutingShareTheCategorizedReadingWithoutMutatingIt()
    {
        const string raw = "  Comedy.Class.Par.Eric.Et.Ramzy.S02.VFF.1080p.WEB.EAC3.5.1.H265-TFA  ";
        var title = new TitleInterpretation(raw);
        var row = new ReleaseForPoster { Title = raw, CategoryIds = "2020,102080", MediaType = "movie" };
        var route = PosterFetchService.InspectRouting(row, UnifiedCategory.Spectacle, title);
        var series = title.Read(UnifiedCategory.Serie);
        Assert.Equal("tv", route.ProviderSearchType);
        Assert.Equal("movie", route.ParsedType);
        Assert.Same(series, title.Read(UnifiedCategory.Serie));
        var query = Assert.Single(SearchCandidateGenerator.Generate(new(raw, UnifiedCategory.Serie), title));
        Assert.Equal("Comedy Class Par Eric Et Ramzy", query.Title);
        var span = Assert.Single(series.Segments, s => s.Kind == "title");
        Assert.Equal("Comedy.Class.Par.Eric.Et.Ramzy", raw.Substring(span.Start, span.Length));
    }

    [Fact]
    public void CalendarQueryDoesNotEraseCachedSeasonOrEpisode()
    {
        const string raw = "66.minutes.S2026E13.22.11.2026.FRENCH.1080p.WEB.AAC.2.0.H264-BYOR";
        var title = new TitleInterpretation(raw);
        var broadcast = title.Read(UnifiedCategory.Emission);
        var query = TelevisionSearchInput.Parse(title);
        Assert.Null(query.Season);
        Assert.Null(query.Episode);
        Assert.Equal(2026, broadcast.Parsed.Season);
        Assert.Equal(13, broadcast.Parsed.Episode);
        Assert.Contains(broadcast.Temporal, o => o.Interpretations[0].Role == TemporalRole.CalendarSeason);
        Assert.Equal("2026-11-22", query.AirDate);
    }

    [Fact]
    public void AChangedRawTitleCannotReuseAnOlderReading()
    {
        var interpretation = new TitleInterpretation("Blade.Runner.2049.2017.VFF.1080p.BluRay.x264");
        Assert.Equal(2017, interpretation.Read(UnifiedCategory.Film).Parsed.Year);
        var query = Assert.Single(SearchCandidateGenerator.Generate(
            new("23.1998.CUSTOM.GERMAN.MULTI.VFi.1080p.BluRay.HDLight.AC3.x264.mkv", UnifiedCategory.Film),
            interpretation));
        Assert.Equal("23", query.Title);
        Assert.Equal(1998, query.Year);
    }

    [Theory]
    [InlineData("The.Americans.2013.VFF.1080p.WEBRip.EAC3.5.1.AV1-TEAM")]
    [InlineData("Mayans.MC.2018.INTEGRALE.VFF.1080p.WEBRip.x265-TEAM")]
    public void SharedTemporalEvidenceDoesNotPromoteLegacyHypotheses(string raw)
    {
        var title = new TitleInterpretation(raw);
        var query = SearchCandidateGenerator.Generate(new(raw, UnifiedCategory.Serie), title)[0];
        Assert.Equal(CandidateYearEvidence.Hypothesis, query.YearEvidence);
        Assert.Contains(title.Read(UnifiedCategory.Serie).Temporal, o =>
            o.Interpretations.Any(i => i.Role == TemporalRole.WorkYearHypothesis));
    }

    [Fact]
    public void IdentityGuardStillSuppressesQueryGeneration()
    {
        const string raw = "Film.2019.VFF.1080p.BluRay.x264";
        var title = new TitleInterpretation(raw);
        Assert.Empty(SearchCandidateGenerator.Generate(new(raw, UnifiedCategory.Film, HasEstablishedExternalIdentity: true), title));
        Assert.Empty(SearchCandidateGenerator.Generate(new(raw, UnifiedCategory.Film, HasManualCorrection: true), title));
    }
}
