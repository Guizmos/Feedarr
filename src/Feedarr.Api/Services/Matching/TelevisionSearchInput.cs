using System.Globalization;
using System.Text.RegularExpressions;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Services.Matching;

// Search-time interpretation only: persisted titles/categories remain untouched.
internal static class TelevisionSearchInput
{
    internal static ParsedTitle Parse(string raw) => Parse(new TitleInterpretation(raw));

    internal static ParsedTitle Parse(TitleInterpretation interpretation)
    {
        var broadcast = interpretation.Read(UnifiedCategory.Emission).Parsed;
        var parsed = broadcast;
        // A date-like span can overlap a numeric work title before the episode marker.
        var numericBroadcastTitle = broadcast.AirDate is not null &&
            broadcast.TitleClean.All(c => char.IsDigit(c) || c == ' ');
        if ((broadcast.AirDate is null || numericBroadcastTitle) &&
            interpretation.Read(UnifiedCategory.Serie).Parsed is { Season: not null } series &&
            (broadcast.AirDate is null || Regex.IsMatch(series.TitleClean, @"^\d+(?: \d+){2,} (?:19|20)\d{2}$") &&
                series.TitleClean.StartsWith(broadcast.TitleClean + " ", StringComparison.Ordinal)))
            parsed = series;
        // A calendar-season label is not an ordinal provider season. With a full,
        // concordant air date, verify the episode by date instead of inventing a mapping.
        if (parsed.Season is >= 1900 and <= 2099 && parsed.AirDate is { Length: >= 4 } date)
        {
            if (int.Parse(date[..4], CultureInfo.InvariantCulture) == parsed.Season)
            {
                parsed = parsed.Copy();
                parsed.BroadcastYear = parsed.Season;
                parsed.Season = null;
                parsed.Episode = null;
            }
            // Discordant labels remain numbered constraints; they cannot silently disappear.
        }
        return parsed;
    }

    internal static IReadOnlyList<SearchCandidate> Queries(string raw) => Queries(new TitleInterpretation(raw));

    internal static IReadOnlyList<SearchCandidate> Queries(TitleInterpretation interpretation)
    {
        var raw = interpretation.Raw;
        var parsed = Parse(interpretation);
        if (string.IsNullOrWhiteSpace(parsed.TitleClean)) return Array.Empty<SearchCandidate>();
        var year = parsed.AirDate is null ? parsed.Year : null;
        var explicitOriginalYear = year.HasValue && interpretation.HasLegacyYearDelimiter(year.Value) && parsed.Source is not ("HDTV" or "TVRip");
        var evidence = year.HasValue ? explicitOriginalYear ? CandidateYearEvidence.Parsed : CandidateYearEvidence.Hypothesis : CandidateYearEvidence.None;
        var title = parsed.BroadcastQuerySubject is { } subject ? parsed.TitleClean + " - " + subject : parsed.TitleClean;
        var primary = new SearchCandidate(title, year, evidence, SearchCandidateOrigin.Primary);
        var queries = new List<SearchCandidate> { primary };
        var split = title.IndexOf(" - ", StringComparison.Ordinal);
        if (split > 0 && split + 3 < title.Length && (parsed.Season.HasValue || parsed.AirDate is not null || parsed.Source is "HDTV" or "TVRip"))
            queries.Add(new(title[..split].Trim(), null, CandidateYearEvidence.None, SearchCandidateOrigin.ProgrammeTitleHypothesis));
        else if (year.HasValue && evidence == CandidateYearEvidence.Hypothesis && parsed.Season.HasValue &&
            !Regex.IsMatch(title, @"\b(?:19|20)\d{2}\b") &&
            interpretation.Read(UnifiedCategory.Serie).Temporal.Any(occurrence =>
                occurrence.Value == year.Value.ToString(CultureInfo.InvariantCulture) &&
                occurrence.Interpretations.Any(i => i is { Role: TemporalRole.WorkYearHypothesis, Origin: TemporalOrigin.BeforeSeason })))
            queries.Add(new($"{title} {year.Value}", null, CandidateYearEvidence.None, SearchCandidateOrigin.DatedTitleFallback));
        else if (!year.HasValue && parsed.Season.HasValue && Regex.Match(title, @"^(?<title>.+) (?<year>(?:19|20)\d{2})$") is { Success: true } trailing)
            queries.Add(new(trailing.Groups["title"].Value, int.Parse(trailing.Groups["year"].Value, CultureInfo.InvariantCulture), CandidateYearEvidence.Hypothesis, SearchCandidateOrigin.AmbiguousTrailingNumber));
        else if (Regex.IsMatch(raw, @"(?i)\b(?:integrale|intégrale|complete)\b") && title.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: >= 3 } words)
            // Only a proposal. Acceptance requires this suffix to be an official network
            // of the verified candidate, never a hardcoded list of channel names.
            queries.Add(new(string.Join(' ', words[..^1]), year, evidence, SearchCandidateOrigin.BroadcastSuffixHypothesis, words[^1]));
        return Array.AsReadOnly(queries.ToArray());
    }
}
