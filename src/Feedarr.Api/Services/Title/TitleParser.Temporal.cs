using System.Globalization;
using System.Text.RegularExpressions;
using Feedarr.Api.Models;

namespace Feedarr.Api.Services.Titles;

internal enum TemporalRole
{
    WorkYear, WorkYearHypothesis, TitleNumber, BroadcastYear, EpisodeDate,
    CalendarSeason, LocalReleaseYear, ReissueYear, EditionYear, DistributionNumber, CollectionYearBoundary,
    UnqualifiedYear, UnqualifiedDate
}

internal enum TemporalScope { Work, Title, Programme, Episode, Release, Edition, Distribution, Unknown }
internal enum TemporalConfidence { Observed, Contextual, Hypothetical }
internal enum TemporalOrigin
{
    DelimitedYear, ProjectedReleaseYear, BeforeSeason, RetainedTitle, CalendarMarker, CalendarDate,
    BroadcastProjection, EditionMarker, ExplicitReleaseLabel, GameVersionOrBuild, CollectionRange, BareNumber
}

[Flags]
internal enum TemporalUncertainty
{
    None = 0, CompetingInterpretations = 1, RepeatedValue = 2,
    ConflictingEvidence = 4, Uncorroborated = 8
}

internal sealed record TemporalInterpretation(TemporalRole Role, TemporalScope Scope, TemporalOrigin Origin,
    TemporalConfidence Confidence);
internal sealed record TemporalOccurrence(string Value, int Start, int Length,
    IReadOnlyList<TemporalInterpretation> Interpretations, TemporalUncertainty Uncertainty);

public sealed partial class TitleParser
{
    // Match glued language tags already recognized by the normalizer without
    // changing offsets in the original title. Calendar-season digits are read separately.
    private static readonly Regex TemporalYear = new(
        @"(?i)\b(?:19|20)\d{2}(?:\b|(?=(?:MULTI\d*|TRUEFRENCH|FRENCH|VFF|VFQ|VFI|VOSTFR|VOF|VO)\b))",
        RegexOptions.Compiled);
    private static readonly Regex CalendarSeasonYear = new(
        @"(?i)\bS(?<year>(?:19|20)\d{2})(?=$|[\s._-]|E\d)", RegexOptions.Compiled);
    private static readonly Regex NumericTitle = new(@"^\d+(?:[.,:/ ]\d+)*$", RegexOptions.Compiled);
    private static readonly Regex ExplicitTemporalLabel = new(
        @"(?i)\b(?<role>sortie[ ._-]+(?:locale|fran[çc]aise)|ressortie|r[ée][ée]dition|premi[èe]re[ ._-]+originale)[ ._:(\[-]+$",
        RegexOptions.Compiled);

    internal (ParsedTitle Parsed, IReadOnlyList<TemporalOccurrence> Temporal) ParseWithTemporalEvidence(
        string raw, UnifiedCategory category)
    {
        var parsed = ParseCore(raw, category, captureTemporal: true, out var temporal);
        return (parsed, temporal!());
    }

    // Allocate the deferred reader only for callers requesting temporal evidence.
    private static Func<IReadOnlyList<TemporalOccurrence>> CreateTemporalReader(string raw, ParseInput input,
        ParsedTitle parsed, Match? releaseYear, bool commercialEdition, bool sports)
        => () => QualifyTemporal(raw, input, parsed, releaseYear, commercialEdition, sports);

