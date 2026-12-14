using Feedarr.Api.Models;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class TitleParserTechnicalVocabularyTests
{
    [Theory]
    [InlineData("Casino.Royale.2006.MULTi.1080p.Repack.BluRay.x264-PURE", "Casino Royale", 2006, "1080p", "BluRay", "x264")]
    [InlineData("Sixieme.Sens.1999.MULTI.VFF.1080p.BDMV.DTS.5.1.AVC-FgCw", "Sixieme Sens", 1999, "1080p", "BluRay", "x264")]
    [InlineData("Dark.City.1998.Director's.Cut.MULTI.1080p.BluRayAC3.x265-VMPP", "Dark City", 1998, "1080p", "BluRay", "x265")]
    [InlineData("Casino.Royale.2006.MULTi.1080p.UnknownTag.BluRay.NewTag.x264.DTS-PURE", "Casino Royale", 2006, "1080p", "BluRay", "x264")]
    [InlineData("Casino.Royale.2006.MULTi.1080p.UnknownSource.x264-PURE", "Casino Royale", 2006, "1080p", null, "x264")]
    [InlineData("Casino.Royale.2006.MULTi.1080p.BluRay.UnknownCodec-PURE", "Casino Royale", 2006, "1080p", "BluRay", null)]
    [InlineData("Casino.Royale.2006.MULTi.1080p.UnknownTag.ZZZ.BluRay.NewTag.EXTRA.x264-PURE", "Casino Royale", 2006, "1080p", "BluRay", "x264")]
    [InlineData("Casino.Royale.2006.MULTi.WEBRip.UnknownSize.x264-PURE", "Casino Royale", 2006, null, "WEBRip", "x264")]
    [InlineData("Casino.Royale.MULTi.1080p.UnknownTag.BluRay.NewTag.x264-PURE", "Casino Royale", null, "1080p", "BluRay", "x264")]
    [InlineData("The.Web.2020.1080p.BluRay.x264-GRP", "The Web", 2020, "1080p", "BluRay", "x264")]
    [InlineData("Road.House.2024.2160p.WEBMux.HDR.HEVC-GRP", "Road House", 2024, "2160p", "WEB", "x265")]
    [InlineData("Film.2020.FRENCH.1080p.Q7VX.ABCD.WEB.x264-TEAM", "Film", 2020, "1080p", "WEB", "x264")]
    public void ProjectsOnlyEstablishedFields(string raw, string title, int? year, string? resolution, string? source, string? codec)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
        Assert.Equal(resolution, parsed.Resolution);
        Assert.Equal(source, parsed.Source);
        Assert.Equal(codec, parsed.Codec);
    }

    [Fact]
    public void ProjectsLeadingWebAfterEpisodeAndLanguage()
    {
        var parsed = new TitleParser().Parse("Une.Saison.Brulante.S01E01.FRENCH.WEB.H264-BAWLS", UnifiedCategory.Serie);

        Assert.Equal("Une Saison Brulante", parsed.TitleClean);
        Assert.Equal(1, parsed.Season);
        Assert.Equal(1, parsed.Episode);
        Assert.Null(parsed.Year);
        Assert.Null(parsed.Resolution);
        Assert.Equal("WEB", parsed.Source);
        Assert.Equal("x264", parsed.Codec);
    }

    [Fact]
    public void ProjectsApostrophizedEdition()
    {
        var parsed = new TitleParser().Parse(
            "Dark.City.1998.Director’s.Cut.MULTI.1080p.BluRayAC3.x265-VMPP", UnifiedCategory.Film);

        Assert.Equal("Dark City", parsed.TitleClean);
        Assert.Equal("Director’s Cut", parsed.Edition);
    }
}
