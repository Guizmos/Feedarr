using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class TitleParserEpisodicIdentityYearTests
{
    [Theory]
    [InlineData("Fear.the.Walking.Dead.2015.S08.COMPLETE.MULTi.VFF.1080p.AMZN.WEB.DDP5.1.H264-BYOR")]
    [InlineData("Fear.the.Walking.Dead.2015.S08.INTEGRALE")]
    [InlineData("Fear.the.Walking.Dead.2015.S08INTÉGRALE.1080p.WEB.H264-TEAM")]
    [InlineData("Fear.the.Walking.Dead.2015-S08.INTEGRALE")]
    [InlineData("Fear.the.Walking.Dead.2015.S08-S09")]
    [InlineData("Fear.the.Walking.Dead.2015.S08.1080p.WEB.H264-BYOR")]
    public void Parse_SeasonPackProjectsYearWithoutPromotingItToAConfirmedPremiere(string raw)
    {
        var (parsed, temporal) = new TitleParser().ParseWithTemporalEvidence(raw, UnifiedCategory.Serie);
        Assert.Equal("Fear the Walking Dead", parsed.TitleClean);
        Assert.Equal(2015, parsed.Year);
        Assert.Equal(8, parsed.Season);
        Assert.Null(parsed.Episode);
        Assert.Contains(temporal, fact => fact.Value == "2015" &&
            fact.Interpretations.Any(i => i is { Role: TemporalRole.WorkYearHypothesis, Origin: TemporalOrigin.BeforeSeason }));
        var queries = TelevisionSearchInput.Queries(raw);
        Assert.Equal("Fear the Walking Dead", queries[0].Title);
        Assert.Equal(2015, queries[0].Year);
        Assert.Equal(CandidateYearEvidence.Hypothesis, queries[0].YearEvidence);
        Assert.Equal("Fear the Walking Dead 2015", queries[1].Title);
    }

    [Theory]
    [InlineData("1939.1945.Et.Le.Monde.Bascule.2024.S01INTEGRALE.VOF.1080p.HDTV.AAC.2.0.x264-NOTAG", 1)]
    [InlineData("Chroniques.S01IntegraleX.1080p.WEB.H264-TEAM", null)]
    public void Parse_EmissionReadsOnlyACompleteGluedPackMarker(string raw, int? season) =>
        Assert.Equal(season, new TitleParser().Parse(raw, UnifiedCategory.Emission).Season);

    [Fact]
    public void AnimeSeasonMakesTheBareYearAHypothesisInItsProviderQuery()
    {
        const string raw = "Animated.Story.2015.S02.COMPLETE.1080p.WEB.x264-TEAM";
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Anime);
        Assert.Equal("Animated Story", parsed.TitleClean);
        Assert.Equal(2015, parsed.Year);
        Assert.Equal(2, parsed.Season);
        var query = Assert.Single(JikanCandidateAdapter.Context(raw).Queries);
        Assert.Equal(parsed.TitleClean, query.Title);
        Assert.Equal(CandidateYearEvidence.Hypothesis, query.YearEvidence);
    }

    [Theory]
    [InlineData("Blade.Runner.2099.S01.1080p.WEB.H265-TEAM", "Blade Runner 2099", null, 1, null, null)]
    [InlineData("Blade.Runner.2099.2026.S01.1080p.WEB.H265-TEAM", "Blade Runner 2099", 2026, 1, null, null)]
    [InlineData("Blade.Runner.2099.(2099).S01.1080p.WEB.H265-TEAM", "Blade Runner 2099", 2099, 1, null, null)]
    [InlineData("1923.S02E06.1080p.WEB.x264-TEAM", "1923", null, 2, 6, null)]
    [InlineData("1883.S01.COMPLETE.1080p.WEB.x264-TEAM", "1883", null, 1, null, null)]
    [InlineData("24.S08.INTEGRALE.1080p.WEB.x264-TEAM", "24", null, 8, null, null)]
    [InlineData("12.12.12.2026.S01.COMPLETE.1080p.WEB.x264-TEAM", "12 12 12 2026", null, 1, null, null)]
    [InlineData("12.12.12.S01.COMPLETE.1080p.WEB.x264-TEAM", "12 12 12", null, 1, null, null)]
    [InlineData("Fear.the.Walking.Dead.2015.S08E04.MULTi.VFF.1080p.WEB.x264-TEAM", "Fear the Walking Dead", 2015, 8, 4, null)]
    [InlineData("1923.(2022).S02E06.1080p.WEB.x264-TEAM", "1923", 2022, 2, 6, null)]
    [InlineData("Title.2005.S21E20.2026-12-07.1080p.WEB.x264-TEAM", "Title 2005", null, 21, 20, "2026-12-07")]
    [InlineData("Title.(2005).S21E20.(2026).1080p.WEB.x264-TEAM", "Title", 2005, 21, 20, null)]
    [InlineData("Title.[2005].S21E20.2026-12-07.1080p.WEB.x264-TEAM", "Title", 2005, 21, 20, "2026-12-07")]
    [InlineData("Title.S2026E03.1080p.WEB.x264-TEAM", "Title", null, 2026, 3, null)]
    public void Parse_SeriesSeparatesWorkYearOnlyWithEvidence(
        string raw, string title, int? year, int season, int? episode, string? airDate)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Serie);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
        Assert.Equal(season, parsed.Season);
        Assert.Equal(episode, parsed.Episode);
        Assert.Equal(airDate is null ? (int?)null : 2026, parsed.BroadcastYear);
        Assert.Equal(airDate, parsed.AirDate);
    }

    [Theory]
    [InlineData("Magazine.(2005).S2026E20.2026-12-07.VOF.1080p.HDTV.x264-TEAM", "Magazine", 2005)]
    [InlineData("Magazine.[2005].S2026E20.07.12.2026.VOF.1080p.HDTV.x264-TEAM", "Magazine", 2005)]
    [InlineData("Magazine.2005.S2026E20.2026-12-07.VOF.1080p.HDTV.x264-TEAM", "Magazine", 2005)]
    public void Parse_EmissionKeepsWorkYearSeparateFromBroadcastDate(string raw, string title, int year)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Emission);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
        Assert.Equal(2026, parsed.Season);
        Assert.Equal(20, parsed.Episode);
        Assert.Equal("2026-12-07", parsed.AirDate);
        Assert.Equal(2026, parsed.BroadcastYear);
    }
}