    private static IReadOnlyList<TemporalOccurrence> QualifyTemporal(string raw, ParseInput input,
        ParsedTitle parsed, Match? releaseYear, bool commercialEdition, bool sports)
    {
        var occurrences = new List<TemporalOccurrence>();
        var isTv = input.Category is UnifiedCategory.Serie or UnifiedCategory.Emission or UnifiedCategory.Anime;
        var isGame = input.Category == UnifiedCategory.JeuWindows;
        var episode = isTv ? EpisodeRecognition.FindOriginalMarker(raw, input.EpisodeMarker) : Match.Empty;
        var dates = isGame ? [] : EpisodeRecognition.FindAirDates(raw).OrderBy(d => d.Marker.Index).ToArray();
        if (!isGame && input.BroadcastDate is { Marker.Length: 8 } compact &&
            compact.Marker.Value.All(char.IsDigit))
            dates = dates.Concat(EpisodeRecognition.FindAirDates(raw, compact: true)
                .Where(d => d.Date == compact.Date)).OrderBy(d => d.Marker.Index).ToArray();
        var numericTitle = FindNumericTitle(raw, parsed.TitleClean);
        var broadcastDateConflict = parsed.AirDate is not null && dates
            .Where(d => sports || !episode.Success || d.Marker.Index >= episode.Index + episode.Length)
            .Select(d => d.Date).Distinct().Skip(1).Any();
        // DMY and YMD can overlap in a chain of date-like numbers. Keep the
        // readings and mark the overlap, rather than selecting one for identity.
        foreach (var date in dates)
        {
            var value = date.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var overlapsTitle = numericTitle.Success && Overlaps(numericTitle, date.Marker);
            var inBroadcastScope = !overlapsTitle && parsed.AirDate is not null &&
                (sports || !episode.Success || date.Marker.Index >= episode.Index + episode.Length);
            var conflict = inBroadcastScope && (broadcastDateConflict ||
                dates.Any(other => other.Date != date.Date && Overlaps(other.Marker, date.Marker)));
            Add(date.Marker, value, inBroadcastScope
                    ? new(TemporalRole.EpisodeDate, sports || !episode.Success ? TemporalScope.Programme : TemporalScope.Episode,
                        TemporalOrigin.CalendarDate, value == parsed.AirDate ? TemporalConfidence.Contextual : TemporalConfidence.Hypothetical)
                    : new(TemporalRole.UnqualifiedDate, TemporalScope.Unknown, TemporalOrigin.CalendarDate, TemporalConfidence.Observed),
                overlapsTitle ? TemporalUncertainty.CompetingInterpretations | TemporalUncertainty.Uncorroborated :
                    conflict ? TemporalUncertainty.ConflictingEvidence : TemporalUncertainty.None);
        }

        var seasons = isTv ? CalendarSeasonYear.Matches(raw).Select(m => m.Groups["year"]).ToArray() : [];
        foreach (var season in seasons)
            Add(season, season.Value, new(TemporalRole.CalendarSeason, TemporalScope.Programme,
                    TemporalOrigin.CalendarMarker, TemporalConfidence.Observed),
                parsed.AirDate is not null && !parsed.AirDate.StartsWith(season.Value, StringComparison.Ordinal)
                    ? TemporalUncertainty.ConflictingEvidence : TemporalUncertainty.None);

        var years = TemporalYear.Matches(raw).ToArray();
        if (input.GluedYear is { } gluedYear && !years.Any(y => y.Index == gluedYear.Index))
            years = years.Append(gluedYear).OrderBy(y => y.Index).ToArray();
        var selected = FindOriginalYearSpan(years, input.Tokens, releaseYear, parsed.Year);
        var retained = TemporalYear.Matches(parsed.TitleClean).GroupBy(m => m.Value)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var builds = isGame ? RxGameVersion.Matches(raw).Concat(RxGameBuild.Matches(raw)).ToArray() : [];
        var collection = RxSeriesPackWords.IsMatch(raw) ? RxYearRange.Matches(raw).ToArray() : [];
        foreach (var year in years)
        {
            if (dates.Any(d => Overlaps(d.Marker, year)) &&
                !(year == selected && beforeNumberedTitleSeason(year))) continue;
            var delimited = IsDelimited(raw, year);
            var beforeSeason = episode.Success && year.Index < episode.Index;
            var label = ExplicitTemporalLabel.Match(raw[..year.Index]);
            var inTitle = retained.TryGetValue(year.Value, out var remaining) && remaining > 0;
            if (inTitle) retained[year.Value]--;
            var fromBroadcast = (sports || isTv && episode.Success && year.Index >= episode.Index + episode.Length) &&
                (parsed.AirDate?.StartsWith(year.Value, StringComparison.Ordinal) == true ||
                parsed.AirDate is null && !delimited && parsed.BroadcastYear == TryInt(year.Value));
            var primary = InterpretYear(year);
            var explicitlyCompeting = inTitle && !numericTitle.Success && delimited && selected is not null && year.Index < selected.Index &&
                IsDelimited(raw, selected) && IsMetadataWords(raw[(year.Index + year.Length)..selected.Index].Trim(' ', ')', ']', '(', '['));
            var preserveHypothesis = primary.Role == TemporalRole.EditionYear || explicitlyCompeting ||
                primary is { Role: TemporalRole.BroadcastYear, Confidence: TemporalConfidence.Hypothetical } ||
                !numericTitle.Success && inTitle && primary.Role == TemporalRole.TitleNumber && beforeSeason &&
                (parsed.Year is null || parsed.AirDate is not null) && !delimited;
            var uncertainty = primary.Confidence == TemporalConfidence.Hypothetical
                ? TemporalUncertainty.Uncorroborated : TemporalUncertainty.None;
            var retainTitleReading = primary.Role == TemporalRole.WorkYearHypothesis && beforeSeason &&
                episode.Groups["e"].Success && !delimited;
            if (preserveHypothesis || retainTitleReading)
                uncertainty |= TemporalUncertainty.CompetingInterpretations | TemporalUncertainty.Uncorroborated;
            Add(year, year.Value, primary, uncertainty, retainTitleReading
                ? new(TemporalRole.TitleNumber, TemporalScope.Title, TemporalOrigin.RetainedTitle, TemporalConfidence.Hypothetical)
                : preserveHypothesis ? Hypothesis(beforeSeason) : null);

            TemporalInterpretation InterpretYear(Match occurrence)
            {
                if (label.Success) return LabeledYear(label.Groups["role"].Value);
                if (builds.Any(build => Overlaps(build, occurrence)))
                    return new(TemporalRole.DistributionNumber, TemporalScope.Distribution,
                        TemporalOrigin.GameVersionOrBuild, TemporalConfidence.Observed);
                if (collection.Any(range => Overlaps(range, occurrence) && !dates.Any(date => Overlaps(date.Marker, range))))
                    return new(TemporalRole.CollectionYearBoundary, TemporalScope.Release,
                        TemporalOrigin.CollectionRange, TemporalConfidence.Observed);
                if (fromBroadcast)
                    return parsed.AirDate is null
                        ? new(TemporalRole.BroadcastYear, TemporalScope.Episode,
                            TemporalOrigin.BroadcastProjection, TemporalConfidence.Hypothetical)
                        : new(TemporalRole.BroadcastYear, TemporalScope.Programme,
                            TemporalOrigin.BroadcastProjection, TemporalConfidence.Contextual);
                if (occurrence == selected && commercialEdition && !delimited)
                    return new(TemporalRole.EditionYear, TemporalScope.Edition,
                        TemporalOrigin.EditionMarker, TemporalConfidence.Hypothetical);
                if (occurrence == selected && (!isTv || delimited && parsed.Source is not ("HDTV" or "TVRip")))
                    return new(TemporalRole.WorkYear, TemporalScope.Work,
                        delimited ? TemporalOrigin.DelimitedYear : TemporalOrigin.ProjectedReleaseYear, TemporalConfidence.Contextual);
                if (inTitle)
                    return new(TemporalRole.TitleNumber, TemporalScope.Title,
                        TemporalOrigin.RetainedTitle, TemporalConfidence.Observed);
                if (occurrence == selected || beforeSeason || isTv && !episode.Success && delimited)
                    return Hypothesis(beforeSeason);
                return new(TemporalRole.UnqualifiedYear, TemporalScope.Unknown, TemporalOrigin.BareNumber, TemporalConfidence.Observed);
            }
        }

        // A numeric title below the year vocabulary (e.g. 23), or one with
        // punctuation (e.g. 9.1.1), still carries its original span.
        if (numericTitle.Success && !occurrences.Any(o => o.Start == numericTitle.Index && o.Length == numericTitle.Length))
            Add(numericTitle, numericTitle.Value, new(TemporalRole.TitleNumber, TemporalScope.Title,
                TemporalOrigin.RetainedTitle, TemporalConfidence.Observed),
                dates.Any(d => Overlaps(d.Marker, numericTitle)) ? TemporalUncertainty.CompetingInterpretations : TemporalUncertainty.None);

        var repeated = occurrences.GroupBy(o => o.Value)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        bool ExplicitWorkClaim(TemporalOccurrence occurrence) =>
            occurrence.Interpretations[0].Role == TemporalRole.WorkYear ||
            IsDelimited(raw, occurrence.Start, occurrence.Length) && (occurrence.Interpretations[0].Role == TemporalRole.UnqualifiedYear ||
                occurrence.Interpretations.Any(i => i.Role == TemporalRole.WorkYearHypothesis));
        var competingWorkYears = occurrences.Where(ExplicitWorkClaim).Select(o => o.Value).Distinct().Skip(1).Any();
        return Array.AsReadOnly(occurrences.OrderBy(o => o.Start).ThenBy(o => o.Length).Select(o => o with
        {
            Uncertainty = o.Uncertainty |
                (repeated.Contains(o.Value) ? TemporalUncertainty.RepeatedValue : TemporalUncertainty.None) |
                (competingWorkYears && ExplicitWorkClaim(o)
                    ? TemporalUncertainty.CompetingInterpretations | TemporalUncertainty.ConflictingEvidence : TemporalUncertainty.None)
        }).ToArray());

        // A date-like reading must not hide a separately qualified work year.
        bool beforeNumberedTitleSeason(Match year) => numericTitle.Success && episode.Success &&
            !episode.Groups["e"].Success && year.Index < episode.Index &&
            RxNumberedSeriesTitle.IsMatch(parsed.TitleClean);

        void Add(Capture span, string value, TemporalInterpretation first, TemporalUncertainty uncertainty,
            TemporalInterpretation? alternative = null) =>
            occurrences.Add(new(value, span.Index, span.Length,
                Array.AsReadOnly(alternative is null ? [first] : new[] { first, alternative }), uncertainty));
    }

