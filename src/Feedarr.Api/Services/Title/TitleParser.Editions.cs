using Feedarr.Api.Models;
using System.Text.RegularExpressions;

namespace Feedarr.Api.Services.Titles;

public sealed partial class TitleParser
{
    private sealed record FilmEditionEvidence(Match? Year, int TitleEnd);

    private static readonly Regex CommercialVideoEdition = new(
        @"(?i)\s+(?<edition>extended\s+collector(?:['’]s|\s+s|s)?\s+edition|international\s+cut|final\s+cut|unrated|extended)(?=\s|$)",
        RegexOptions.Compiled);
    private static readonly Regex CommercialGameEdition = new(
        @"(?i)[.](?<edition>(?:digital[.])?deluxe|ultimate|collector(?:s)?|complete|definitive|gold|anniversary)[.]edition$",
        RegexOptions.Compiled);

    private sealed record CommercialEditionEvidence(string Name, Match Year, int TitleEnd, bool YearFollowsEdition);

    private static CommercialEditionEvidence? FindCommercialVideoEdition(ParseInput input, TechnicalSuffix suffix)
    {
        if (input.Category is not (UnifiedCategory.Film or UnifiedCategory.Animation) ||
            suffix.Resolution is null || suffix.Codec is null) return null;

        var prefix = input.Tokens[..suffix.Start];
        foreach (Match marker in CommercialVideoEdition.Matches(prefix))
        {
            var title = prefix[..marker.Index];
            if (!title.Any(char.IsLetter) || Regex.IsMatch(title.Trim(), @"(?i)(?:^|\s)(?:the|a|an|le|la|les|un|une)$") ||
                RxSeriesPackWords.IsMatch(title)) continue;
            var before = FindYearCandidates(title).LastOrDefault();
            var tail = prefix[(marker.Index + marker.Length)..];
            var after = RxYear.Match(tail);
            if (before is not null && after.Success) continue;
            if (before is not null)
            {
                if (!IsMetadataWords(title[(before.Index + before.Length)..])) continue;
            }
            else
            {
                if (!after.Success || !IsMetadataWords(tail[..after.Index])) continue;
                tail = tail[(after.Index + after.Length)..];
            }
            // Short edition terms require a language declaration as another
            // boundary cue. BR is meaningful here only in that technical tail.
            var discLabel = before is not null && tail.Trim().Equals("BR", StringComparison.OrdinalIgnoreCase);
            if (!discLabel && (!Regex.IsMatch(tail, @"(?i)\b(?:MULTI\d*|VFF|VFI|VFQ|VF\d+|VO|VOSTFR|FRENCH)\b") ||
                !IsMetadataWords(tail))) continue;

            var edition = marker.Groups["edition"].Value;
            var name = Regex.Replace(edition, @"(?i)collector(?:['’]s|\s+s|s)?", "Collector's");
            name = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(word => char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant()));
            var year = before ?? RxYear.Match(prefix, marker.Index + marker.Length + after.Index);
            return new(name, year, before?.Index ?? marker.Index, before is null);
        }
        return null;
    }

    private static readonly Regex RxFilmEdition = new(
        @"(?i)\b(?:doc|internal|dc|limited|imax|ai\s+sub|remastered|resmastered|unrated|exten(?:ded|ted)\s+cut|(?-i:RM)|theatrical(?:\s+cut)?|encore\s+edition|\d+(?:st|nd|rd|th)\s+anniversary(?:\s+edition)?)\b",
        RegexOptions.Compiled);

    private static readonly Regex RxDatedFilmReleaseLanguage = new(
        @"\b(?:MULTI\d*|TRUEFRENCH|SUBFRENCH|FRENCH|VOF|VFF|VFQ|VFI|VF\d*|VOSTFR|VOST|ENGLISH|ENG)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static FilmEditionEvidence? FindFilmEditionEvidence(string raw, TechnicalSuffix suffix)
    {
        // Resolution alone, or an edition-like word in free text, is not evidence.
        if (!suffix.Rich || suffix.Start >= raw.Length) return null;
        foreach (Match marker in RxFilmEdition.Matches(raw[..suffix.Start]))
        {
            var prefix = raw[..marker.Index].TrimEnd(' ', '-', '(', '[');
            if (!prefix.Any(char.IsLetter)) continue; // Do not erase a title consisting of the marker.
            var tailStart = marker.Index + marker.Length;
            var tail = raw[tailStart..suffix.Start];
            var datedEdition = Regex.Match(tail, @"^\s*[([]?(?<year>(?:19|20)\d{2})[)\]]?(?=\s|$)");
            var remaining = datedEdition.Success ? tail[datedEdition.Length..] : tail;
            remaining = Regex.Replace(remaining, @"\b(?:AD|MUET)\b", " ");
            if (!IsMetadataWords(remaining)) continue;

            var previous = FindYearCandidates(raw[..marker.Index]).LastOrDefault();
            var beforeMarker = previous is null ? "" : raw[(previous.Index + previous.Length)..marker.Index];
            // Short distribution/format labels need a dated, single-work suffix.
            // Unknown title words, conflicting dates and composite packs remain intact.
            if (Regex.IsMatch(marker.Value, @"(?i)^(?:DOC|INTERNAL|DC|LIMITED|IMAX|AI\s+SUB)$"))
            {
                if (previous is null || !IsMetadataWords(beforeMarker) ||
                    FindYearCandidates(raw[..marker.Index]).Select(m => m.Value).Distinct().Count() != 1 ||
                    RxSeriesPackWords.IsMatch(raw[marker.Index..]) ||
                    datedEdition.Success && datedEdition.Groups["year"].Value != previous.Value ||
                    (!RxDatedFilmReleaseLanguage.IsMatch(beforeMarker) && !RxDatedFilmReleaseLanguage.IsMatch(remaining)) ||
                    Regex.IsMatch(marker.Value, @"(?i)^AI\s+SUB$") && !Regex.IsMatch(remaining.Trim(), @"(?i)^(?:VOSTFR|VOST|SUBFRENCH)$"))
                    continue;
            }
            // These release labels are removed only after a dated work and a
            // language declaration. Preserve the same words inside official titles.
            if (Regex.IsMatch(marker.Value, @"(?i)^(?:RESMASTERED|UNRATED)$") &&
                (previous is null || !Regex.IsMatch(remaining,
                    @"(?i)\b(?:MULTI\d*|VFF|VFQ|VFI|VOSTFR|FRENCH)\b"))) continue;
            // The abbreviation alone is not proof: require a preceding year, a
            // language declaration and an established technical block after it.
            if (marker.Value == "RM" && !RxContextHardLanguage.IsMatch(remaining.Trim()) &&
                !Regex.IsMatch(remaining, @"(?i)\b(?:MULTI\d*|VFF|VFQ|VFI|VOSTFR)\b")) continue;
            if (previous is not null && IsMetadataWords(beforeMarker))
            {
                // An earlier year followed by a named edition and a later year is
                // lexical evidence for the original date, not provider confirmation.
                if (!datedEdition.Success || TryInt(previous.Value) <= TryInt(datedEdition.Groups["year"].Value))
                    return new(previous, previous.Index);
                // A larger title number cannot be promoted to an original date.
                return new(null, prefix.Length);
            }

            // A marker before the sole year may belong to the work name,
            // even in uppercase. Only a dated named edition is handled here.
            if (datedEdition.Success &&
                Regex.IsMatch(marker.Value, @"(?i)^(?:encore\s+edition|\d+(?:st|nd|rd|th)\s+anniversary)"))
            {
                // Only the edition is dated: do not invent an original release year.
                return new(null, prefix.Length);
            }
        }
        return null;
    }
}
