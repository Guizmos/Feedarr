using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class TitleParserVideoLexiconTests
{
    [Theory]
    [InlineData("Guerre.Et.Paix.1966.ISO.FULLBD50.BD1.BD2.MULTi.FR-RU.TrueHD.5.1.TrueHD.2.0", "Guerre Et Paix", 1966)]
    [InlineData("Example.2020.fullbd25.bd1.bd2.BD3.MULTi.FR-EN.TrueHD.2.0", "Example", 2020)]
    [InlineData("Example.2020.FULLBD66.BD1.MULTi.FR-RU.DTS.5.1", "Example", 2020)]
    [InlineData("Example.2020.FULLBD100.BD1.UnknownTag.Z9.MULTi.TrueHD.7.1", "Example", 2020)]
    [InlineData("12.12.12.2026.ISO.BD1.MULTi.TrueHD.2.0", "12 12 12", 2026)]
    [InlineData("The.ISO.Collection.2020.FULLBD50.MULTi.TrueHD.2.0", "The ISO Collection", 2020)]
    public void SeparatesDatedDiscMetadataWithoutInferringVideoFields(string raw, string title, int year)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);
        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
        Assert.Null(parsed.Resolution);
        Assert.Null(parsed.Codec);
        Assert.Null(parsed.Source);
        var query = Assert.Single(SearchCandidateGenerator.Generate(new(raw, UnifiedCategory.Film)));
        Assert.Equal(title, query.Title);
        Assert.Equal(year, query.Year);
    }

    [Theory]
    [InlineData("Blade.Runner.2099.ISO.BD1.MULTi", "Blade Runner 2099 ISO BD1 MULTi")]
    [InlineData("Film.2020.ISO.Special.Subject.MULTi.TrueHD.2.0", "Special Subject")]
    [InlineData("Film.2020.ISO.S02E03.MULTi.TrueHD.2.0", "ISO")]
    [InlineData("Film.2020.ISO.2022.MULTi.TrueHD.2.0", "ISO")]
    public void DoesNotTreatUncorroboratedDiscMetadataAsTheTitleBoundary(string raw, string retained)
    {
        Assert.Contains(retained, new TitleParser().Parse(raw, UnifiedCategory.Film).TitleClean);
    }

    [Theory]
    [InlineData("Desire.2011.Uncut.VOF.1080p.BluRay.DDP5.1.x264-Kitsune", "Desire", 2011, "Uncut")]
    [InlineData("Projet.Derniere.Chance.2026.IMAX.1.43.MULTi.VF2.2160p.UHD.BluRay.Remux.Custom.DV.HDR10Plus.TrueHD.Atmos.7.1.HEVC-HYPERION.FRENCH", "Projet Derniere Chance", 2026, null)]
    [InlineData("Fantastic.Beasts.The.Crimes.Of.Grindelwald.2018.3D.Full-SBS.MULTi.1080p.10bit.Bluray.TrueHD.Atmos.x265-NS243", "Fantastic Beasts The Crimes Of Grindelwald", 2018, null)]
    [InlineData("Cinderella.III.A.Twist.In.Time.2007.STV.MULTi.1080p.BluRay.x264-MUxHD", "Cinderella III A Twist In Time", 2007, null)]
    [InlineData("The.Phantom.of.Liberty.1974.edition-Criterion.Collection.VOF.1080p.BluRay.DDP.1.0.10bit.H.265-iVy", "The Phantom of Liberty", 1974, "Criterion Collection")]
    [InlineData("Jean.Luc.Lemoine.Est.Inquietant.2004.BONUS.VOF.576p.DVDRip.AC3.2.0.x265-Badloose", "Jean Luc Lemoine Est Inquietant", 2004, null, UnifiedCategory.Spectacle)]
    [InlineData("Lightyear.2022.PROPER.MULTi.VF2.IMAX.1080p.WEB.H264-FW", "Lightyear", 2022, null)]
    [InlineData("Lightyear 2022 MULTI 3D-FSBS 1080p BluRay Opus AV1-FRX", "Lightyear", 2022, null)]
    [InlineData("Cinderella.II.Dreams.Come.True.2002.STV.MULTi.1080p.BluRay.x264-MUxHD", "Cinderella II Dreams Come True", 2002, null)]
    [InlineData("Example.2020.MULTi.3d.half-ou.1080p.BluRay.x264-TEAM", "Example", 2020, null)]
    [InlineData("Example.2020.VFF.IMAX.1.90:1.1080p.BluRay.x264-TEAM", "Example", 2020, null)]
    public void SeparatesDatedVideoFormatsFromWorkTitles(string raw, string title, int year, string? edition,
        UnifiedCategory category = UnifiedCategory.Film)
    {
        var parsed = new TitleParser().Parse(raw, category);
        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
        Assert.Equal(edition, parsed.Edition);
        var query = Assert.Single(SearchCandidateGenerator.Generate(new(raw, category)));
        Assert.Equal(title, query.Title);
        Assert.Equal(year, query.Year);
    }

    [Theory]
    [InlineData("The.Criterion.Collection.2020.MULTi.1080p.WEB.x264-TEAM", "The Criterion Collection")]
    [InlineData("The.Bonus.2020.MULTi.1080p.WEB.x264-TEAM", "The Bonus")]
    [InlineData("Film.2020.STV.1080p", "STV")]
    [InlineData("Film.2020.IMAX.1.57.MULTi.1080p.WEB.x264-TEAM", "IMAX 1 57")]
    [InlineData("Film.2020.3D.Full-Story.MULTi.1080p.WEB.x264-TEAM", "Full-Story")]
    public void KeepsAmbiguousLabelsWithoutSupportingContext(string raw, string title)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);
        Assert.Contains(title, parsed.TitleClean);
        Assert.Null(parsed.Edition);
    }
    [Theory]
    [InlineData("Film.2020.VFF.1080p.WEBDLMux.H266-TEAM", "WEB-DL", "VVC", "TEAM")]
    [InlineData("Film.2020.VFF.1080p.BDISO.MPEG4AVC-TEAM.m2ts", "BluRay", "x264", "TEAM")]
    [InlineData("Film.2020.VFF.1080p.VHSRip.VP9-TEAM", "VHSRip", "VP9", "TEAM")]
    [InlineData("Film.2020.VFF.1080p.BluRay.DTS-HD.Master.AAC-LC.UnknownTag.x265-TEAM", "BluRay", "x265", "TEAM")]
    [InlineData("Film.2020.VFF.1080p.BluRay.DD.Plus-TEAM", "BluRay", null, "TEAM")]
    [InlineData("Film.2020.VFF.1080p.iPlayer.WEB.x264-TEAM", "WEB", "x264", "TEAM")]
    [InlineData("Film.2020.VFF.1080p.HBO.Max.WEB.Dolby.Vision.Profile.8.Hi10P.x264-TEAM", "WEB", "x264", "TEAM")]
    [InlineData("Film.2020.VFF.1080p.WEB.SUBFR.HALF-SBS.REPACK3.x264-TEAM.webm", "WEB", "x264", "TEAM")]
    [InlineData("Film.2020.VFF.1080p.A&E.WEB.x264-TEAM", "WEB", "x264", "TEAM")]
    public void ReadsVideoAliasesInsideAQualifiedSequence(string raw, string source, string? codec, string group)
    {
        var title = new TitleParser().Parse(raw, UnifiedCategory.Film);
        Assert.Equal("Film", title.TitleClean);
        Assert.Equal(2020, title.Year);
        Assert.Equal("1080p", title.Resolution);
        Assert.Equal(source, title.Source);
        Assert.Equal(codec, title.Codec);
        Assert.Equal(group, title.ReleaseGroup);
    }

    [Theory]
    [InlineData("The.HBO.Max.Story.2020.VFF.1080p.BluRay.x264-TEAM", "The HBO Max Story")]
    [InlineData("The.Uncut.Story.2020.VFF.1080p.BluRay.x264-TEAM", "The Uncut Story")]
    [InlineData("The.PQ.Story.2020.VFF.1080p.BluRay.x264-TEAM", "The PQ Story")]
    [InlineData("The.Mono.Story.2020.VFF.1080p.BluRay.x264-TEAM", "The Mono Story")]
    [InlineData("The.4Kto1080p.Story.2020.VFF.1080p.BluRay.x264-TEAM", "The 4Kto1080p Story")]
    public void PreservesTitleWords(string raw, string expected)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);
        Assert.Equal(expected, parsed.TitleClean);
    }
}
