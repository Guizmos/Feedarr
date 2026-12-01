using Feedarr.Api.Models;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class TitleParserResidualSuffixTests
{
    [Theory]
    [InlineData("Show.2026.S01.COMPLETE.VOSTFR.1080p.WAVVE.WEB.AAC2.0.H265-TEAM", "Show 2026", "1080p", "WEB", "x265")]
    [InlineData("Show.2026.S01.COMPLETE.VOSTFR.1080p.VIU.WEB.AAC2.0.H264-TEAM", "Show 2026", "1080p", "WEB", "x264")]
    [InlineData("Show.S01E01.FRENCH.480p.VHSRip.Vorbis.2.0.x264", "Show", "480p", "VHSRip", "x264")]
    [InlineData("Show.1080p.VIU.BluRay.x264", "Show 1080p VIU", null, "BluRay", "x264")]
    [InlineData("Show.1080p.WAVVE.Story.WEB-DL.x264", "Show 1080p WAVVE Story", null, "WEB-DL", "x264")]
    [InlineData("Show.480p.VHSRip.Vorbis.Story.WEB-DL.x264", "Show 480p VHSRip Vorbis Story", null, "WEB-DL", "x264")]
    public void Parse_DistributionBridgesRequireTheCorrespondingTechnicalChain(
        string raw, string title, string? resolution, string source, string codec)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Serie);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(resolution, parsed.Resolution);
        Assert.Equal(source, parsed.Source);
        Assert.Equal(codec, parsed.Codec);
    }

    [Theory]
    [InlineData("Fjord.2026.MULTi.CA.HDR.DV.2160p.WEB.H265-TEAM", "Fjord", 2026)]
    [InlineData("Denial 2016 MULTI-VF2 1080p Bluray AC3 x264-TEAM", "Denial", 2016)]
    [InlineData("Film.1981.multi-VFF.720p.TVrip.x264", "Film", 1981)]
    [InlineData("Film.2026.MULTi.VF2.IMAX.1080p.BluRay.x264", "Film", 2026)]
    [InlineData("The.MULTI.CA.Story.2026.1080p.WEB.x264", "The MULTI CA Story", 2026)]
    [InlineData("The.MULTI.CA.1080p.WEB.x264", "The MULTI CA", null)]
    [InlineData("The.IMAX.2026.1080p.WEB.x264", "The IMAX", 2026)]
    [InlineData("La.French.2014.FRENCH.1080p.BluRay.x264", "La French", 2014)]
    public void Parse_RecognizesOnlyDatedLanguageAndFormatChains(string raw, string title, int? year)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
    }

    [Theory]
    [InlineData("Astro.Bot.v01.019.000.RECOMPiLED.WIN.FRENCH.MULTi29-ElAmigos", "Astro Bot")]
    [InlineData("Darksiders.III.v1.4.incl.2DLC-Mephisto", "Darksiders III")]
    [InlineData("Game.v1.4.RECOMPILED.Story.WIN.FRENCH.MULTi29-ElAmigos", "Game v1 4 RECOMPILED Story")]
    public void Parse_GameVersionTailRequiresACompleteDistributionChain(string raw, string title)
    {
        Assert.Equal(title, new TitleParser().Parse(raw, UnifiedCategory.JeuWindows).TitleClean);
    }
}
