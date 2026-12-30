using System.Text.RegularExpressions;
using Feedarr.Api.Models;

namespace Feedarr.Api.Services.Titles;

public sealed partial class TitleParser
{
    private static bool IsKnownGameVersionTail(string tail)
    {
        var distribution = Regex.Match(tail,
            @"(?i)^(?:[._+-]incl[._+-](?:DLCs[._+-]MULTI\d+[._+-]Repack|ALL[._+-]DLCs?|\d+[._+-]?DLCs?)|[._+-]RECOMPILED(?:[._+-](?:WIN|WINDOWS)[._+-](?:FRENCH|ENGLISH))?[._+-]MULTI\d+)(?<signature>-[A-Za-z0-9_]+)$");
        if (distribution.Success)
            return IsKnownGameSceneSignature(distribution.Groups["signature"].Value);

        var letterRevision = Regex.Match(tail, @"(?i)^\.[a-z]\.\[(?<group>[a-z0-9]+)\.REPACK\]$");
        return letterRevision.Success && IsKnownGameSceneSignature("-" + letterRevision.Groups["group"].Value);
    }

    private static bool IsKnownCombinedGameVersion(string suffix)
    {
        // The general version token can consume the first characters of the DLC
        // count. Corroborate the whole version/build/DLC tail from its start.
        var combined = Regex.Match(suffix,
            @"(?i)^\.?v\d+(?:\.\d+){2,5}-\d+\.\d+DLCs?\.(?:WIN|WINDOWS)\.(?:X64|X86)\.MULTI\d*(?<signature>-[a-z0-9_]+)$");
        if (!combined.Success) return false;
        var signature = combined.Groups["signature"].Value;
        return IsKnownGameSceneSignature(signature) || Regex.IsMatch(signature, @"(?i)^-(?:GOG|STEAM|EGS)$");
    }

    private static bool IsKnownGameSceneSignature(string signature)
    {
        var scene = RxGameScene.Match(signature);
        return scene.Success && scene.Index == 0 && scene.Length == signature.Length;
    }

    private static bool IsQualifiedGamePortable(string token, string tail)
        => token.Trim(' ', '.', '_', '-').Equals("PORTABLE", StringComparison.OrdinalIgnoreCase) &&
           Regex.IsMatch(tail, @"(?i)^\.(?:WIN64|WIN32)-[a-z0-9_]+(?:[.-][a-z0-9_]+)*$");

    private static readonly Regex RecompVersionBeforeScene = new(
        @"(?i)(?<version>[._+-]v\d+(?:[._-]\d+){2,5})(?=[._+-]RECOMP(?<scene>-[a-z0-9_]+)(?:[.-][a-z0-9_]+)*$)",
        RegexOptions.Compiled);

