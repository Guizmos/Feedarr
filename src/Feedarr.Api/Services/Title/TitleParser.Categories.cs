using System.Text.RegularExpressions;
using Feedarr.Api.Models;

namespace Feedarr.Api.Services.Titles;

public sealed partial class TitleParser
{
    // Per-call immutable input; policies are shared and contain no per-release state.
    private readonly record struct ParseInput(string Original, string Tokens, UnifiedCategory Category,
        Match? EpisodeMarker = null, AirDateEvidence? BroadcastDate = null, Match? GluedYear = null, int? EpisodeBroadcastYear = null);

    private abstract class CategoryParser
    {
        private static readonly CategoryParser Video = new VideoCategoryParser();
        private static readonly CategoryParser Episodic = new EpisodicCategoryParser();
        private static readonly CategoryParser Broadcast = new BroadcastCategoryParser();
        private static readonly CategoryParser Game = new GameCategoryParser();

        public static CategoryParser For(UnifiedCategory category) => category switch
        {
            UnifiedCategory.JeuWindows => Game,
            UnifiedCategory.Serie or UnifiedCategory.Anime => Episodic,
            UnifiedCategory.Emission => Broadcast,
            // Film, Animation and Spectacle intentionally share video rules. Animation
            // does not inherit anime episode semantics solely because of its name.
            _ => Video
        };

        public abstract string Normalize(string raw, UnifiedCategory category);
        public virtual ParseInput ReadStructure(ParseInput input, ParsedTitle parsed, TechnicalSuffix suffix) => input;
        public abstract Match? FindYear(ParseInput input, TechnicalSuffix suffix);
        public abstract string CleanTitle(ParseInput input, ParsedTitle parsed, TechnicalSuffix suffix, Match? year);
    }

    private class VideoCategoryParser : CategoryParser
    {
        public override string Normalize(string raw, UnifiedCategory category)
        {
            var s = raw.Replace('.', ' ').Replace('_', ' ').Replace('+', ' ');
            s = RxYearLangGlue.Replace(s, "${year} ${tag}");
            // FranceTV's theatre exports omit the resolution's p. Require the
            // complete service/date/language/format chain; never strip a title word alone.
            if (category == UnifiedCategory.Spectacle)
                s = Regex.Replace(s,
                    @"(?i)(?<=\S\s)FranceTV\s+(?<year>(?:19|20)\d{2})\s+VFF\s+1080(?=\s+WEB\s+AVC\s+AAC\s+NoTag\s+FRENCH$)",
                    "${year} VFF 1080p");
            // Fansub labels describe the release, unlike arbitrary bracketed title words.
            s = Regex.Replace(s, @"^\[(?=[^\]]*(?i:subs|raws))[^\]]+\]\s*", "");
            if (category == UnifiedCategory.Anime &&
                (RxSeasonEpisode.IsMatch(s) || Regex.IsMatch(s, @"(?i)\b\d{3,4}[pi]\b")))
                s = Regex.Replace(s, @"(?i)^\[fansub\]\s*(?=\S)", "");
            return Regex.Replace(s, @"\s{2,}", " ").Trim();
        }

        public override Match? FindYear(ParseInput input, TechnicalSuffix suffix)
            => FindVideoReleaseYear(input, suffix);

        public override string CleanTitle(ParseInput input, ParsedTitle parsed, TechnicalSuffix suffix, Match? year)
            => CleanContextualTitle(input, parsed, suffix, year);
    }

    private sealed class EpisodicCategoryParser : VideoCategoryParser
    {
        public override ParseInput ReadStructure(ParseInput input, ParsedTitle parsed, TechnicalSuffix suffix)
            => EpisodeRecognition.ReadStructure(input, parsed, suffix);
    }

    private sealed class BroadcastCategoryParser : VideoCategoryParser
    {
        public override ParseInput ReadStructure(ParseInput input, ParsedTitle parsed, TechnicalSuffix suffix)
            => EpisodeRecognition.ReadStructure(input, parsed, suffix);
    }
}
