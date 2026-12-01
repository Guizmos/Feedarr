using Feedarr.Api.Models;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class TitleParserEpisodicIdentityYearTests
{
    [Theory]
    [InlineData("Blade.Runner.2099.S01.1080p.WEB.H265-TEAM", "Blade Runner 2099", null, 1, null, null)]
    [InlineData("Blade.Runner.2099.2026.S01.1080p.WEB.H265-TEAM", "Blade Runner 2099", 2026, 1, null, null)]
    [InlineData("Blade.Runner.2099.(2099).S01.1080p.WEB.H265-TEAM", "Blade Runner 2099", 2099, 1, null, null)]
    [InlineData("1923.S02E06.1080p.WEB.x264-TEAM", "1923", null, 2, 6, null)]
    [InlineData("1923.(2022).S02E06.1080p.WEB.x264-TEAM", "1923", 2022, 2, 6, null)]
    [InlineData("Title.2005.S21E20.2026-12-07.1080p.WEB.x264-TEAM", "Title 2005", null, 21, 20, "2026-12-07")]
    [InlineData("Title.(2005).S21E20.(2026).1080p.WEB.x264-TEAM", "Title", 2005, 21, 20, null)]
    [InlineData("Title.[2005].S21E20.2026-12-07.1080p.WEB.x264-TEAM", "Title", 2005, 21, 20, "2026-12-07")]
    [InlineData("Title.S02E03.2020.VFF.1080p.WEB.x264-TEAM", "Title", 2020, 2, 3, null)]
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
    [InlineData("Magazine.2005.S2026E20.2026-12-07.VOF.1080p.HDTV.x264-TEAM", "Magazine 2005", 2026)]
    public void Parse_EmissionKeepsDelimitedWorkYearSeparateFromBroadcastDate(string raw, string title, int year)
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
