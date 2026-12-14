using System.Text.Json;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class TitleParserTemporalEvidenceTests
{
    private readonly TitleParser _parser = new();

    [Theory]
    [InlineData("  The.Americans.2013.VFF.1080p.WEBRip.EAC3.5.1.AV1-TEAM  ", "2013")]
    [InlineData("L.Imperatrice.2022.INTEGRALE.VFF.1080p.WEBRip.x265-TEAM", "2022")]
    [InlineData("Mayans.MC.2018.INTEGRALE.VFF.1080p.WEBRip.x265-TEAM", "2018")]
    public void BareSeriesYearStaysHypotheticalWithRawOffsets(string raw, string year)
    {
        var (parsed, temporal) = _parser.ParseWithTemporalEvidence(raw, UnifiedCategory.Serie);
        var occurrence = Assert.Single(temporal);
        Assert.Equal(year, raw.Substring(occurrence.Start, occurrence.Length));
        Assert.Equal(TemporalRole.WorkYearHypothesis, Assert.Single(occurrence.Interpretations).Role);
        Assert.Equal(TemporalConfidence.Hypothetical, occurrence.Interpretations[0].Confidence);
        Assert.Equal(JsonSerializer.Serialize(_parser.Parse(raw, UnifiedCategory.Serie)), JsonSerializer.Serialize(parsed));
    }

    [Fact]
    public void DuplicateBareYearsKeepSeparatePositionsWithoutPromotingEither()
    {
        const string raw = "Orgueil.et.Prejuges.2025.2025.S01.MULTi.VFF.AD.1080p.WEB.EAC3.5.1.x264-FRQC.FRENCH";
        var (parsed, temporal) = _parser.ParseWithTemporalEvidence(raw, UnifiedCategory.Serie);
        Assert.Equal(2025, parsed.Year); // Existing projection still carries the legacy year.
        Assert.Equal(2, temporal.Count);
        Assert.Equal(raw.IndexOf("2025", StringComparison.Ordinal), temporal[0].Start);
        Assert.Equal(raw.LastIndexOf("2025", StringComparison.Ordinal), temporal[1].Start);
        Assert.All(temporal, t => Assert.Equal(TemporalRole.WorkYearHypothesis, Assert.Single(t.Interpretations).Role));
        Assert.All(temporal, t => Assert.True(t.Uncertainty.HasFlag(TemporalUncertainty.RepeatedValue)));
    }

    [Theory]
    [InlineData("Blade.Runner.2049.2017.VFF.1080p.BluRay.x264", "2049", "2017")]
    [InlineData("23.1998.CUSTOM.GERMAN.MULTI.VFi.1080p.BluRay.HDLight.AC3.x264.mkv", "23", "1998")]
    [InlineData("2012.2009.Multi.VFF.1080p.BluRay.x265", "2012", "2009")]
    public void DifferentYearsCanRepresentTitleAndWork(string raw, string titleNumber, string workYear)
    {
        var (_, temporal) = _parser.ParseWithTemporalEvidence(raw, UnifiedCategory.Film);
        Assert.Contains(temporal, o => o.Value == titleNumber && Assert.Single(o.Interpretations).Role == TemporalRole.TitleNumber);
        Assert.Contains(temporal, o => o.Value == workYear && Assert.Single(o.Interpretations).Role == TemporalRole.WorkYear);
        Assert.All(temporal, o => Assert.False(o.Uncertainty.HasFlag(TemporalUncertainty.ConflictingEvidence)));
    }

    [Theory]
    [InlineData("1923.S02E06.1080p.WEB.x264-TEAM", false)]
    [InlineData("1923.(2022).S02E06.1080p.WEB.x264-TEAM", true)]
    public void NumericSeriesNameNeverBecomesHypotheticalYear(string raw, bool explicitYear)
    {
        var (parsed, temporal) = _parser.ParseWithTemporalEvidence(raw, UnifiedCategory.Serie);
        Assert.Equal("1923", parsed.TitleClean);
        Assert.Equal(TemporalRole.TitleNumber, Assert.Single(temporal[0].Interpretations).Role);
        Assert.Equal(explicitYear ? 2 : 1, temporal.Count);
        if (explicitYear) Assert.Equal(TemporalOrigin.DelimitedYear, Assert.Single(temporal[1].Interpretations).Origin);
    }

    [Fact]
    public void BroadcastKeepsBareProgrammeYearHypothetical()
    {
        const string raw = "Echappees.belles.2006.S16E13.La.Provence.de.Pagnol.11.12.2021.VOF.1080p.WEBRIP.AAC.2.0.x264-Notag";
        var (parsed, temporal) = _parser.ParseWithTemporalEvidence(raw, UnifiedCategory.Emission);
        Assert.Equal(2021, parsed.BroadcastYear);
        Assert.Equal("La Provence de Pagnol", parsed.EpisodeSubject);
        Assert.Equal(2006, parsed.Year);
        Assert.Equal([TemporalRole.WorkYearHypothesis, TemporalRole.TitleNumber], temporal[0].Interpretations.Select(i => i.Role));
        Assert.Equal("2021-12-11", temporal[1].Value);
        Assert.Equal(TemporalScope.Episode, Assert.Single(temporal[1].Interpretations).Scope);
    }

    [Theory]
    [InlineData("2026", false)]
    [InlineData("2025", true)]
    public void CalendarSeasonCanConcurOrConflictWithBroadcastDate(string season, bool conflict)
    {
        var raw = $"66.minutes.S{season}E13.Dimanche.22.11.2026.2026.11.22.FRENCH.1080p.WEB.AAC.2.0.H264-BYOR";
        var (parsed, temporal) = _parser.ParseWithTemporalEvidence(raw, UnifiedCategory.Emission);
        Assert.Equal(int.Parse(season), parsed.Season);
        Assert.Equal(13, parsed.Episode);
        Assert.Equal(TemporalRole.CalendarSeason, Assert.Single(temporal[0].Interpretations).Role);
        Assert.Equal(conflict, temporal[0].Uncertainty.HasFlag(TemporalUncertainty.ConflictingEvidence));
        Assert.Equal(2, temporal.Count(o => o.Value == "2026-11-22"));
        Assert.All(temporal.Skip(1), o => Assert.True(o.Uncertainty.HasFlag(TemporalUncertainty.RepeatedValue)));
    }

    [Fact]
    public void LocalAndReissueDatesRequireExplicitScope()
    {
        const string raw = "Deux.sur.la.balancoire.1962.sortie.française.1963.ressortie.2024.VFF.1080p.WEB.x264";
        var (_, temporal) = _parser.ParseWithTemporalEvidence(raw, UnifiedCategory.Film);
        Assert.Equal(TemporalRole.LocalReleaseYear, Assert.Single(temporal.Single(t => t.Value == "1963").Interpretations).Role);
        Assert.Equal(TemporalRole.ReissueYear, Assert.Single(temporal.Single(t => t.Value == "2024").Interpretations).Role);
        var (_, unlabeled) = _parser.ParseWithTemporalEvidence("Deux Sur la Balancoire 1963 1080p FR EN X264 AAC-mHDgz", UnifiedCategory.Film);
        Assert.DoesNotContain(unlabeled, t => t.Interpretations.Any(i => i.Role == TemporalRole.LocalReleaseYear));
    }

    [Fact]
    public void TwoDelimitedWorkYearsFlagContradictionRatherThanInventingACatalogueYear()
    {
        var (parsed, temporal) = _parser.ParseWithTemporalEvidence("Film.(2012).(2013).VFF.1080p.WEB.x264", UnifiedCategory.Film);
        Assert.Equal(2013, parsed.Year); // Legacy projection stays compatible.
        Assert.All(temporal, t => Assert.True(t.Uncertainty.HasFlag(TemporalUncertainty.ConflictingEvidence)));
    }

    [Fact]
    public void GameVersionDoesNotBecomeDateOrTitleYear()
    {
        var (_, temporal) = _parser.ParseWithTemporalEvidence("Game.v1.2.2026.Build.90000.WIN64-MULTI", UnifiedCategory.JeuWindows);
        Assert.Equal(TemporalRole.DistributionNumber, Assert.Single(Assert.Single(temporal).Interpretations).Role);
    }

    [Fact]
    public void AYearAfterAnEditionRetainsWorkAndEditionHypotheses()
    {
        var (_, temporal) = _parser.ParseWithTemporalEvidence("Macgruber.Unrated.2010.MULTi.VFQ.1080p.x264-LRDP.mkv", UnifiedCategory.Film);
        Assert.Equal([TemporalRole.EditionYear, TemporalRole.WorkYearHypothesis],
            Assert.Single(temporal).Interpretations.Select(i => i.Role));
    }
    [Fact]
    public void ProgrammeYearHypothesisKeepsCompetingTitleReading()
    {
        const string raw = "L.amour.est.dans.le.pre.2005.S21E20.2026-12-07.FRENCH.1080p.M6P.WEB.H264-BYOR";
        var (parsed, temporal) = _parser.ParseWithTemporalEvidence(raw, UnifiedCategory.Serie);
        Assert.Equal("L amour est dans le pre", parsed.TitleClean);
        Assert.Equal(2005, parsed.Year);
        Assert.Equal([TemporalRole.WorkYearHypothesis, TemporalRole.TitleNumber],
            temporal[0].Interpretations.Select(i => i.Role));
        Assert.True(temporal[0].Uncertainty.HasFlag(TemporalUncertainty.CompetingInterpretations));
        Assert.Equal(TemporalRole.EpisodeDate, Assert.Single(temporal[1].Interpretations).Role);
    }

    [Fact]
    public void DateLikeTextInFilmTitleDoesNotBecomeBroadcastEvidence()
    {
        var (_, temporal) = _parser.ParseWithTemporalEvidence(
            "Archive.2026-04-10.Story.MULTI.1080p.WEB.x264-GRP", UnifiedCategory.Film);
        Assert.Equal(TemporalRole.UnqualifiedDate, Assert.Single(Assert.Single(temporal).Interpretations).Role);
    }

    [Fact]
    public void MarkedCollectionRangeDoesNotIdentifyASingleWork()
    {
        var (_, temporal) = _parser.ParseWithTemporalEvidence(
            "Série.(2012-2016).INTEGRALE.MULTI.1080p.BluRay.x264", UnifiedCategory.Serie);
        Assert.Equal(2, temporal.Count);
        Assert.All(temporal, t => Assert.Equal(TemporalRole.CollectionYearBoundary, Assert.Single(t.Interpretations).Role));
    }

    [Fact]
    public void DottedNumericTitleKeepsItsWholeOriginalSpan()
    {
        const string raw = "  9.1.1.S10E03.VOSTFR.1080p.WEB-DL.EAC3.5.1.H264-NoTag";
        var (_, temporal) = _parser.ParseWithTemporalEvidence(raw, UnifiedCategory.Serie);
        var title = Assert.Single(temporal);
        Assert.Equal("9.1.1", raw.Substring(title.Start, title.Length));
        Assert.Equal(TemporalRole.TitleNumber, Assert.Single(title.Interpretations).Role);
    }

    [Fact]
    public void ADateOverlappingANumericTitleIsUnqualified()
    {
        var (_, temporal) = _parser.ParseWithTemporalEvidence(
            "12.12.12.2026.S01E04.MULTi.VFF.1080p.WEB.DDP5.1.Atmos.H264-SUPPLY", UnifiedCategory.Serie);
        var date = Assert.Single(temporal, t => t.Value == "2026-12-12");
        Assert.Equal(TemporalRole.UnqualifiedDate, Assert.Single(date.Interpretations).Role);
        Assert.True(date.Uncertainty.HasFlag(TemporalUncertainty.CompetingInterpretations));
        Assert.Contains(temporal, t => t.Interpretations[0].Role == TemporalRole.TitleNumber);
    }

}
