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
                _ => null
            };
            if (date is not null)
            {
                parsed.AirDate = date.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                parsed.BroadcastYear = date.Date.Year;
                // Broadcast policy keeps its legacy fallback when no work year is known.
                if (input.Category == UnifiedCategory.Emission) parsed.Year = date.Date.Year;
            }

            return input with { EpisodeMarker = marker, BroadcastDate = date };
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

        private static AirDateEvidence? FindSeriesAirDate(string raw, Match episode, TechnicalSuffix suffix)
        {
            var episodeEnd = episode.Index + episode.Length;
            var dates = FindAirDates(raw).Where(date => date.Marker.Index >= episodeEnd &&
                date.Marker.Index + date.Marker.Length <= suffix.Start).ToList();
            if (dates.Count == 0 || dates.Any(date => date.Date != dates[0].Date)) return null;

            // The episode marker establishes scope. A date near the technical tail can
            // follow an episode subtitle, but it cannot be followed by unknown prose.
            var last = dates.MaxBy(date => date.Marker.Index)!;
            var tail = raw[(last.Marker.Index + last.Marker.Length)..suffix.Start].TrimStart();
            if (tail.StartsWith("DOC ", StringComparison.Ordinal)) tail = tail[4..];
            return IsMetadataWords(tail) ? last : null;
        }

        public static IEnumerable<AirDateEvidence> FindAirDates(string raw)
        {
            // Keep the existing DMY preference for broadcast releases. Invalid
            // calendar values do not hide a later match in either notation.
            foreach (var pattern in new[] { RxAirDateDmy, RxAirDateYmd })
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