    private static TemporalInterpretation Hypothesis(bool beforeSeason) =>
        new(TemporalRole.WorkYearHypothesis, TemporalScope.Work,
            beforeSeason ? TemporalOrigin.BeforeSeason : TemporalOrigin.ProjectedReleaseYear, TemporalConfidence.Hypothetical);

    private static TemporalInterpretation LabeledYear(string label)
    {
        var role = label.StartsWith("sortie", StringComparison.OrdinalIgnoreCase) ? TemporalRole.LocalReleaseYear :
            label.StartsWith("premi", StringComparison.OrdinalIgnoreCase) ? TemporalRole.WorkYear : TemporalRole.ReissueYear;
        return new(role, role == TemporalRole.WorkYear ? TemporalScope.Work : TemporalScope.Release,
            TemporalOrigin.ExplicitReleaseLabel, TemporalConfidence.Contextual);
    }

    private static Group FindNumericTitle(string raw, string title)
    {
        if (!NumericTitle.IsMatch(title) && !RxNumberedSeriesTitle.IsMatch(title)) return Match.Empty;
        var components = Regex.Split(title, @"[^0-9]+");
        var pattern = @"^\s*(?<number>" + string.Join(@"[ ._,:/-]+", components) + @")(?!\d)";
        return Regex.Match(raw, pattern).Groups["number"];
    }

    private static Match? FindOriginalYearSpan(Match[] rawYears, string tokens, Match? selected, int? projected)
    {
        if (selected is null || TryInt(selected.Value) != projected) return null;
        var normalized = TemporalYear.Matches(tokens).ToArray();
        var raw = rawYears.Where(y => y.Value == selected.Value).ToArray();
        var matching = normalized.Where(y => y.Value == selected.Value).ToArray();
        if (matching.Length != raw.Length) return null;
        var ordinal = Array.FindIndex(matching, y => y.Index == selected.Index);
        return ordinal >= 0 ? raw[ordinal] : null;
    }

    private static bool IsDelimited(string raw, Capture span) => IsDelimited(raw, span.Index, span.Length);

    private static bool IsDelimited(string raw, int start, int length) =>
        (raw[..start].TrimEnd().EndsWith('(') && raw[(start + length)..].TrimStart().StartsWith(')')) ||
        (raw[..start].TrimEnd().EndsWith('[') && raw[(start + length)..].TrimStart().StartsWith(']'));

    private static bool Overlaps(Capture left, Capture right) =>
        left.Index < right.Index + right.Length && right.Index < left.Index + left.Length;
}
