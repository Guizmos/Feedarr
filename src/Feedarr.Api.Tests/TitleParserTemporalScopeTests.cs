using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class TitleParserTemporalScopeTests
{
    [Fact]
    public void SeparatesHypotheticalWorkYearFromEpisodeDateAndSubject()
    {
        const string raw = "Echappees.Belles.2006.S21E13.Portugal.Les.Tresors.Caches.De.L.Algarve.12.12.2026.VFF.1080p.WEB.AAC.2.0.H264-APC";
        var reading = new TitleInterpretation(raw).Read(UnifiedCategory.Emission);

        Assert.Equal("Echappees Belles", reading.Parsed.TitleClean);
        Assert.Equal(2006, reading.Parsed.Year);
        Assert.Equal(2026, reading.Parsed.BroadcastYear);
        Assert.Equal("2026-12-12", reading.Parsed.AirDate);
        Assert.Equal("Portugal Les Tresors Caches De L Algarve", reading.Parsed.EpisodeSubject);
        Assert.Equal(21, reading.Parsed.Season);
        Assert.Equal(13, reading.Parsed.Episode);
        Assert.Contains(reading.Temporal, occurrence => occurrence.Value == "2006" &&
            occurrence.Interpretations.Any(evidence => evidence.Role == TemporalRole.WorkYearHypothesis));
        Assert.Contains(reading.Temporal, occurrence => occurrence.Value == "2026-12-12" &&
            occurrence.Interpretations.Any(evidence => evidence.Role == TemporalRole.EpisodeDate));
    }

    [Theory]
    [InlineData(UnifiedCategory.Serie)]
    [InlineData(UnifiedCategory.Emission)]
    public void DatedDocumentaryDoesNotGetAWorkYear(UnifiedCategory category)
    {
        const string raw = "Decouverte.2026.12.13.DOC.FRENCH.720p.WEB.H264-BAWLS";
        var parsed = new TitleParser().Parse(raw, category);

        Assert.Equal("Decouverte", parsed.TitleClean);
        Assert.Null(parsed.Year);
        Assert.Equal(2026, parsed.BroadcastYear);
        Assert.Equal("2026-12-13", parsed.AirDate);
        var query = Assert.Single(SearchCandidateGenerator.Generate(new(raw, category)));
        Assert.Equal("Decouverte", query.Title);
        Assert.Null(query.Year);
    }

    [Theory]
    [InlineData("Alice.2026.S01E02.FRENCH.WEB.H264-BAWLS", UnifiedCategory.Serie, "Alice", 2026)]
    [InlineData("Letterkenny.2016.S01E01.VOSTFR.FANSUB.1080p.Webrip.DDP.2.0.x265-NOTAG", UnifiedCategory.Serie, "Letterkenny", 2016)]
    [InlineData("Ici.Tout.Commence.2020.S07E78.VFF.1080p.HDTV.VORBIS.2.0.x265-Madigan.FRENCH", UnifiedCategory.Serie, "Ici Tout Commence", 2020)]
    [InlineData("Jobs.De.Bras.2008.S01E01.VFQ.480p.SDTV.MP3.2.0.XVID-Ampli", UnifiedCategory.Emission, "Jobs De Bras", 2008)]
    public void QualifiedFormatsSupportAnIndependentYearHypothesis(string raw, UnifiedCategory category, string expected, int year)
    {
        var reading = new TitleInterpretation(raw).Read(category);

        Assert.Equal(expected, reading.Parsed.TitleClean);
        Assert.Equal(year, reading.Parsed.Year);
        Assert.Contains(reading.Temporal, occurrence => occurrence.Value == year.ToString() &&
            occurrence.Interpretations.Any(evidence => evidence.Role == TemporalRole.WorkYearHypothesis));
    }

    [Fact]
    public void ProjectsBareEpisodeYearAsHypotheticalBroadcastEvidence()
    {
        var reading = new TitleInterpretation("Programme.S02E03.2020.VFF.1080p.WEB.x264-TEAM").Read(UnifiedCategory.Serie);

        Assert.Null(reading.Parsed.Year);
        Assert.Equal(2020, reading.Parsed.BroadcastYear);
        Assert.Null(reading.Parsed.AirDate);
        Assert.Contains(reading.Temporal, occurrence => occurrence.Interpretations.Any(evidence =>
            evidence is { Role: TemporalRole.BroadcastYear, Confidence: TemporalConfidence.Hypothetical }));
    }

    [Fact]
    public void RemovesQualifiedCreditButPreservesOrdinaryParentheses()
    {
        var parser = new TitleParser();
        var credited = parser.Parse("Wanda (Barbara Loden - 1970) [vostf - 1080p remux]", UnifiedCategory.Film);
        Assert.Equal("Wanda", credited.TitleClean);
        Assert.Equal(1970, credited.Year);
        var ordinary = parser.Parse("Wanda (The Sequel) (1970) 1080p BluRay x264", UnifiedCategory.Film);
        Assert.Equal("Wanda (The Sequel)", ordinary.TitleClean);
    }

    [Fact]
    public void ExposesOnlyDocumentedTrailingAlternateTitle()
    {
        const string raw = "The.Ministry.of.Time.S01.FRENCH.1080p.WEB.H265-FW (Le Ministère du Temps)";
        var reading = new TitleInterpretation(raw).Read(UnifiedCategory.Serie);

        Assert.Equal("The Ministry of Time", reading.Parsed.TitleClean);
        Assert.Equal("FW", reading.Parsed.ReleaseGroup);
        var alternate = Assert.Single(reading.Segments, segment => segment.Kind == "alternate_title");
        Assert.Equal("Le Ministère du Temps", raw.Substring(alternate.Start, alternate.Length));
        var edition = new TitleInterpretation("Film.2020.1080p.WEB.H264-TEAM (Director's Cut)").Read(UnifiedCategory.Film);
        Assert.DoesNotContain(edition.Segments, segment => segment.Kind == "alternate_title");
    }

    [Theory]
    [InlineData("Film.2020.VFF.1080p.PDTV.x264-TEAM", "1080p", "PDTV")]
    [InlineData("Film.2020.VFF.1080p.Workprint.x264-TEAM", "1080p", "Workprint")]
    [InlineData("Film.2020.VFF.1080p.CAM.x264-TEAM", "1080p", "CAM")]
    [InlineData("Film.2020.VFF.1080p.1920x1080.x264-TEAM", "1080p", null)]
    [InlineData("Film.2020.VFF.1920x1080.WEB-DL.x264-TEAM", null, "WEB-DL")]
    public void DistinguishesExplicitSourcesAndScanAgnosticDimensions(string raw, string? resolution, string? source)
    {
        var parsed = new TitleParser().Parse(raw, UnifiedCategory.Film);

        Assert.Equal("Film", parsed.TitleClean);
        Assert.Equal(2020, parsed.Year);
        Assert.Equal(resolution, parsed.Resolution);
        Assert.Equal(source, parsed.Source);
    }
}
