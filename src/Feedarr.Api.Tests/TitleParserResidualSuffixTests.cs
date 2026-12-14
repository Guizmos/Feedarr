using Feedarr.Api.Models;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class TitleParserResidualSuffixTests
{
    [Theory]
    [InlineData("Show.2026.S01.COMPLETE.VOSTFR.1080p.WAVVE.WEB.AAC2.0.H265-TEAM", "Show", 2026, "1080p", "WEB", "x265")]
    [InlineData("Show.2026.S01.COMPLETE.VOSTFR.1080p.VIU.WEB.AAC2.0.H264-TEAM", "Show", 2026, "1080p", "WEB", "x264")]
    [InlineData("Show.S01E01.FRENCH.480p.VHSRip.Vorbis.2.0.x264", "Show", null, "480p", "VHSRip", "x264")]
    [InlineData("Show.1080p.VIU.BluRay.x264", "Show 1080p VIU", null, null, "BluRay", "x264")]
    [InlineData("Show.1080p.WAVVE.Story.WEB-DL.x264", "Show 1080p WAVVE Story", null, null, "WEB-DL", "x264")]
    [InlineData("Show.480p.VHSRip.Vorbis.Story.WEB-DL.x264", "Show 480p VHSRip Vorbis Story", null, null, "WEB-DL", "x264")]
    public void Parse_DistributionBridgesRequireTheCorrespondingTechnicalChain(
        string raw, string title, int? year, string? resolution, string source, string codec)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Serie);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
        Assert.Equal(resolution, parsed.Resolution);
        Assert.Equal(source, parsed.Source);
        Assert.Equal(codec, parsed.Codec);
    }

    [Theory]
    [InlineData("Film.2026.VFQ.1080p.QSV.WEBRip.AAC.2.0.x265-TEAM", UnifiedCategory.Film,
        "Film", 2026, "1080p", "WEBRip", "x265")]
    [InlineData("Film.2026.MULTI.VF2.2160p.MA.WEB-DL.DV.HDR10+.DDP.Atmos.5.1.H.265-TEAM", UnifiedCategory.Film,
        "Film", 2026, "2160p", "WEB-DL", "x265")]
    [InlineData("Film.2025.1080p.FLMN.WEB.AAC2.0.H.264-TEAM", UnifiedCategory.Animation,
        "Film", 2025, "1080p", "WEB", "x264")]
    [InlineData("Film.2025.VOSTFR.1080p.NOWTVIT.WEB-DL.DDP5.1.H264-TEAM", UnifiedCategory.Film,
        "Film", 2025, "1080p", "WEB-DL", "x264")]
    [InlineData("Film.2023.CUSTOM.MULTI.VFF.1080p.3D.FTAB.WEBRip.EAC3.5.1.x264-TEAM", UnifiedCategory.Animation,
        "Film", 2023, "1080p", "WEBRip", "x264")]
    [InlineData("Blade.Runner.2049.2017.VFF.1080p.MA.WEB-DL.x264-TEAM", UnifiedCategory.Film,
        "Blade Runner 2049", 2017, "1080p", "WEB-DL", "x264")]
    public void Parse_QualifiedWebIntercalarsRecoverTitleYearAndResolution(
        string raw, UnifiedCategory category, string title, int year, string resolution, string source, string codec)
    {
        var parsed = new TitleParser().Parse(raw, category);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
        Assert.Equal(resolution, parsed.Resolution);
        Assert.Equal(source, parsed.Source);
        Assert.Equal(codec, parsed.Codec);
        Assert.Equal("TEAM", parsed.ReleaseGroup);
    }

    [Theory]
    [InlineData("Ma.Vie.2020.1080p.WEB-DL.x264", "Ma Vie", "1080p")]
    [InlineData("Show.1080p.QSV.BluRay.x264", "Show 1080p QSV", null)]
    [InlineData("Show.1080p.MA.Story.WEB-DL.x264", "Show 1080p MA Story", null)]
    [InlineData("Show.1080p.FLMN.WEB-DL-TEAM", "Show 1080p FLMN", null)]
    [InlineData("Show.1080p.NOWTVIT.WEB-DL.Story.x264-TEAM", "Show 1080p NOWTVIT WEB-DL Story", null)]
    [InlineData("Show.1080p.3D.FTAB.WEBRip.AC3-TEAM", "Show 1080p 3D FTAB", null)]
    [InlineData("Show.1080p.FTAB.WEBRip.x264-TEAM", "Show 1080p FTAB", null)]
    public void Parse_NewIntercalarsRemainLexicalWithoutAConnectedWebVideoChain(
        string raw, string title, string? resolution)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(resolution, parsed.Resolution);
    }

    [Theory]
    [InlineData("Show.2026.S01E09.VFQ.1080p.QSV.WEBRip.AAC.2.0.x265-TEAM", "Show", 2026, 1, 9)]
    [InlineData("1923.S02E06.1080p.QSV.WEBRip.x265-TEAM", "1923", null, 2, 6)]
    public void Parse_QualifiedIntercalarsPreserveYearHypothesesAndNumericTitles(string raw, string title, int? year, int season, int episode)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Serie);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
        Assert.Equal(season, parsed.Season);
        Assert.Equal(episode, parsed.Episode);
        Assert.Equal("1080p", parsed.Resolution);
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

    [Theory]
    [InlineData("Film.2026.CUSTOM.VOSTFR.FANSUB.1080p.WEB.EAC3.5.1.x264-TEAM", "Film", 2026, "1080p", "WEB", "TEAM")]
    [InlineData("Film.1999.VOSTFR.FANSUB.SD.DVDRip.AC3.5.1.x265-TEAM", "Film", 1999, null, "DVDRip", "TEAM")]
    [InlineData("Film.1989.Eng.Fre.Ger.Ita.Spa.Hun.Jpn.2160p.BluRay.Remux.DV.HDR.HEVC.Atmos-TEAM.FR.mkv",
        "Film", 1989, "2160p", "BluRay", "TEAM.FR")]
    [InlineData("Film.2015.MULTI.VFF-VO-VFQ.1080p.Bluray.AC3.5.1.x264-TEAM", "Film", 2015, "1080p", "BluRay", "TEAM")]
    [InlineData("Film.2021.VFI.VO.DOLBY.TRUEHD.ATMOS.2160P.UHD.BLURAY.REMUX.HEVC-TEAM",
        "Film", 2021, "2160p", "BluRay", "TEAM")]
    [InlineData("Film.1976.BD.Remux.1080p.Custom.MULTi.FR-EN 005", "Film", 1976, "1080p", "BluRay", null)]
    public void Parse_CorroboratedLanguageBlocksRemainOutsideTheTitle(
        string raw, string title, int year, string? resolution, string source, string? group)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
        Assert.Equal(resolution, parsed.Resolution);
        Assert.Equal(source, parsed.Source);
        Assert.Equal(group, parsed.ReleaseGroup);
    }

    [Theory]
    [InlineData("La.French.2014.CUSTOM.VOSTFR.FANSUB.1080p.WEB.x264", "La French")]
    [InlineData("The.Fansub.Story.2020.1080p.WEB.x264", "The Fansub Story")]
    [InlineData("Film.2020.CUSTOM.VOSTFR.FANSUB.1080p", "Film 2020 CUSTOM VOSTFR FANSUB")]
    [InlineData("Film.2020.Eng.Fre.Ger.Ita.Story.1080p.WEB.x264", "Film 2020 Eng Fre Ger Ita Story")]
    [InlineData("Film.2020.VFI.VO.DOLBY.1080p.WEB.x264", "Film 2020 VFI VO DOLBY")]
    [InlineData("Film.1976.BD.Remux.1080p.Custom.MULTi.FR-EN.Story.005",
        "Film 1976 BD Remux 1080p Custom MULTi FR-EN Story 005")]
    public void Parse_LanguageBlocksRequireTheirFullContext(string raw, string title)
    {
        Assert.Equal(title, new TitleParser().Parse(raw, UnifiedCategory.Film).TitleClean);
    }

    [Theory]
    [InlineData("Rally.2026.PORTABLE.WIN64-TEAM.ONE", "Rally 2026", "TEAM.ONE")]
    [InlineData("Game.-.Chapter.2.v1.1.2.f.[FitGirl.Repack]", "Game - Chapter 2", null)]
    [InlineData("Drift.Master.v1.4.309.1-1828.3DLC.WIN.X64.MULTI-GOG", "Drift Master", "GOG")]
    [InlineData("Game.8.Deluxe.v4.0.1.Recomp-ElAmigos", "Game 8 Deluxe Recomp", "ElAmigos")]
    [InlineData("Game.8.Deluxe.v4.0.1.Recomp-ElAmigos.Team", "Game 8 Deluxe Recomp", "ElAmigos.Team")]
    [InlineData("Game.Deluxe.Edition.v2.06.incl.All.DLC-Mephisto", "Game Deluxe Edition", "Mephisto")]
    public void Parse_GameDistributionTailsKeepTitleNumbersEditionsAndGroups(string raw, string title, string? group)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.JeuWindows);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Null(parsed.Year);
        Assert.Equal(group, parsed.ReleaseGroup);
    }

    [Theory]
    [InlineData("Game.8.Deluxe.RECOMP.ENG.MULTI.REPACK-KaOs", "Game 8 Deluxe RECOMP")]
    [InlineData("Game.8.Deluxe.v4.0.1.Recomp-UNKNOWN", "v4 0 1")]
    [InlineData("Game.v1.1.2.f.[Unknown.Repack]", "v1 1 2 f")]
    [InlineData("Game.v1.4.309.1-1828.3DLC.Story.WIN.X64.MULTI-GOG", "3DLC Story")]
    [InlineData("The.Portable.Story.WIN64-GOG", "The Portable Story")]
    public void Parse_GameVersionVariantsRequireADistributionSignature(string raw, string titleFragment)
    {
        Assert.Contains(titleFragment, new TitleParser().Parse(raw, UnifiedCategory.JeuWindows).TitleClean);
    }

}
