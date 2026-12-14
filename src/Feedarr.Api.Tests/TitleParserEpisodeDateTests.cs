using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class TitleParserEpisodeDateTests
{
    [Theory]
    [InlineData("Show.S02.E03.1080p.WEB.x264-GRP", "Show", 2, 3)]
    [InlineData("Show S02 E03 1080p WEB x264-GRP", "Show", 2, 3)]
    [InlineData("Show.S02ector.1080p.WEB.x264-GRP", "Show S02ector", null, null)]
    [InlineData("Show.S02ector.S03E04.1080p.WEB.x264-GRP", "Show S02ector", 3, 4)]
    [InlineData("Project.E02.Story.S03E04.1080p.WEB.x264-GRP", "Project E02 Story", 3, 4)]
    [InlineData("Show.E03v2.VOSTFR.1080p.WEB.x264-GRP", "Show", null, 3)]
    [InlineData("Show.E03v2.Story.1080p.WEB.x264-GRP", "Show E03v2 Story", null, null)]
    [InlineData("Show.E03v2.1080p", "Show E03v2", null, null)]
    [InlineData("Show.03.1080p.WEB.x264-GRP", "Show 03", null, null)]
    [InlineData("Show.S01MULTi.1080p.WEB.x264-GRP", "Show", 1, null)]
    [InlineData("The.100.Integrale.S01.a.S07.S01E01.MULTi.1080p.EAC3.5.1.H265", "The 100 Integrale", 1, 1)]
    public void Parse_UsesValidatedEpisodeMarkerForFieldsAndTitle(string raw, string title, int? season, int? episode)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Serie);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(season, parsed.Season);
        Assert.Equal(episode, parsed.Episode);
    }

    [Theory]
    [InlineData("Magazine.31.02.2025.2025-03-07.1080p.HDTV.x264-GRP", "Magazine 31 02 2025")]
    [InlineData("Magazine.2025-03-07.31.02.2025.1080p.HDTV.x264-GRP", "Magazine")]
    [InlineData("Magazine.31.02.2025.07.03.2025.1080p.HDTV.x264-GRP", "Magazine 31 02 2025")]
    [InlineData("Magazine.2025-02-31.2025-03-07.1080p.HDTV.x264-GRP", "Magazine 2025-02-31")]
    public void Parse_BroadcastSkipsInvalidDateAndCutsAtTheSelectedDate(string raw, string title)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Emission);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal("2025-03-07", parsed.AirDate);
        Assert.Equal(2025, parsed.BroadcastYear);
    }

    [Theory]
    [InlineData("Magazine.S02E03.2026-11-24.FRENCH.1080p.WEB.x264-GRP", "2026-11-24")]
    [InlineData("Magazine.S2026E13.Dimanche.22.11.2026.2026.11.22.FRENCH.1080p.WEB.x264-GRP", "2026-11-22")]
    [InlineData("Magazine.S01E52.Climat.2026.11.23.DOC.FRENCH.1080p.WEB.x264-GRP", "2026-11-23")]
    [InlineData("Magazine.S02E03.31.02.2026.2026-03-07.FRENCH.1080p.WEB.x264-GRP", "2026-03-07")]
    [InlineData("Magazine.S02E03.2026-11-24.2026-11-25.FRENCH.1080p.WEB.x264-GRP", null)]
    [InlineData("Magazine.S02E03.2026-11-24.Story.FRENCH.1080p.WEB.x264-GRP", null)]
    [InlineData("Magazine.S02.2026-11-24.FRENCH.1080p.WEB.x264-GRP", null)]
    [InlineData("Magazine.S02E03.2026-11-24.1080p", null)]
    [InlineData("Magazine.S02E03.20261124.FRENCH.1080p.WEB.x264-GRP", "2026-11-24")]
    [InlineData("Magazine.S02E03.2026-11-24.20261125.FRENCH.1080p.WEB.x264-GRP", null)]
    public void Parse_SeriesDateRequiresAnEpisodeAndCorroboratedTechnicalSuffix(string raw, string? date)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Serie);

        Assert.Equal("Magazine", parsed.TitleClean);
        Assert.Equal(date, parsed.AirDate);
        Assert.Equal(date is null ? (int?)null : 2026, parsed.BroadcastYear);
        Assert.Null(parsed.Year);
    }

    [Theory]
    [InlineData("La.Fureur.2026.20261205.VFQ.720p.WEB.H264-CaptQC.FRENCH", "La Fureur", "2026-12-05")]
    [InlineData("La.Fureur.2026.20261128.VFQ.WEB.720p.AAC2.0.H264-TRICK.FRENCH", "La Fureur", "2026-11-28")]
    [InlineData("Magazine.2026.20260231.VFQ.720p.WEB.H264-GRP", "Magazine 2026 20260231", null)]
    [InlineData("Magazine.2025.20261205.VFQ.720p.WEB.H264-GRP", "Magazine 2025 20261205", null)]
    [InlineData("Magazine.20261205.VFQ.720p.WEB.H264-GRP", "Magazine 20261205", null)]
    public void Parse_CompactBroadcastDateRequiresConcordantYearAndTechnicalTail(string raw, string title, string? date)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Emission);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(date, parsed.AirDate);
        if (date is not null)
        {
            Assert.Equal(2026, parsed.BroadcastYear);
            var query = Assert.Single(TelevisionSearchInput.Queries(raw));
            Assert.Equal(title, query.Title);
            Assert.Null(query.Year);
        }
    }

    [Fact]
    public void Search_DoesNotTruncateNumericSeriesTitleAtOverlappingDate()
    {
        const string raw = "12.12.12.2026.S01E06.AD.MULTI.VFF.2160p.WEBRip.DV.HDR10Plus.EAC3.Atmos.5.1.x265-Amen";
        var parsed = TelevisionSearchInput.Parse(raw);
        Assert.Equal(1, parsed.Season);
        Assert.Equal(6, parsed.Episode);
        Assert.Null(parsed.AirDate);

        var queries = TelevisionSearchInput.Queries(raw);
        Assert.DoesNotContain(queries, query => query.Title == "12");
        Assert.Contains(queries, query => query.Title == "12 12 12" && query.Year == 2026 &&
            query.YearEvidence == CandidateYearEvidence.Hypothesis);
    }

    [Fact]
    public void Parse_DoesNotTakeDateFromNumericSeriesTitle()
    {
        var parsed = new TitleParser().Parse("12.12.12.2026.S01E04.MULTi.1080p.WEB.x264-GRP", UnifiedCategory.Serie);

        Assert.Equal("12 12 12 2026", parsed.TitleClean);
        Assert.Null(parsed.AirDate);
        Assert.Null(parsed.BroadcastYear);
        Assert.Null(parsed.Year);
    }
}
