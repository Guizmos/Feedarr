using System.Globalization;
using System.Text.RegularExpressions;
using Feedarr.Api.Models;

namespace Feedarr.Api.Services.Titles;

public sealed partial class TitleParser
{
    private sealed record AirDateEvidence(Match Marker, DateOnly Date);

    private static class EpisodeRecognition
    {
        private static readonly Regex[] StructurePatterns =
        {
            RxSeasonEpisode, RxAltSeasonEpisode, RxSeasonDisc, RxSeasonOnly, RxSeasonWord, RxEpisodeOnly
        };

        private static readonly Regex CompactDate = new(
            @"(?<![\p{L}\d])(?<y>19\d{2}|20\d{2})(?<m>\d{2})(?<d>\d{2})(?![\p{L}\d])", RegexOptions.Compiled);

        private static readonly Regex RepeatedSeasonLabel = new(
            @"^(?<title>.+?)\s+(?:saison|season)\s*(?<season>\d{1,2})\s*/\s*\k<title>\s*$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string TrimRepeatedSeasonLabel(string title, int? season)
        {
            if (season is null || !title.Contains('/')) return title;
            var repeated = RepeatedSeasonLabel.Match(title);
            return repeated.Success && TryInt(repeated.Groups["season"].Value) == season
                ? repeated.Groups["title"].Value
                : title;
        }

        public static ParseInput ReadStructure(ParseInput input, ParsedTitle parsed, TechnicalSuffix suffix)
        {
            var raw = input.Tokens;
            var marker = FindMarker(raw, suffix);
            if (marker is not null)
            {
                parsed.Season = TryInt(marker.Groups["s"].Value);
                parsed.Episode = TryInt(marker.Groups["e"].Value);
            }

            var date = input.Category switch
            {
                UnifiedCategory.Emission => FindAirDates(raw).FirstOrDefault(),
                UnifiedCategory.Serie when marker is not null && parsed.Episode.HasValue && suffix.Rich =>
                    FindSeriesAirDate(raw, marker, suffix),
                UnifiedCategory.Serie when marker is null && suffix is { Source: not null, Codec: not null and not "AC3" } =>
                    FindDocumentaryDate(raw, suffix),
                _ => null
            };
            if (date is { Marker.Index: 0 } && marker is not null && !parsed.Episode.HasValue &&
                date.Marker.Index + date.Marker.Length <= marker.Index &&
                FindYearCandidates(date.Marker.Value).LastOrDefault() is { } workYear &&
                RxNumberedSeriesTitle.IsMatch(raw[..workYear.Index]) &&
                QualifiesYearBeforeSeason(raw, workYear, marker, suffix))
                date = null;

            if (date is null && input.Category == UnifiedCategory.Emission &&
                suffix is { Resolution: not null, Codec: not null and not "AC3" })
            {
                var compact = FindAirDates(raw, compact: true)
                    .Where(d => d.Marker.Index + d.Marker.Length <= suffix.Start &&
                        CompactBroadcastYear(raw, d) is { Index: > 0 } &&
                        IsMetadataWords(raw[(d.Marker.Index + d.Marker.Length)..suffix.Start]))
                    .Take(2).ToArray();
                if (compact.Length == 1) date = compact[0];
            }
            if (date is not null)
            {
                parsed.AirDate = date.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                parsed.BroadcastYear = date.Date.Year;
            }
            else if (input.Category is UnifiedCategory.Serie or UnifiedCategory.Emission &&
                marker is not null && parsed.Episode.HasValue)
            {
                parsed.BroadcastYear = ReadEpisodeBroadcastYear(raw, marker, suffix);
            }

            return input with { EpisodeMarker = marker, BroadcastDate = date, EpisodeBroadcastYear = date is null ? parsed.BroadcastYear : null };
        }

        public static string? ReadDelimitedSubject(ParseInput input, TechnicalSuffix suffix)
        {
            if (input.Category is not (UnifiedCategory.Serie or UnifiedCategory.Emission) ||
                input.EpisodeMarker is not { Index: > 0 } marker || !marker.Groups["s"].Success ||
                !marker.Groups["e"].Success || marker.Groups["e2"].Success ||
                suffix.Source is null || suffix.Codec is null || suffix.Resolution is null) return null;

            var raw = input.Tokens;
            var language = Regex.Match(raw[..suffix.Start],
                @"(?i)\b(?:MULTI\d*|VFF|VFQ|VFI|VOF|VOSTFR|FRENCH)\s*$");
            var start = marker.Index + marker.Length;
            if (!language.Success || language.Index <= start) return null;

            var subject = raw[start..language.Index].Trim(' ', '-');
            if (subject.EndsWith(" DOC", StringComparison.Ordinal)) return null;
            var dates = FindAirDates(subject).ToArray();
            if (dates.Length == 1)
            {
                var date = dates[0].Marker;
                if (date.Index == 0) subject = subject[date.Length..].Trim(' ', '-');
                else if (date.Index + date.Length == subject.Length) subject = subject[..date.Index].Trim(' ', '-');
                else return null;
            }
            else if (dates.Length > 1) return null;

            // Require a recognizable subject phrase and an independent video
            // boundary. Short suffixes, packs and names without that context
            // remain outside this projection.
            var hasSubjectCue = dates.Length == 1 ||
                Regex.IsMatch(subject, @"(?i)^(?:affaire|reportage|sujet|le|la|les|un|une|l|en)\s");
            return hasSubjectCue && Regex.IsMatch(subject, @"^\p{L}+(?:[ '’-]+[\p{L}0-9]+){2,}$") &&
                !RxSeriesPackWords.IsMatch(subject) && !IsMetadataWords(subject) ? FinishTitle(subject) : null;
        }

        public static Match FindOriginalMarker(string raw, Match? marker)
        {
            if (marker is null) return Match.Empty;
            // Keep offsets while applying the lexical separators relevant to S/E.
            var tokens = raw.Replace('.', ' ').Replace('_', ' ').Replace('+', ' ');
            foreach (var pattern in StructurePatterns)
                foreach (Match candidate in pattern.Matches(tokens))
                    if (candidate.Groups["s"].Value == marker.Groups["s"].Value &&
                        candidate.Groups["e"].Value == marker.Groups["e"].Value)
                        return candidate;
            return Match.Empty;
        }

        private static Match? FindMarker(string raw, TechnicalSuffix suffix)
        {
            foreach (var pattern in StructurePatterns)
                foreach (Match marker in pattern.Matches(raw))
                {
                    if (marker.Index + marker.Length > suffix.Start) break;
                    if (marker.Groups["revision"].Success &&
                        (marker.Index == 0 || !suffix.Rich ||
                            !IsMetadataWords(raw[(marker.Index + marker.Length)..suffix.Start]))) continue;
                    return marker;
                }
            return null;
        }

        public static int TitleBoundary(string raw, Match marker)
        {
            var prefix = raw[..marker.Index];
            if (!RxSeriesPackWords.IsMatch(prefix)) return marker.Index;

            // Preserve the existing title boundary for packs that report an
            // episode after earlier season markers. Pack semantics are separate.
            return StructurePatterns.Select(pattern => pattern.Match(raw))
                .Where(m => m.Success && m.Index > 0 && m.Index + m.Length <= marker.Index && !m.Groups["revision"].Success)
                .Select(m => m.Index).DefaultIfEmpty(marker.Index).Min();
        }

        private static int? ReadEpisodeBroadcastYear(string raw, Match episode, TechnicalSuffix suffix)
        {
            if (suffix.Source is null || suffix.Codec is null or "AC3" ||
                episode.Index + episode.Length >= suffix.Start) return null;
            var tail = raw[(episode.Index + episode.Length)..suffix.Start];
            var year = RxYear.Match(tail);
            if (!year.Success || !IsMetadataWords(tail[..year.Index]) ||
                !IsMetadataWords(tail[(year.Index + year.Length)..]) || IsExplicitYear(tail, year))
                return null;
            return TryInt(year.Value);
        }

        private static AirDateEvidence? FindDocumentaryDate(string raw, TechnicalSuffix suffix)
        {
            // Without an episode marker, an explicitly labelled broadcast
            // suffix is needed to separate a calendar date from a work title.
            var dates = FindAirDates(raw).Where(date => date.Marker.Index > 0 &&
                date.Marker.Index + date.Marker.Length <= suffix.Start &&
                raw[..date.Marker.Index].Any(char.IsLetter) &&
                Regex.IsMatch(raw[(date.Marker.Index + date.Marker.Length)..suffix.Start],
                    @"(?i)^\s+DOC\s+(?:FRENCH|VFF|VFQ|VOF|VOSTFR)\s*$"))
                .Take(2).ToArray();
            return dates.Length == 1 ? dates[0] : null;
        }

        private static AirDateEvidence? FindSeriesAirDate(string raw, Match episode, TechnicalSuffix suffix)
        {
            var episodeEnd = episode.Index + episode.Length;
            var candidates = FindAirDates(raw);
            if (suffix is { Source: not null, Codec: not null and not "AC3" })
                candidates = candidates.Concat(FindAirDates(raw, compact: true));
            var dates = candidates.Where(date => date.Marker.Index >= episodeEnd &&
                date.Marker.Index + date.Marker.Length <= suffix.Start).ToList();
            if (dates.Count == 0 || dates.Any(date => date.Date != dates[0].Date)) return null;

            // The episode marker establishes scope. A date near the technical tail can
            // follow an episode subtitle, but it cannot be followed by unknown prose.
            var last = dates.MaxBy(date => date.Marker.Index)!;
            var tail = raw[(last.Marker.Index + last.Marker.Length)..suffix.Start].TrimStart();
            if (tail.StartsWith("DOC ", StringComparison.Ordinal)) tail = tail[4..];
            return IsMetadataWords(tail) ? last : null;
        }

        public static Match? CompactBroadcastYear(string raw, AirDateEvidence date)
        {
            if (date.Marker.Length != 8 || !date.Marker.Value.All(char.IsDigit)) return null;
            var year = Regex.Match(raw[..date.Marker.Index], @"\b(?:19|20)\d{2}(?=[ ._-]+$)");
            return year.Success && year.Value == date.Marker.Groups["y"].Value ? year : null;
        }

        public static IEnumerable<AirDateEvidence> FindAirDates(string raw, bool compact = false)
        {
            // Keep the existing DMY preference for broadcast releases. Invalid
            // calendar values do not hide a later match in either notation.
            foreach (var pattern in compact ? new[] { CompactDate } : new[] { RxAirDateDmy, RxAirDateYmd })
                foreach (Match match in pattern.Matches(raw))
                {
                    var value = $"{match.Groups["y"].Value}-{match.Groups["m"].Value.PadLeft(2, '0')}-{match.Groups["d"].Value.PadLeft(2, '0')}";
                    if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var date))
                        yield return new(match, date);
                }
        }

        public static bool TryExtractAirDate(string raw, out string? iso, out int? year)
        {
            var evidence = FindAirDates(raw).FirstOrDefault();
            iso = evidence?.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            year = evidence?.Date.Year;
            return evidence is not null;
        }
    }
}