    private const string GameTailSeparator = @"[.\s_+\-–—]";
    private const string GameTailNumber = @"\d+(?:[._-]\d+){0,5}[a-z]?";
    // Recover a complete technical tail from the part left by the suffix lexer.
    // Named content is removable only inside an explicit inclusion annotation.
    private static readonly Regex GameDistributionTail = new(
        $@"(?ix){GameTailSeparator}+
        (?:
            [([]?(?:v(?:er(?:sion)?)?|build|rev(?:ision)?){GameTailSeparator}*{GameTailNumber}[)\]]?
          | incl(?:uded?|us)?{GameTailSeparator}+(?:upd(?:ate)?)[.]?{GameTailSeparator}*{GameTailNumber}
        )
        (?:
            {GameTailSeparator}+(?:\d{{2,3}}{GameTailSeparator}*fps|offline)
          | {GameTailSeparator}+(?:all|\d+){GameTailSeparator}*dlcs?(?:{GameTailSeparator}+bonuses)?
          | {GameTailSeparator}*[([](?:dlcs?{GameTailSeparator}+(?:included|inclus)|incl(?:uded?|us)?{GameTailSeparator}+dlcs?)
                (?:{GameTailSeparator}+[^()\[\]]+)?[)\]]
        )*
        {GameTailSeparator}*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static int GameDistributionBoundary(string raw, int end)
    {
        var tail = GameDistributionTail.Match(raw[..end]);
        return tail.Success && raw[..tail.Index].Any(char.IsLetter) ? tail.Index : end;
    }

    // PC game identity numbers/annual editions are not video release years. This
    // policy owns that distinction and its distribution-aware title normalization.
    private sealed class GameCategoryParser : CategoryParser
    {
        public override string Normalize(string raw, UnifiedCategory category)
            => Regex.Replace(raw, @"\s+", ".").Replace(':', '.').Replace('_', '.');

        public override Match? FindYear(ParseInput input, TechnicalSuffix suffix)
        {
            var raw = input.Tokens;
            var distribution = GameDistributionBoundary(raw, suffix.Start);
            if (distribution < suffix.Start) raw = raw[..distribution];
            var matches = FindYearCandidates(raw);
            if (matches.Count == 0) return null;
            var explicitYear = matches.LastOrDefault(m => IsExplicitYear(raw, m));
            if (explicitYear is not null) return explicitYear;
            var technical = suffix.Start;
            var candidate = matches.LastOrDefault(m => m.Index < technical);
            if (candidate is not null && RxYearRange.Matches(raw).Cast<Match>().Any(range => candidate.Index >= range.Index && candidate.Index < range.Index + range.Length)) return null;
            if (candidate is not null && matches.Count >= 2 && candidate != matches[0]) return candidate;
            // An explicitly delimited metadata region can contain a release date, but a version/build component cannot.
            return matches.FirstOrDefault(m => m.Index >= technical &&
                !new[] { RxGameVersion, RxGameBuild, RxGameVersionNaked, RxGameBuildNum }.Any(rx =>
                    rx.Matches(raw).Cast<Match>().Any(number => m.Index >= number.Index && m.Index < number.Index + number.Length)));
        }

        public override string CleanTitle(ParseInput input, ParsedTitle parsed, TechnicalSuffix suffix, Match? year)
        {
            var raw = input.Tokens;
            var boundary = FindTitleBoundaryForYear(raw, suffix, year);
            var onlineFix = Regex.Match(raw[..boundary], @"(?i)[._+-]online[._+-]+fix[._+-]*$");
            if (onlineFix.Success && onlineFix.Index > 0 && (year is not null || suffix.Start < raw.Length))
                boundary = onlineFix.Index;
            var update = Regex.Match(raw, @"(?i)[.]update[.](?:\d{4,}[.](?:[a-z]\d+|\d+))[.]*-[.]*(?:\d{4,}[.](?:[a-z]\d+|\d+))$");
            if (update.Success && update.Index > 0)
            {
                boundary = Math.Min(boundary, update.Index);
                parsed.ReleaseGroup = null;
            }
            var bracketedTail = Regex.Match(raw[..boundary].TrimEnd('.', '-', '_', '+'),
                @"(?i)[.]?(?:\[(?<group>[a-z0-9]+)[.]repack\]|\((?:[a-z]{2,3}/){1,2}[a-z]{2,3}\))[.]*$");
            if (bracketedTail.Success && bracketedTail.Index > 0 &&
                (bracketedTail.Groups["group"].Success
                    ? IsKnownGameSceneSignature("-" + bracketedTail.Groups["group"].Value)
                    : bracketedTail.Value.Trim('.', '(', ')').Split('/').All(lang => RxGameLang.IsMatch(lang))))
            {
                boundary = bracketedTail.Index;
                if (bracketedTail.Groups["group"].Success) parsed.ReleaseGroup ??= bracketedTail.Groups["group"].Value;
            }
            var prefix = Regex.Match(raw, @"^(?<group>[a-z0-9]+)-(?=[^.]+\.[^.]+)");
            var titleStart = 0;
            if (prefix.Success && prefix.Length < boundary && IsKnownGameSceneSignature("-" + prefix.Groups["group"].Value))
            {
                titleStart = prefix.Length;
                parsed.ReleaseGroup ??= prefix.Groups["group"].Value;
            }
            // Recover an edition even when the existing technical boundary
            // starts at the same token that contains the edition name.
            var version = RxGameVersion.Match(raw);
            if (version.Success && version.Index > 0 && suffix.Start <= version.Index + version.Length)
            {
                var edition = CommercialGameEdition.Match(raw[..version.Index].TrimEnd('.', '-'));
                if (edition.Success && edition.Index > 0 && raw[..edition.Index].Any(char.IsLetter))
                    parsed.Edition = string.Join(' ', edition.Value.Trim('.').Split('.')
                        .Select(word => char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant()));
            }
            var recomp = RecompVersionBeforeScene.Match(raw);
            if (recomp.Success && recomp.Index > 0 && recomp.Index + recomp.Length <= boundary &&
                IsKnownGameSceneSignature(recomp.Groups["scene"].Value))
            {
                // The version is explicit. RECOMP can identify a port, so keep it.
                raw = raw.Remove(recomp.Index, recomp.Length);
                boundary -= recomp.Length;
            }
            boundary = GameDistributionBoundary(raw, boundary);
            return FinishTitle(PrepareTitle(raw[titleStart..], boundary - titleStart, preserveGameNumbers: true));
        }
    }
}
