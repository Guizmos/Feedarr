using Feedarr.Api.Services.Matching;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class TitleParserSuffixSequenceTests
{
    [Fact]
    public void NtflxConnectsTheTechnicalSuffixAndKeepsThePrimaryQuery()
    {
        const string raw = "Detrompez-vous.2007.TRUEFRENCH.1080p.NTFLX.WEB.x264.AAC-STORiES.FRENCH";
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);
        Assert.Equal("Detrompez-vous", parsed.TitleClean);
        Assert.Equal(2007, parsed.Year);
        Assert.Equal("1080p", parsed.Resolution);
        Assert.Equal("WEB", parsed.Source);
        Assert.Equal("x264", parsed.Codec);
        Assert.Equal("STORiES.FRENCH", parsed.ReleaseGroup);

        var query = Assert.Single(SearchCandidateGenerator.Generate(new(raw, UnifiedCategory.Film)));
        Assert.Equal("Detrompez-vous", query.Title);
        Assert.Equal(2007, query.Year);
        Assert.Equal(CandidateYearEvidence.Parsed, query.YearEvidence);
        Assert.Equal(SearchCandidateOrigin.Primary, query.Origin);
    }

    [Theory]
    [InlineData("The.Eyes.2026.VOSFR.MULTiSUBS.1080p.WEB.AAC.5.1.x265-BONE", "The Eyes", 2026, "WEB", "x265")]
    [InlineData("La Grève.1925.VOSTF.BluRay.1080p.Remux.AVC.PCM.2.0.MKV.[SlyF].mkv", "La Grève", 1925, "BluRay", "x264")]
    [InlineData("American.Me.1992.FRENCH.HDDVDRip.x264-GHZ", "American Me", 1992, "HDDVDRip", "x264")]
    [InlineData("Tombe.Du.Ciel.2026.READNFO.FRENCH.1080p.WEB.H264-SUPPLY", "Tombe Du Ciel", 2026, "WEB", "x264")]
    [InlineData("Film.2020.VFF.1080p.BD-Rip.True-HD.x265-TEAM", "Film", 2020, "BluRay", "x265")]
    [InlineData("Film.2020.VFF.576p.DVD-Rip.x264-TEAM", "Film", 2020, "DVDRip", "x264")]
    [InlineData("Film.2020.VFF.1080p.WEBCap.Dolby.Atmos.x265-TEAM", "Film", 2020, "WEBCap", "x265")]
    [InlineData("Film.2020.VFF.1080p.Atvp.WEB-DL.x264-TEAM", "Film", 2020, "WEB-DL", "x264")]
    [InlineData("Film.2020.VFF.576p.SATRip.x264-TEAM", "Film", 2020, "SATRip", "x264")]
    [InlineData("The.Viki.Story.2020.1080p.WEB.x264-TEAM", "The Viki Story", 2020, "WEB", "x264")]
    [InlineData("READNFO.The.Movie.2020.1080p.WEB.x264-TEAM", "READNFO The Movie", 2020, "WEB", "x264")]
    [InlineData("VOSTF.The.Movie.2020.1080p.WEB.x264-TEAM", "VOSTF The Movie", 2020, "WEB", "x264")]
    public void Parse_StaticVocabularyQualifiesOnlyInTheTechnicalContext(
        string raw, string title, int year, string source, string codec)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);
        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
        Assert.Equal(source, parsed.Source);
        Assert.Equal(codec, parsed.Codec);

        var query = SearchCandidateGenerator.Generate(new(raw, UnifiedCategory.Film))[0];
        Assert.Equal(title, query.Title);
        Assert.Equal(year, query.Year);
    }

    [Fact]
    public void Parse_VikiConnectsAnExistingWebSourceAndPreservesSeasonScope()
    {
        const string raw = "Trot.Lovers.2014.S01.VOSTFR.1080p.Viki.WEB-DL.AAC2.0.H264-DFE";
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Serie);
        Assert.Equal("Trot Lovers", parsed.TitleClean);
        Assert.Equal(2014, parsed.Year);
        Assert.Equal(1, parsed.Season);
        Assert.Null(parsed.Episode);
        Assert.Equal("1080p", parsed.Resolution);
        Assert.Equal("WEB-DL", parsed.Source);
        Assert.Equal("x264", parsed.Codec);
    }

    [Theory]
    [InlineData("Zootopia.2.2025.MULTi.VF2.WiTH.AD.1080p.WEB.EAC3.7.1.H264-FRQC", "Zootopia 2", 2025, "WEB", "FRQC")]
    [InlineData("80.For.Brady.2023.MULTi.WiTH.TRUEFRENCH.VF2.1080p.AMZN.WEB-DL.DDP5.1.H.264-FCK.FRENCH", "80 For Brady", 2023, "WEB-DL", "FCK.FRENCH")]
    [InlineData("65.(2023).MULTi.1080p.Q7VX.WEBRip.x264-TEAM", "65", 2023, "WEBRip", "TEAM")]
    [InlineData("Film.2020.FRENCH.1080p.Q7VX.DVDRip.x264-TEAM", "Film", 2020, "DVDRip", "TEAM")]
    [InlineData("Film.2020.VFF.ZZ7.AD.1080p.WEB.x264-TEAM", "Film", 2020, "WEB", "TEAM")]
    [InlineData("Film.2020.VFF.1080p.BLURAY7.WEB.x264-TEAM", "Film", 2020, "WEB", "TEAM")]
    [InlineData("The.UNKNOWN.Story.2020.FRENCH.1080p.Q7VX.WEB.x264-TEAM", "The UNKNOWN Story", 2020, "WEB", "TEAM")]
    public void Parse_CompactUnknownTokenOnlyConnectsCorroboratedVideoMetadata(
        string raw, string title, int year, string source, string group)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);
        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
        Assert.Equal("1080p", parsed.Resolution);
        Assert.Equal(source, parsed.Source);
        Assert.Equal("x264", parsed.Codec);
        Assert.Equal(group, parsed.ReleaseGroup);

        var query = Assert.Single(SearchCandidateGenerator.Generate(new(raw, UnifiedCategory.Film)));
        Assert.Equal(title, query.Title);
        Assert.Equal(year, query.Year);
    }

    [Theory]
    [InlineData("Quantum.Of.Solace.2008.RERip.MULTi.TRUEFRENCH.1080p.BluRay.x264.DTS-AiRLiNE", "Quantum Of Solace", 2008)]
    [InlineData("Film.2020.RERIP.MULTi.VFF.1080p.BluRay.x264-TEAM", "Film", 2020)]
    [InlineData("Film.2020.Q7VX.MULTi.VFF.1080p.WEB.x264-TEAM", "Film", 2020)]
    [InlineData("Film.2020.ABCde.MULTi.VFF.1080p.WEB.x264-TEAM", "Film", 2020)]
    [InlineData("2001.A.Space.Odyssey.1968.RERip.MULTi.1080p.BluRay.x264-TEAM", "2001 A Space Odyssey", 1968)]
    [InlineData("The.RERip.Story.2020.MULTi.1080p.WEB.x264-TEAM", "The RERip Story", 2020)]
    [InlineData("The.RERip.MULTi.1080p.WEB.x264-TEAM", "The RERip", null)]
    [InlineData("Film.2020.RERip.MULTi.1080p.WEB.AAC-TEAM", "Film 2020 RERip", null)]
    [InlineData("Film.2020.RERip.Q7VX.MULTi.1080p.WEB.x264-TEAM", "Film 2020 RERip Q7VX", null)]
    [InlineData("Film.2019.2020.RERip.MULTi.1080p.WEB.x264-TEAM", "Film 2019 2020 RERip", null)]
    [InlineData("Film.2020.RERip.MULTi.1080p.Q7VX.WEB.x264-TEAM", "Film 2020 RERip", null)]
    [InlineData("Space.1999.UFO.MULTi.1080p.WEB.x264-TEAM", "Space 1999 UFO", null)]
    [InlineData("Film.2020.EXT.MULTi.1080p.BluRay.x264-TEAM", "Film 2020 EXT", null)]
    public void Parse_UnknownLabelAfterYearRequiresStrongTechnicalContext(
        string raw, string title, int? year)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);
        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
        Assert.Equal("1080p", parsed.Resolution);
    }

    [Theory]
    [InlineData("2026.FRENCH1080p.WEB.H264", "1080p", "WEB", "x264")]
    [InlineData("2026.MULTi2160p.WEB.H265", "2160p", "WEB", "x265")]
    [InlineData("2026.VFF1080p.WEB.H264", "1080p", "WEB", "x264")]
    [InlineData("2026.FRENCH.1080pBluRay.x264", "1080p", "BluRay", "x264")]
    [InlineData("2026.FRENCH.1080p.WEBRipx265", "1080p", "WEBRip", "x265")]
    [InlineData("2026.FRENCH.1080pWEBH264", "1080p", "WEB", "x264")]
    [InlineData("2026.FRENCH1080pWEBH264", "1080p", "WEB", "x264")]
    [InlineData("2026FRENCH1080p.WEB.H264", "1080p", "WEB", "x264")]
    [InlineData("2026.FRENCH.1080p.WEB.H264", "1080p", "WEB", "x264")]
    [InlineData("2026.FRENCH1080p.WEB.H264.DTS.5.1", "1080p", "WEB", "x264")]
    [InlineData("2026.FRENCH.1080p.WEBRipx265.HDR10.AAC.2.0", "1080p", "WEBRip", "x265")]
    public void Parse_GluedVideoTokensPreserveIdentityAndFormat(
        string suffix, string resolution, string source, string codec)
    {
        var raw = $"The.Beast.{suffix}-TeamFlix.mkv";
        var parser = new TitleParser();
        var parsed = parser.Parse(raw, UnifiedCategory.Film);

        Assert.Equal("The Beast", parsed.TitleClean);
        Assert.Equal(2026, parsed.Year);
        Assert.Equal(resolution, parsed.Resolution);
        Assert.Equal(source, parsed.Source);
        Assert.Equal(codec, parsed.Codec);
        Assert.Equal("TeamFlix", parsed.ReleaseGroup);

        var query = Assert.Single(SearchCandidateGenerator.Generate(
            new(raw, UnifiedCategory.Film)));

        Assert.Equal("The Beast", query.Title);
        Assert.Equal(2026, query.Year);
        Assert.Equal(CandidateYearEvidence.Parsed, query.YearEvidence);

        var (_, temporal) = parser.ParseWithTemporalEvidence(
            raw, UnifiedCategory.Film);

        Assert.Contains(temporal, occurrence =>
            occurrence.Value == "2026" &&
            occurrence.Start == raw.IndexOf("2026", StringComparison.Ordinal) &&
            occurrence.Length == 4 &&
            occurrence.Interpretations.Any(i => i.Role == TemporalRole.WorkYear));
    }

    [Theory]
    [InlineData("Fahrenheit451.1966.FRENCH.1080p.BluRay.x264-TEAM", "Fahrenheit451", 1966)]
    [InlineData("The.Webmaster.2020.FRENCH.1080p.WEB.H264-TEAM", "The Webmaster", 2020)]
    public void Parse_GluedVideoRecognitionPreservesNaturalTitles(
        string raw, string title, int year)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);
        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
    }

    [Theory]
    [InlineData(UnifiedCategory.Film, "The.Beast.2026")]
    [InlineData(UnifiedCategory.Animation, "Zootopia.2.2025")]
    [InlineData(UnifiedCategory.Serie, "The.Lowdown.2025.S01E02")]
    [InlineData(UnifiedCategory.Serie, "Fear.The.Walking.Dead.2015.S08")]
    [InlineData(UnifiedCategory.Serie, "Show.S01E02")]
    [InlineData(UnifiedCategory.Anime, "Show.2020.S01E03")]
    [InlineData(UnifiedCategory.Emission, "La.Fureur.2026.20261205")]
    [InlineData(UnifiedCategory.Spectacle, "Mon.Spectacle.2026")]
    public void Parse_GluedVideoTokensMatchDelimitedProjection(UnifiedCategory category, string prefix)
    {
        var parser = new TitleParser();
        var normal = parser.Parse(prefix + ".MULTi.1080p.WEB.H264-TEAM", category);
        var glued = parser.Parse(prefix + ".MULTi1080pWEBH264-TEAM", category);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(normal),
            System.Text.Json.JsonSerializer.Serialize(glued));
        Assert.Equal("1080p", glued.Resolution);
        Assert.Equal("WEB", glued.Source);
        Assert.Equal("x264", glued.Codec);
        Assert.Equal("TEAM", glued.ReleaseGroup);
    }

    [Fact]
    public void Parse_GluedYearRetainsOriginalOffsetWithLeadingWhitespace()
    {
        const string raw = "  The.Beast.2026FRENCH1080p.WEB.H264-TEAM";
        var (parsed, temporal) = new TitleParser().ParseWithTemporalEvidence(raw, UnifiedCategory.Film);
        Assert.Equal(2026, parsed.Year);
        Assert.Contains(temporal, t => t.Value == "2026" &&
            t.Start == raw.IndexOf("2026", StringComparison.Ordinal) && t.Length == 4);
    }

    [Fact]
    public void Parse_UnknownVideoLabelPreservesNumberedEpisodeScope()
    {
        const string raw = "12.12.12.S01E06.MULTi.VFF.1080p.Q7VX.WEB.x264-TEAM";
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Serie);
        Assert.Equal("12 12 12", parsed.TitleClean);
        Assert.Null(parsed.Year);
        Assert.Equal(1, parsed.Season);
        Assert.Equal(6, parsed.Episode);
        Assert.Equal("1080p", parsed.Resolution);
        var query = Assert.Single(SearchCandidateGenerator.Generate(new(raw, UnifiedCategory.Serie)));
        Assert.Equal("12 12 12", query.Title);
        Assert.Null(query.Year);
    }

    [Fact]
    public void Parse_UnknownVideoLabelsDoNotBridgeBothSidesOfTheResolution()
    {
        const string raw = "Film.2020.VFF.Q7VY.AD.1080p.Q7VX.WEB.x264-TEAM";
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);
        Assert.Contains("Q7VY", parsed.TitleClean);
        Assert.Equal("1080p", parsed.Resolution);
    }

    [Theory]
    [InlineData("A.Q7VX.Story.1080p.WEB.x264-TEAM", "A Q7VX Story")]
    [InlineData("Film.2020.FRENCH.1080p.Q7VX.WEB.AAC-TEAM", "Film 2020 FRENCH 1080p Q7VX")]
    public void Parse_UnknownLabelsCannotStartTheSuffixOrBridgeWeakEvidence(string raw, string title)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);
        Assert.Equal(title, parsed.TitleClean);
    }

    [Theory]
    [InlineData("Moonwalkers.2015.MULTi.1080p.mHD.BluRay.x264.AC3-TEAM", "Moonwalkers", 2015, "1080p", "BluRay", "x264")]
    [InlineData("Detroit.2017.MULTI.VFF.1080P.mHD.X264.AC3-TEAM", "Detroit", 2017, "1080p", null, "x264")]
    [InlineData("Spider-Man.Brand.New.Day.2026.IMAX.MULTI.VF2.2160p.CORE.WEB-DL.DV.HDR10+.DDP.Atmos.5.1.HEVC-TEAM.FRENCH", "Spider-Man Brand New Day", 2026, "2160p", "WEB-DL", "x265")]
    [InlineData("Nuremberg.2025.MULTi.VFF.2160p.DV.HDR.FULL.DISC.TrueHD.5.1.HEVC-TEAM", "Nuremberg", 2025, "2160p", null, "x265")]
    [InlineData("Fortress.2012.MULTi.VFF.1080p.COMPLETE.Bluray.DTS-HD.MA.5.1.AVC-TEAM", "Fortress", 2012, "1080p", "BluRay", "x264")]
    [InlineData("La.Grande.Vadrouille.1966.RESTORED.VFF.2160p.COMPLETE.UHD.BluRay.DV.HDR10.DTS-HD.MA.2.0.HEVC-TEAM", "La Grande Vadrouille", 1966, "2160p", "BluRay", "x265")]
    [InlineData("Les.Bronzés.1978.VOF.2160p.BluRayx265.DoVi.HDR.DTS-HDMA.5.1-TEAM.mkv", "Les Bronzés", 1978, "2160p", "BluRay", "x265")]
    [InlineData("The.Crow.Salvation.2000.MULTI.VFF.1080p.BuRay.ReMuX.DTS.HD.MA.5.1.AVC-TEAM.mkv", "The Crow Salvation", 2000, "1080p", "BluRay", "x264")]
    [InlineData("Diamants.sur.Canapé.1961.1080p.MULT.Bluray x264.AC3-TEAM", "Diamants sur Canapé", 1961, "1080p", "BluRay", "x264")]
    [InlineData("The.Abyss.1989.Director's.Cut.MULTi.VFi.2160p.Ultimate.Collectors.Edition.4K.Remaster.UHD.BluRay.REMUX.DV.HDR.HEVC.TrueHD.7.1.Atmos-TEAM.mkv", "The Abyss", 1989, "2160p", "BluRay", "x265")]
    public void Parse_ContextualBridgesKeepTitleAndFormatInSync(
        string raw, string title, int year, string resolution, string? source, string codec)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
        Assert.Equal(resolution, parsed.Resolution);
        Assert.Equal(source, parsed.Source);
        Assert.Equal(codec, parsed.Codec);
    }

    [Theory]
    [InlineData("Core")]
    [InlineData("mHD")]
    [InlineData("Full Disc")]
    [InlineData("Complete")]
    [InlineData("BuRay")]
    [InlineData("BluRayx265")]
    [InlineData("WEBRipx265")]
    [InlineData("WEBH264")]
    [InlineData("MULT")]
    public void Parse_BridgeWordsBeforeTheFormatRemainPartOfTheTitle(string word)
    {
        var parser = new TitleParser();
        var trailing = parser.Parse($"The.{word}.1080p.WEB-DL.x264-TEAM", UnifiedCategory.Film);
        var interior = parser.Parse($"The.1080p.{word}.Story.2020.WEB-DL.x264-TEAM", UnifiedCategory.Film);

        Assert.Equal($"The {word}", trailing.TitleClean);
        Assert.Equal("1080p", trailing.Resolution);
        Assert.Equal($"The 1080p {word} Story", interior.TitleClean);
        Assert.Equal(2020, interior.Year);
        Assert.Null(interior.Resolution);
        Assert.Equal("WEB-DL", interior.Source);
        Assert.Equal("x264", interior.Codec);
    }

    [Theory]
    [InlineData("The.1080p.CORE")]
    [InlineData("The.1080p.CORE.PROPER")]
    public void Parse_BridgeWithoutFollowingTechnicalEvidenceDoesNotEstablishSuffix(string raw)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);

        Assert.Equal("The 1080p CORE", parsed.TitleClean);
        Assert.Null(parsed.Resolution);
    }

    [Fact]
    public void Parse_ContextualBridgeLeavesSeriesYearHypothetical()
    {
        var (parsed, temporal) = new TitleParser().ParseWithTemporalEvidence(
            "Show.2020.S01E02.MULTi.1080p.CORE.WEB-DL.x264-TEAM", UnifiedCategory.Serie);

        Assert.Equal("Show", parsed.TitleClean);
        Assert.Equal(2020, parsed.Year);
        Assert.Equal(1, parsed.Season);
        Assert.Equal(2, parsed.Episode);
        Assert.Equal("1080p", parsed.Resolution);
        Assert.Contains(temporal, occurrence =>
            occurrence.Interpretations.Any(evidence => evidence.Role == TemporalRole.WorkYearHypothesis));
    }

    [Theory]
    [InlineData("American.Psycho.2000.MULTi.2160p.BDRemux.10bits.HDR.DTS-HD.MA.5.1.TrueHD.Atmos.7.1.H265", "American Psycho", 2000, "2160p")]
    [InlineData("36th.Precinct.2004.MULTi.2160p.BDRemux.10bits.DV.HDR.DTS-HD.MA.5.1.H265-NAHOM", "36th Precinct", 2004, "2160p")]
    [InlineData("Mes.heros.2012.VOF.1080p.FRTV.WEB-DL.H.264.AAC.2.0-Caren.mkv", "Mes heros", 2012, "1080p")]
    [InlineData("Le.Roi.de.Paris.1995.VOF.1080p.TV5M.WEB-DL.H.264.AAC.2.0-Caren.mkv", "Le Roi de Paris", 1995, "1080p")]
    [InlineData("La.Bataille.du.rail.1946.REMASTERED.VOF.1080p.TV5P.WEB-DL.H.264.AAC.2.0-Caren.mkv", "La Bataille du rail", 1946, "1080p")]
    [InlineData("Toute.première.fois.2015.VOF.1080p.AMAZN.WEB-DL.H.264.EAC3.5.1-Caren.mkv", "Toute première fois", 2015, "1080p")]
    public void Parse_KnownDistributionTagsBridgeTechnicalSequence(string raw, string title, int year, string resolution)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);

        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
        Assert.Equal(resolution, parsed.Resolution);
    }

    [Fact]
    public void Parse_SeriesDistributionTagPreservesEpisodeAndTechnicalFields()
    {
        var parsed = new TitleParser().Parse("Show.S01E02.VOF.1080p.FRTV.WEB-DL.H.264-TEAM", UnifiedCategory.Serie);

        Assert.Equal("Show", parsed.TitleClean);
        Assert.Null(parsed.Year);
        Assert.Equal(1, parsed.Season);
        Assert.Equal(2, parsed.Episode);
        Assert.Equal("1080p", parsed.Resolution);
        Assert.Equal("WEB-DL", parsed.Source);
        Assert.Equal("x264", parsed.Codec);
        Assert.Equal("TEAM", parsed.ReleaseGroup);
    }

    [Theory]
    [InlineData("BDRemux")]
    [InlineData("FRTV")]
    [InlineData("TV5M")]
    [InlineData("TV5P")]
    [InlineData("AMAZN")]
    public void Parse_DistributionLikeTitleWordsAreNotSuffixAnchors(string word)
    {
        var parser = new TitleParser();
        var embedded = parser.Parse($"The.{word}.Story.2020.1080p.WEB-DL.x264-TEAM", UnifiedCategory.Film);
        var trailing = parser.Parse($"The.{word}.1080p.WEB-DL.x264-TEAM", UnifiedCategory.Film);

        Assert.Equal($"The {word} Story", embedded.TitleClean);
        Assert.Equal(2020, embedded.Year);
        Assert.Equal($"The {word}", trailing.TitleClean);
        Assert.Null(trailing.Year);
    }

    [Fact]
    public void Parse_UnknownWordsStillBreakTechnicalSequence()
    {
        var parsed = new TitleParser().Parse("The.1080p.Unknown.Story.2020.WEB-DL.x264-TEAM", UnifiedCategory.Film);

        Assert.Equal("The 1080p Unknown Story", parsed.TitleClean);
        Assert.Equal(2020, parsed.Year);
    }

    [Theory]
    [InlineData(UnifiedCategory.Animation)]
    [InlineData(UnifiedCategory.Emission)]
    public void Parse_DistributionTagRecognitionDoesNotExtendToOtherCategories(UnifiedCategory category)
    {
        var parsed = new TitleParser().Parse("American.Psycho.2000.MULTi.2160p.BDRemux.10bits.HDR.DTS-HD.MA.5.1.H265", category);

        Assert.Equal("American Psycho 2000 MULTi 2160p BDRemux", parsed.TitleClean);
        Assert.Null(parsed.Year);
    }

    // Public work titles; private release signatures replaced with structural equivalents.
    // These are lexical parser references, never assertions of provider identity.
    [Theory]
    [InlineData("Miyazaki.Ponyo.Sur.La.Falaise.2008.FRENCH.BRRip.x264.AC3-TEAM.ONE", "Miyazaki Ponyo Sur La Falaise", 2008, "TEAM.ONE", "BluRay", "x264")]
    [InlineData("Casino.1995.VFF.SD.BDRip.AAC.2.0.x264-TEAM", "Casino", 1995, "TEAM", "BluRay", "x264")]
    [InlineData("Ce.Que.Mes.Yeux.Ont.Vu.2007.VFF.SD.DVDRip.AAC.2.0.x264-TEAM", "Ce Que Mes Yeux Ont Vu", 2007, "TEAM", "DVDRip", "x264")]
    [InlineData("Yu-Gi-Oh.Reunis.Au.Dela.Du.temps.2010.MULTI.1080p.BRRip.x265.AAC-TEAM.ONE.FRENCH", "Yu-Gi-Oh Reunis Au Dela Du temps", 2010, "TEAM.ONE.FRENCH", "BluRay", "x265")]
    [InlineData("Maboroshi.2023.MULTi.AD.1080p.WEB.DDP5.1.X264.TEAM.FRENCH", "Maboroshi", 2023, null, "WEB", "x264")]
    [InlineData("Film.2020.VFF.AD.DSNP.1080p.WEB.HDR10Plus.EAC3.5.1.H265-TEAM", "Film", 2020, "TEAM", "WEB", "x265")]
    [InlineData("Film.2020.VFF.SD.DVDRip.PCM.1.0.MPEG2-TEAM", "Film", 2020, "TEAM", "DVDRip", "MPEG2")]
    [InlineData("Film.2020.1080p.AMZN.WEB-DL.H.264.UnknownDistribution-TEAM", "Film", 2020, null, "WEB-DL", "x264")]
    [InlineData("The.DTS.Story.2020.1080p.WEB-DL.x264-TEAM", "The DTS Story", 2020, "TEAM", "WEB-DL", "x264")]
    [InlineData("The.AD.Story.2020.1080p.WEB-DL.x264-TEAM", "The AD Story", 2020, "TEAM", "WEB-DL", "x264")]
    [InlineData("The.PCM.Story.2020.1080p.WEB-DL.x264-TEAM", "The PCM Story", 2020, "TEAM", "WEB-DL", "x264")]
    [InlineData("The.SD.Story.2020.1080p.WEB-DL.x264-TEAM", "The SD Story", 2020, "TEAM", "WEB-DL", "x264")]
    [InlineData("The.AMZN.Story.2020.1080p.WEB-DL.x264-TEAM", "The AMZN Story", 2020, "TEAM", "WEB-DL", "x264")]
    [InlineData("The.NTFLX.Story.2020.1080p.WEB-DL.x264-TEAM", "The NTFLX Story", 2020, "TEAM", "WEB-DL", "x264")]
    [InlineData("The.Ad.2020.1080p.WEB-DL.x264-TEAM", "The Ad", 2020, "TEAM", "WEB-DL", "x264")]
    [InlineData("The.Last.King.Of.Scotland.2006.PROPER.MULTi.VFF.1080p.BluRay.x264-TEAM", "The Last King Of Scotland", 2006, "TEAM", "BluRay", "x264")]
    [InlineData("Twilight.Chapitre.3.Hesitation.2010.MULTI.VF2.2160p.HYBRID.BluRay.DV.HDR10.AAC.5.1.x265-TEAM", "Twilight Chapitre 3 Hesitation", 2010, "TEAM", "BluRay", "x265")]
    [InlineData("Film.2025.VFF.BDRip.AAC2.0.x264-TEAM", "Film", 2025, "TEAM", "BluRay", "x264")]
    [InlineData("Film.2025.1080p.PAPR.WEB-DL.H.264-TEAM", "Film", 2025, "TEAM", "WEB-DL", "x264")]
    [InlineData("Film.2025.1080p.DISNEY.WEBRip.H.264-TEAM", "Film", 2025, "TEAM", "WEBRip", "x264")]
    [InlineData("Film.2025.1080p.WEB.HDR10P.H265-TEAM", "Film", 2025, "TEAM", "WEB", "x265")]
    [InlineData("Lilo.Et.Stitch.2002.FRENCH.DVDRiP.X264.AC3.UnknownTranslation", "Lilo Et Stitch", 2002, null, "DVDRip", "x264")]
    [InlineData("Lupin.Iii.Le.Tombeau.De.Daisuke.Jigen.MULTi.1080p.BLURAY.X265.UnknownTranslation", "Lupin Iii Le Tombeau De Daisuke Jigen", null, null, "BluRay", "x265")]
    [InlineData("Les.Aventures.De.Tintin.Les.Cigares.Du.Pharaon.1991.MULTi.1080p.BLURAY.X264-TEAM.FRENCH", "Les Aventures De Tintin Les Cigares Du Pharaon", 1991, "TEAM.FRENCH", "BluRay", "x264")]
    [InlineData("Les.Octonauts.Et.La.Grande.Barriere.De.Corail.1080p.MULTi.WEB.H264.UnknownTranslation", "Les Octonauts Et La Grande Barriere De Corail", null, null, "WEB", "x264")]
    [InlineData("Lilo.Stitch.2002.MULTi.VF2.1080p.BLURAY.X265.10BiT.OPUS.51.UnknownTranslation", "Lilo Stitch", 2002, null, "BluRay", "x265")]
    [InlineData("Lodyssee.De.Pi.2012.MULTi.VFF.VO.VFQ.1080p.BLURAY.X264.AC3.UnknownTranslation", "Lodyssee De Pi", 2012, null, "BluRay", "x264")]
    [InlineData("Lucky.Luke.La.Ballade.Des.Dalton.1978.FRENCH.1080p.WEB.H264.UnknownSignature", "Lucky Luke La Ballade Des Dalton", 1978, null, "WEB", "x264")]
    [InlineData("Mononoke.The.Movie.Chapter.II.The.Ashes.of.Rage.2025.MULTi.AD.1080p.NF.WEB.DV.HDR.H265-TEAM.FRENCH", "Mononoke The Movie Chapter II The Ashes of Rage", 2025, "TEAM.FRENCH", "WEB", "x265")]
    [InlineData("Les.Contes.du.pommier.2025.FRENCH.AD.CNLP.1080p.WEB.x264-TEAM", "Les Contes du pommier", 2025, "TEAM", "WEB", "x264")]
    [InlineData("La.Maldiction.De.Provins.2019.VFF.1080p.HDTV.AAC.2.0.H264-TEAM.FRENCH", "La Maldiction De Provins", 2019, "TEAM.FRENCH", "HDTV", "x264")]
    [InlineData("La.Belle.et.l.Empereur.1959.VFF.SD.DVDRip.AAC.2.0.x264-TEAM", "La Belle et l Empereur", 1959, "TEAM", "DVDRip", "x264")]
    [InlineData("Song.For.A.Raggy.Boy.2003.VOSTFR.SD.MP3.2.0.XviD-TEAM", "Song For A Raggy Boy", 2003, "TEAM", null, "XviD")]
    [InlineData("The.Ad.1080p.WEB-DL.x264-TEAM", "The Ad", null, "TEAM", "WEB-DL", "x264")]
    [InlineData("The.SD.1080p", "The SD", null, null, null, null)]
    [InlineData("The.PCM.1080p", "The PCM", null, null, null, null)]
    [InlineData("The.AD.1080p.WEB-DL.x264-TEAM", "The AD", null, "TEAM", "WEB-DL", "x264")]
    [InlineData("The.IT.1080p.WEB-DL.x264-TEAM", "The IT", null, "TEAM", "WEB-DL", "x264")]
    [InlineData("Film.2020.576p", "Film 2020", null, null, null, null)]
    public void Parse_VideoSequencePreservesTheTitle(string raw, string title, int? year, string? group, string? source, string? codec)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);
        Assert.Equal(title, parsed.TitleClean);
        Assert.Equal(year, parsed.Year);
        Assert.Equal(group, parsed.ReleaseGroup);
        Assert.Equal(source, parsed.Source);
        Assert.Equal(codec, parsed.Codec);
        Assert.Equal("movie", parsed.MediaType);
        Assert.Null(parsed.Season);
        Assert.Null(parsed.Episode);
    }

    [Theory]
    [InlineData("Bodycam.v0.8.12.19346.WIN.X64.MULTI.PORTABLE.PREACTIVED-TEAM", "Bodycam")]
    [InlineData("The.Dark.Pictures.Anthology.Directive.8020.V26268280.WIN.X64.MULTI.PORTABLE.PREACTIVED-TEAM", "The Dark Pictures Anthology Directive 8020")]
    [InlineData("Cyberpunk.2077.v2.5.WIN.UnknownDistribution-TEAM", "Cyberpunk 2077")]
    [InlineData("F1.2026.Update.v1.2.WIN.PREACTIVED-TEAM", "F1 2026")]
    [InlineData("Portal.2.v1.2.WIN.UnknownDistribution-TEAM", "Portal 2")]
    [InlineData("The.Update.Story.v1.2.WIN.PREACTIVED-TEAM", "The Update Story")]
    [InlineData("The.Linux.Tycoon.v1.2.WIN.PREACTIVED-TEAM", "The Linux Tycoon")]
    [InlineData("The.Origin.PC-GOG", "The Origin")]
    [InlineData("Game.Deluxe.Edition.The.Return.v1.2.WIN.PREACTIVED-TEAM", "Game Deluxe Edition The Return")]
    [InlineData("Game.Title.(Build.26227185.+.2.DLCs)-[CODEX.Repack]", "Game Title")]
    [InlineData("Game.2.(v1.0.20261103.004.+.DLC)-[CODEX.Repack]", "Game 2")]
    [InlineData("Game.2.[CODEX.HV.Repack]", "Game 2")]
    [InlineData("Croc.2.Kingdom.of.the.Gobbos-[CODEX.Repack]", "Croc 2 Kingdom of the Gobbos")]
    [InlineData("Game.Keeper.Somebody.Messed.Up.My.Shop!-[CODEX.Repack]", "Game Keeper Somebody Messed Up My Shop!")]
    [InlineData("Game.Title.(+.2.DLCs)-[CODEX.Repack]", "Game Title")]
    [InlineData("Game.Title.(Bonus.OST).v1.0-GOG", "Game Title")]
    public void Parse_GameSequencePreservesNamesAndNumbers(string raw, string title)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.JeuWindows);
        Assert.Equal(title, parsed.TitleClean);
        Assert.Null(parsed.Year);
        Assert.Equal("game", parsed.MediaType);
        Assert.Null(parsed.Season);
        Assert.Null(parsed.Episode);
    }

    [Fact]
    public void Parse_CompoundGroupAfterCodec_DoesNotUseLastHyphen()
    {
        var parsed = new TitleParser().Parse("Show.S01E02.1080p.WEB-DL.x264-TEAM-ONE.CR", UnifiedCategory.Serie);
        Assert.Equal("Show", parsed.TitleClean);
        Assert.Equal("TEAM-ONE.CR", parsed.ReleaseGroup);
        Assert.Equal(1, parsed.Season);
        Assert.Equal(2, parsed.Episode);
        Assert.Equal("WEB-DL", parsed.Source);
        Assert.Equal("1080p", parsed.Resolution);
    }

    [Theory]
    [InlineData("DVDay.mkv", "DVDay")]
    [InlineData("Team-One.FR.MP4", "Team-One.FR")]
    [InlineData("Team_One.DuO.aVi", "Team_One.DuO")]
    [InlineData("Team-One.FR", "Team-One.FR")]
    [InlineData("Team.mkv.FRENCH", "Team.mkv.FRENCH")]
    [InlineData("Team.mkv.mkv", "Team")]
    [InlineData("Team.2026", "Team.2026")]
    [InlineData("Team.mkv2", "Team.mkv2")]
    [InlineData("x265.mkv", null)]
    public void Parse_VideoGroupRemovesOnlyTerminalContainerExtensions(string signature, string? expected)
    {
        var parsed = new TitleParser().Parse($"Film.2020.1080p.WEB-DL.x264-{signature}", UnifiedCategory.Film);

        Assert.Equal(expected, parsed.ReleaseGroup);
    }

    [Fact]
    public void Parse_ExtensionAloneDoesNotEstablishGroup()
    {
        var parsed = new TitleParser().Parse("Half-Life.mkv", UnifiedCategory.Film);

        Assert.Null(parsed.ReleaseGroup);
    }

    [Fact]
    public void Parse_EmissionAndAnimationContractsRemainUnchanged()
    {
        var parser = new TitleParser();
        var emission = parser.Parse("Show.S21E15.02.11.2026.VFF.1080p.WEB.H264-TEAM", UnifiedCategory.Emission);
        Assert.Equal("2026-11-02", emission.AirDate);
        Assert.Equal(21, emission.Season);
        Assert.Equal(15, emission.Episode);
        var animation = parser.Parse("Show.S01E03.1080p.WEB.H264-TEAM", UnifiedCategory.Animation);
        Assert.Equal("movie", animation.MediaType);
        Assert.Null(animation.Season);
        Assert.Null(animation.Episode);
        Assert.Contains("S01E03", animation.TitleClean);
    }
}
