using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class TitleParserLexicalRefinementTests
{
    private readonly TitleParser _parser = new();

    [Theory]
    [InlineData("23.1998.CUSTOM.GERMAN.MULTI.VFi.1080p.BluRay.HDLight.AC3.x264.mkv", "23", 1998)]
    [InlineData("Blade.Runner.2049.2017.VFF.1080p.BluRay.x264", "Blade Runner 2049", 2017)]
    [InlineData("1923.1080p", "1923", null)]
    public void NumericTitleRemainsSeparateFromDatedMetadata(string raw, string title, int? year)
    {
        var parsed = _parser.Parse(raw, UnifiedCategory.Film);
        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
    }

    [Theory]
    [InlineData("Macgruber.Unrated.2010.MULTi.VFQ.1080p.x264-LRDP.mkv", UnifiedCategory.Film, "Macgruber", "Unrated", 2010)]
    [InlineData("The.Good.the.Bad.and.the.Ugly.1966.International.Cut.MULTi.VFi.2160p.UHD.BluRay.REMUX.CUSTOM.DV.HDR.HEVC.DTS-HD.MA.5.1-ONLY.mkv", UnifiedCategory.Film, "The Good the Bad and the Ugly", "International Cut", 1966)]
    [InlineData("Avatar.Extended.Collector.s.Edition.2009.MULTI.VFF.1080p.BluRay.Opus.AV1-H4KIG.mkv", UnifiedCategory.Film, "Avatar", "Extended Collector's Edition", 2009)]
    [InlineData("Blade Runner 1982 Final Cut BR EAC3 VFF VO 1080p x265 10Bits T0M.mkv", UnifiedCategory.Film, "Blade Runner", "Final Cut", 1982)]
    [InlineData("Final.Fantasy.VII.Advent.Children.EXTENDED.2005.MULTI.VFF.1080p.Bluray.AC3.5.1.x264-DBZ2315", UnifiedCategory.Animation, "Final Fantasy VII Advent Children", "Extended", 2005)]
    [InlineData("Lords.of.the.Fallen.Deluxe.Edition.v2.5.624.Build.25055659.ENG.MULTi11.PORTABLE-SquishyFox", UnifiedCategory.JeuWindows, "Lords of the Fallen", "Deluxe Edition", null)]
    [InlineData("Blade.Runner.The.Final.Cut.1982.REPACK.MULTI.VFI.2160p.UHD.BluRay.Remux.Custom.DV.HDR.TrueHD.Atmos.7.1.HEVC-HYPERION.mkv", UnifiedCategory.Film, "Blade Runner The Final Cut", null, 1982)]
    [InlineData("The.Final.Cut.2004.MULTI.1080p.WEB.x264-TEAM", UnifiedCategory.Film, "The Final Cut", null, 2004)]
    [InlineData("Unrated.Stories.2020.VFF.1080p.WEB.x264-TEAM", UnifiedCategory.Film, "Unrated Stories", null, 2020)]
    [InlineData("Call.of.Duty.4.Modern.Warfare.Remastered.FRENCH.MULTI5.x86_64-TEAM", UnifiedCategory.JeuWindows, "Call of Duty 4 Modern Warfare Remastered", null, null)]
    public void CommercialEditionRequiresAQualifiedReleaseBoundary(
        string raw, UnifiedCategory category, string title, string? edition, int? year)
    {
        var parsed = _parser.Parse(raw, category);
        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(edition, parsed.Edition);
        Assert.Equal(year, parsed.Year);
    }

    [Theory]
    [InlineData("Film.2026.MULTi.VF2.4KLight.DV.HDR10+.WEBRip.HEVC-GRP", "Film", "2160p")]
    [InlineData("Film.2026.VFF.4K-Light.BluRay.x265-GRP", "Film", "2160p")]
    [InlineData("Film.2026.VFF.1080pLight.WEBRip.x264-GRP", "Film", "1080p")]
    [InlineData("Film.2026.VFF.1080p.4KLight.WEBRip.x264-GRP", "Film", "1080p")]
    [InlineData("Film.2026.VFF.1080p.2160p.4KLight.WEBRip.x264-GRP", "Film", null)]
    [InlineData("Film.2026.VFF.1080p.2160p.WEBRip.x264-GRP", "Film", null)]
    [InlineData("Film.2026.VFF.1080pLight.4KLight.WEBRip.x264-GRP", "Film", null)]
    [InlineData("Film.2026.VFF.HDLight.WEBRip.x264-GRP", "Film", null)]
    [InlineData("4KLight.Stories.2020.VFF.1080p.WEBRip.x264-GRP", "4KLight Stories", "1080p")]
    public void LightResolutionRequiresVideoEvidenceAndYieldsToExplicitDimensions(
        string raw, string title, string? resolution)
    {
        var parsed = _parser.Parse(raw, UnifiedCategory.Film);
        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(resolution, parsed.Resolution);
    }

    [Theory]
    [InlineData("Au.bout.de.l.enquete.la.fin.du.crime.parfait.S07E14.Affaire.Slimane.Amara.2026.11.21.FRENCH.1080p.WEB.AAC.2.0.H264-BYOR", "Au bout de l enquete la fin du crime parfait", "Affaire Slimane Amara")]
    [InlineData("The.Gilded.Age.S04E05.Le.diner.est.servi.MULTi.1080p.AMZN.WEB.H265-BYOR.mkv", "The Gilded Age", "Le diner est servi")]
    [InlineData("The.Gilded.Age.S04E05.Le.diner.est.servi.MULTi.2160p.AMZN.WEB.DV.HDR10Plus.H265-BYOR.mkv", "The Gilded Age", "Le diner est servi")]
    [InlineData("C.dans.l.air.S26E142.30.11.2026.Espagne.l.extreme.droite.revient.50.ans.apres.Franco.VOF.1080p.WEB.AAC.2.0.H264-CANDIDE", "C dans l air", "Espagne l extreme droite revient 50 ans apres Franco")]
    [InlineData("Series.S01E02.Le.diner.est.servi.1080p", "Series", null)]
    [InlineData("Series.S01E02.Le.diner.est.servi.DOC.FRENCH.1080p.WEB.H264-TEAM", "Series", null)]
    [InlineData("Series.S01E02.2020.MULTi.1080p.WEB.H265-TEAM", "Series", null)]
    public void EpisodeSubjectHasItsOwnScope(string raw, string title, string? subject)
    {
        var parsed = _parser.Parse(raw, UnifiedCategory.Serie);
        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(subject, parsed.EpisodeSubject);
        if (subject is not null)
            Assert.Equal(title, TelevisionSearchInput.Queries(raw)[0].Title);
    }

    [Theory]
    [InlineData("Film.1967.VFF.1080p.WEB.H264-TEAM.mkv.mkv", "TEAM")]
    [InlineData("Film.1967.VFF.1080p.WEB.H264-TEAM.ONE.mkv.FRENCH", "TEAM.ONE.mkv.FRENCH")]
    [InlineData("Film.1967.VFF.1080p.WEB.H264-TEAM.ONE.FRENCH.mkv", "TEAM.ONE.FRENCH")]
    [InlineData("Series.2004.INTEGRALE.MULTi.VFF.1080p.Bluray.10bits.EAC3.2.0.x265-1080px265", null)]
    [InlineData("Film.1967.VFF.1080p.WEB.H264-1080px265", "1080px265")]
    public void GroupTailRequiresEvidenceOfAContainerOrRepeatedFormat(string raw, string? group)
        => Assert.Equal(group, _parser.Parse(raw, UnifiedCategory.Film).ReleaseGroup);

    [Theory]
    [InlineData("[JAV][PPV-4996857]Un.combat.intense.2026.VO.1080p.WEB.AAC.2.0.H264-NOTAG", "Un combat intense")]
    [InlineData("[JAV]Un.combat.intense.2026.VO.1080p.WEB.AAC.2.0.H264-NOTAG", "[JAV]Un combat intense")]
    [InlineData("[JAV][PPV-4996857]Un.combat.intense", "[JAV][PPV-4996857]Un combat intense")]
    public void VendorPrefixRequiresAPairOfLabelsAndVideoContext(string raw, string title)
        => Assert.Equal(title, _parser.Parse(raw, UnifiedCategory.Film).TitleClean);
}
