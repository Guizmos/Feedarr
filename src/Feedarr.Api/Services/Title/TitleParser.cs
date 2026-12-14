using System.Text.RegularExpressions;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Categories;

namespace Feedarr.Api.Services.Titles;

public sealed partial class TitleParser
{
    public ParsedTitle Parse(string raw, UnifiedCategory category)
        => ParseCore(raw, category, captureTemporal: false, out _);

    internal TitleReading ReadTitle(string raw, UnifiedCategory category)
    {
        var parsed = ParseCore(raw, category, captureTemporal: true, out var temporal);
        return new(raw, parsed, temporal!);
    }

    private static ParsedTitle ParseCore(string raw, UnifiedCategory category, bool captureTemporal,
        out Func<IReadOnlyList<TemporalOccurrence>>? temporal)
    {
        temporal = captureTemporal ? static () => [] : null;
        var original = raw ?? "";
        raw = original.Trim();
        if (raw.Length == 0) return new ParsedTitle { TitleClean = "" };

        var policy = CategoryParser.For(category);
        Match? gluedYear = null;
        var technicalRaw = TechnicalRecognition.SupportsGluedVideoTokens(category)
            ? TechnicalRecognition.NormalizeGluedVideoTokens(original, out gluedYear).Trim()
            : raw;
        var input = new ParseInput(raw, policy.Normalize(technicalRaw, category), category, GluedYear: gluedYear);
        var suffix = TechnicalRecognition.Analyze(input.Tokens, technicalRaw, input.Category);
        var p = new ParsedTitle { ReleaseGroup = suffix.Group, AlternateTitle = suffix.AlternateTitle };
        input = policy.ReadStructure(input, p, suffix);

        var commercialEdition = FindCommercialVideoEdition(input, suffix);
        var releaseYear = policy.FindYear(input, suffix);
        if (!p.Year.HasValue)
            p.Year = releaseYear is { } year ? TryInt(year.Value) : null;

        var sportsDate = category == UnifiedCategory.Film ? FindSportsBroadcastDate(input.Tokens, suffix) : null;
        if (sportsDate is not null && EpisodeRecognition.TryExtractAirDate(sportsDate.Value, out var airDate, out _))
            p.AirDate = airDate;

        p.Resolution = suffix.Resolution;
        p.Source = suffix.Source;
        p.Codec = suffix.Codec;
        p.MediaType = UnifiedCategoryMappings.ToMediaType(category);

        p.TitleClean = policy.CleanTitle(input, p, suffix, releaseYear);
        if (string.IsNullOrWhiteSpace(p.TitleClean))
            p.TitleClean = FallbackTitle(raw);

        SeparateSearchMetadata(input, p, suffix, releaseYear);
        if (commercialEdition is not null)
        {
            p.Edition ??= commercialEdition.Name;
            p.Year = TryInt(commercialEdition.Year?.Value ?? "");
            p.TitleClean = FinishTitle(PrepareTitle(input.Tokens, commercialEdition.TitleEnd));
        }
        if (p.EpisodeSubject is null)
            p.EpisodeSubject = EpisodeRecognition.ReadDelimitedSubject(input, suffix);
        if (category == UnifiedCategory.Emission && input.BroadcastDate is { } date && releaseYear is not null &&
            input.EpisodeMarker is { } season &&
            IsExplicitYearBeforeSeason(input.Tokens, releaseYear, season) &&
            date.Marker.Index >= season.Index + season.Length)
        {
            // The delimited work year and the episode date have independent scopes.
            p.Year = TryInt(releaseYear.Value);
        }
        if (captureTemporal)
            temporal = CreateTemporalReader(original, input, p, commercialEdition?.Year ?? releaseYear,
                commercialEdition?.YearFollowsEdition == true, sportsDate is not null);
        return p;
    }
}
