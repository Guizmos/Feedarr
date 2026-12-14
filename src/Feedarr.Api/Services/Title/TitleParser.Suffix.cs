using System.Collections.Frozen;
using System.Text.RegularExpressions;
using Feedarr.Api.Models;

namespace Feedarr.Api.Services.Titles;

public sealed partial class TitleParser
{
    private sealed record TechnicalSuffix(int Start, bool Rich, string? Resolution, string? Source, string? Codec, string? Group, int? EpisodeLanguageStart, string? AlternateTitle);

    // Shared technical recognition; category policies consume this result without re-tokenizing.
    private static class TechnicalRecognition
    {
        private sealed record SuffixToken(int Start, int End, string Value, string Kind, string? Normalized = null, string? Projection = null)
        {
            public bool Anchor => Kind is "source" or "codec" or "resolution" or "video" or "version" or "build" or "platform";
            public bool SourceHint => Projection == "source" || Kind == "source-hint";
            public bool LegacyCodec => Projection == "codec";
            public bool NumericVideoResolution => Kind == "video" && char.IsDigit(Value[0]);
            public bool RichVideo => Kind is "source" or "codec" || Kind == "video" && !NumericVideoResolution;
        }

        private sealed class TokenVocabulary
        {
            public Regex Pattern { get; }
            public (int Group, string Kind, string? Value)[] Rules { get; }

            public TokenVocabulary(Regex pattern, bool game)
            {
                Pattern = pattern;
                var rules = new List<(int, string, string?)>();
                // Each lexer alternative populates a single rule group.
                // Check the frequent video token classes before format aliases.
                foreach (var kind in game ? new[] { "version", "build", "naked", "platform", "language", "scene", "edition", "distribution", "metadata" }
                             : new[] { "literal", "language", "resolution", "flag", "video", "light", "dimensions", "disc" })
                    rules.Add((pattern.GroupNumberFromName(kind), kind, null));
                if (!game)
                {
                    for (var i = 0; i < Codecs.Length; i++) rules.Add((pattern.GroupNumberFromName($"codec{i}"), "codec", Codecs[i].value));
                    for (var i = 0; i < Sources.Length; i++) rules.Add((pattern.GroupNumberFromName($"source{i}"), "source", Sources[i].value));
                }
                Rules = rules.ToArray();
            }
        }

        // One ordered vocabulary per medium. Long compounds precede short tokens. Lazy
        // construction avoids static initialization ordering across partial class files.
        private const string VideoLanguagePattern = @"(?i)\b(?:MULTI\d*|DUAL|VFF|VFQ|VFI|VF\d*|VOSTFR|VOST|VOF|TRUEFRENCH|SUBFRENCH|FRENCH|ENGLISH|ENG|FR|EN|VO)\b";

        private static readonly Lazy<TokenVocabulary> VideoTokenLexer = new(() => CreateVideoTokenLexer(enriched: true));
        private static readonly Lazy<TokenVocabulary> OtherTokenLexer = new(() => CreateVideoTokenLexer(enriched: false));

        private static TokenVocabulary CreateVideoTokenLexer(bool enriched)
        {
            string[] structures =
            [
                    @"(?<light>(?i)\b(?:4K|\d{3,4}[pi])[ ._-]*LIGHT\b)",
                    $"(?<resolution>{RxRes})",
                    @"(?<video>(?i)\b(?:\d{3,4}[pi]|DTS(?:[ .-]?(?:HDHRA|HD|X|MA))*|E[ .-]?AC[ .-]?3|AC-3|(?:SUB[ .]+)?AC3@\d+Kbps|EAC3(?:\d[ .]\d)?|AAC(?:[ .]?\d[ .]\d)?|DDP?\d?|TRUE[ .-]?HD|(?:DOLBY[ .-]+)?ATMOS|FLAC|OPUS|MP3|PROPER)\b)",
                    @"(?<flag>(?i)\b(?:HDR(?:10\+?)?|HDLIGHT(?:DD\d)?|\d{1,2}[ .]*bits?|[2571][ .][01]|\dch|MULTIPLE[ .]+SUBTITLES?)\b)",
                    @"(?<dimensions>(?i)\b\d{3,4}x\d{3,4}\b)",
                    @"(?<disc>(?i)\bFULLBD(?:25|50|66|100)\b)",
                    $"(?<language>{VideoLanguagePattern})"
            ];
            var structuralPattern = new Regex(string.Join("|", structures));
            // Only compounds that would be masked by a shorter structural
            // match need priority. Keep the high-frequency structures first
            // for the rest of the vocabulary.
            var keys = VideoMarkers.Where(entry => enriched || IsCoreVideoMarker(entry.Value)).Select(entry => entry.Key);
            var priority = keys.Where(key =>
            {
                var match = structuralPattern.Match(key);
                return match.Success && match.Index == 0;
            }).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var alternatives = Sources.Select((source, i) => $"(?<source{i}>{source.rx})")
                .Concat(Codecs.Select((codec, i) => $"(?<codec{i}>{codec.rx})"))
                .Concat(priority.Count == 0 ? [] : new[] { LiteralPattern(priority) })
                .Concat(structures)
                .Append(LiteralPattern(keys.Where(key => !priority.Contains(key))));
            return new TokenVocabulary(new Regex(string.Join("|", alternatives), RegexOptions.Compiled), false);

            static string LiteralPattern(IEnumerable<string> keys)
                => @"(?<literal>(?i)\b(?:" + VideoLiteralAlternatives(keys, 0) + @")\b)";
        }

        private static readonly Lazy<TokenVocabulary> GameTokenLexer = new(() => new TokenVocabulary(new Regex(string.Join("|", new[]
        {
            $"(?<version>{RxGameVersion})", $"(?<build>{RxGameBuild}|{RxGameSlashBuild})",
            $"(?<naked>{RxGameVersionNaked})", $"(?<platform>{RxGamePlatform})",
            $"(?<language>{RxGameLang})", $"(?<scene>{RxGameScene})",
            $"(?<edition>{RxGameEditionShort})",
            "(?<metadata>" + string.Join("|", GameMetadataPatterns.Where(rx => rx != RxGameVersion && rx != RxGameBuild && rx != RxGameSlashBuild && rx != RxGameEditionShort).Select(rx => rx.ToString())) + ")",
            @"(?<distribution>(?i)(?:^|[._+-])(?:complete|conversion)(?=[._+-]|$))"
        }), RegexOptions.Compiled), true));

        // Distribution labels bridge known technical tokens, but never establish a
        // work boundary on their own. Keep this vocabulary scoped to films/series.
        private static readonly Regex VideoDistributionTags = new(
            @"(?i)\b(?:BDREMUX|FRTV|TV5M|TV5P|AMAZN|INTERNAL)\b", RegexOptions.Compiled);
        private static readonly Regex GameStorefront = new(@"(?i)^(?:steam|gog|egs)$", RegexOptions.Compiled);
        private const string FullDisc = @"FULL[ .-]+DISC";
        private const string Vc1 = @"VC[ -]?1";
        // VC-1 stays out of the general lexer and group recognition.
        private static readonly Regex Vc1InSuffix = new($@"(?i)(?<=\s){Vc1}\b", RegexOptions.Compiled);

        private static readonly Regex VideoBridges = new(
            $@"(?i)\b(?:MHD|CORE|(?<fullDisc>{FullDisc})|COMPLETE|BURAY|BLURAYX26[45]|MULT|ULTIMATE[ .-]+COLLECTOR['’]?S[ .-]+EDITION[ .-]+4K[ .-]+REMASTER|(?<webService>WAVVE|VIU)|(?<vhsAudio>VHSRIP[ .-]+VORBIS)|(?<webInterstitial>QSV|MA|FLMN|NOWTVIT|VIKI|ATVP|PMTP|RMCPLUS|ONF|3D[ .-]+FTAB)|(?<discCodec>{Vc1}))\b",
            RegexOptions.Compiled);

        // A shared prefix is tested once, even when many spellings start
        // with it. An extension of a word is tried before the word itself.
        private static string VideoLiteralAlternatives(IEnumerable<string> keys, int offset)
        {
            var terminal = false;
            var branches = new List<string>();
            foreach (var group in keys.GroupBy(key => key.Length == offset ? '\0' : char.ToUpperInvariant(key[offset])))
            {
                if (group.Key == '\0')
                {
                    terminal = true;
                    continue;
                }

                var prefix = group.Key == ' ' ? @"[ .]+" : Regex.Escape(group.Key.ToString());
                branches.Add(prefix + VideoLiteralAlternatives(group, offset + 1));
            }
            if (branches.Count == 0) return "";
            if (terminal) return "(?:" + string.Join("|", branches) + ")?";
            return branches.Count == 1 ? branches[0] : "(?:" + string.Join("|", branches) + ")";
        }

        private static bool IsCoreVideoMarker(VideoMarker marker)
            => marker.Kind is "video" or "language" or "flag" or "service";

        private static readonly Lazy<(FrozenDictionary<string, bool> Words, Regex Compounds)> EnrichedMarkerGate = new(() =>
        {
            // The value distinguishes a whole word from a compound prefix.
            // If both roles exist, the whole word is enough to select the lexer.
            var words = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            var compounds = new List<string>();
            foreach (var (key, marker) in VideoMarkers)
            {
                if (IsCoreVideoMarker(marker)) continue;
                var length = 0;
                while (length < key.Length && char.IsLetterOrDigit(key[length])) length++;
                if (length == key.Length) words[key] = true;
                else
                {
                    words.TryAdd(key[..length], false);
                    compounds.Add(key);
                }
            }
            return (words.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase),
                new Regex(@"(?i)\A(?:" + VideoLiteralAlternatives(compounds, 0) + @")\b", RegexOptions.Compiled));
        });

        private static bool MayContainEnrichedMarker(ReadOnlySpan<char> raw)
        {
            // Keep the smaller grammar for the common path. A compound
            // prefix such as DTS alone does not require the expanded lexer.
            var gate = EnrichedMarkerGate.Value;
            var words = gate.Words.GetAlternateLookup<ReadOnlySpan<char>>();
            var start = 0;
            while (start < raw.Length)
            {
                if (!char.IsLetterOrDigit(raw[start]))
                {
                    start++;
                    continue;
                }

                var end = start + 1;
                while (end < raw.Length && char.IsLetterOrDigit(raw[end])) end++;
                var word = raw[start..end];
                if (words.TryGetValue(word, out var wholeWord) && (wholeWord || gate.Compounds.IsMatch(raw[start..])))
                    return true;
                start = end;
            }
            return false;
        }

        private static VideoMarker? FindVideoMarker(string spelling)
        {
            if (VideoMarkers.TryGetValue(spelling, out var marker)) return marker;
            // Literal compounds have canonical space-separated keys while the
            // lexer also accepts the scene separators used by the existing rules.
            return VideoMarkers.GetValueOrDefault(Regex.Replace(spelling, @"[ .]+", " "));
        }

        private static List<SuffixToken> ReadSuffixTokens(string raw, bool game, bool forGroup = false, UnifiedCategory category = UnifiedCategory.Autre, bool? enriched = null)
        {
            var result = new List<SuffixToken>();
            var scan = game ? new string(raw.Select(c => char.IsWhiteSpace(c) || "[]():".Contains(c) ? '.' : c).ToArray()) : raw;
            var video = SupportsGluedVideoTokens(category);
            var useEnriched = enriched ?? (video && MayContainEnrichedMarker(scan));
            var vocabulary = game ? GameTokenLexer.Value : useEnriched ? VideoTokenLexer.Value : OtherTokenLexer.Value;
            for (var match = vocabulary.Pattern.Match(scan); match.Success; match = match.NextMatch())
            {
                foreach (var rule in vocabulary.Rules)
                {
                    if (!match.Groups[rule.Group].Success) continue;
                    if (rule.Kind == "distribution" && !forGroup) break;
                    var value = match.Value;
                    if (rule.Kind == "literal")
                    {
                        if (FindVideoMarker(value) is { } marker)
                            result.Add(new(match.Index, match.Index + match.Length, value, marker.Kind, marker.Value, marker.Projection));
                    }
                    else if (rule.Kind != "dimensions" || video)
                        result.Add(new(match.Index, match.Index + match.Length, value,
                            rule.Kind == "dimensions" ? "flag" : rule.Kind, rule.Value));
                    break;
                }
            }
            if (useEnriched)
            {
                for (var i = result.Count - 1; i >= 0; i--)
                {
                    var token = result[i];
                    if (token.Kind == "extension" && !scan.AsSpan(token.End).Trim().IsEmpty ||
                        token.Kind == "web-service" && !WithinWebChain(i))
                        result.RemoveAt(i);
                }
            }

            bool WithinWebChain(int index)
            {
                // Both directions support provider names placed before or after WEB.
                return Connected(-1) || Connected(1);

                bool Connected(int step)
                {
                    var last = result[index];
                    for (var j = index + step; j >= 0 && j < result.Count; j += step)
                    {
                        var next = result[j];
                        var start = step < 0 ? next.End : last.End;
                        var end = step < 0 ? last.Start : next.Start;
                        if (end < start || !VideoTokenGap(scan.AsSpan(start, end - start))) return false;
                        if (IsWebSource(next)) return true;
                        if (next.Kind is "source" or "extension") return false;
                        last = next;
                    }
                    return false;
                }
            }

            if (!game && category is UnifiedCategory.Film or UnifiedCategory.Serie)
            {
                var lexicalCount = result.Count;
                foreach (var match in VideoDistributionTags.EnumerateMatches(scan))
                {
                    var start = match.Index;
                    var value = scan.AsSpan(start, match.Length);
                    // INTERNAL can close a full-disc suffix (one source anchor), but
                    // must not become a title boundary without date/language/source evidence.
                    if (value.Equals("INTERNAL", StringComparison.OrdinalIgnoreCase) &&
                        !(category == UnifiedCategory.Film && result.Any(t => t.Kind == "source" && t.End <= start &&
                            TokenGap(scan[t.End..start]) && FindYearCandidates(scan[..t.Start]).Count > 0 &&
                            result.Any(l => l.Kind == "language" && l.End <= t.Start)))) continue;
                    var source = value.Equals("BDREMUX", StringComparison.OrdinalIgnoreCase) ? "BluRay" : null;
                    result.Add(new(start, start + match.Length, value.ToString(), "distribution", source));
                }
                if (category == UnifiedCategory.Film)
                {
                    foreach (var match in Regex.EnumerateMatches(scan, @"(?i)\bGER\b"))
                    {
                        var start = match.Index;
                        var end = start + match.Length;
                        // Bridge a resolution and a known source, never a standalone title word.
                        if (result.Any(t => t.Kind == "resolution" && t.End <= start && TokenGap(scan[t.End..start])) &&
                            result.Any(t => t.Kind == "source" && t.Start >= end))
                            result.Add(new(start, end, scan[start..end], "language"));
                    }
                }
                if (result.Count != lexicalCount)
                    result.Sort((left, right) => left.Start.CompareTo(right.Start));
            }
            return result;
        }

        // Reuse the existing lexer to split fully recognized compact
        // video metadata. Never split arbitrary fragments of a work title.
        public static bool SupportsGluedVideoTokens(UnifiedCategory category)
            => category is UnifiedCategory.Film
                or UnifiedCategory.Serie
                or UnifiedCategory.Animation
                or UnifiedCategory.Anime
                or UnifiedCategory.Emission
                or UnifiedCategory.Spectacle;

        // A cheap lexical gate: only complete compact blocks that could contain
        // multiple existing markers (or a year glued to a marker) enter recovery.
        private static readonly Regex CompactVideoBlocks = new(@"[A-Za-z0-9]{4,}", RegexOptions.Compiled);
        private static readonly Lazy<Regex> GluedVideoBlockGate = new(() =>
        {
            var patterns = Sources.Select(x => x.rx.ToString())
                .Concat(Codecs.Select(x => x.rx.ToString()))
                .Concat(new[] { RxRes.ToString(), VideoLanguagePattern, "WEB" });
            var token = "(?:" + string.Join("|", patterns.Select(p =>
                "(?:" + p.Replace("(?i)", "").Replace(@"\b", "") + ")")) + ")";
            return new Regex(@"\A(?!" + token + @"\z)(?:(?:19|20)\d{2}" + token +
                "+|" + token + @"{2,})\z", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
        });

        private static bool MayContainGluedVideoTokens(string raw)
        {
            foreach (var block in CompactVideoBlocks.EnumerateMatches(raw.AsSpan()))
            {
                if (block.Index == 0 || block.Length > 64) continue;
                var value = raw.AsSpan(block.Index, block.Length);
                if (char.IsAsciiDigit(value[0]) &&
                    value.IndexOfAnyInRange('A', 'Z') < 0 && value.IndexOfAnyInRange('a', 'z') < 0)
                    continue;
                if (GluedVideoBlockGate.Value.IsMatch(value)) return true;
            }
            return false;
        }

        public static string NormalizeGluedVideoTokens(string raw, out Match? gluedYear)
        {
            gluedYear = null;
            if (!MayContainGluedVideoTokens(raw)) return raw;
            var original = raw;
            // Same-length view: offsets still refer to the unchanged original.
            raw = raw.Replace('.', ' ').Replace('_', ' ').Replace('+', ' ');
            var vocabulary = VideoTokenLexer.Value;

            // Work years are useful context, but episodic and undated
            // releases can also contain fully corroborated technical chains.
            var starts = Regex.Matches(raw, @"\b(?:19|20)\d{2}(?!\d)")
                .Where(year => year.Index > 0)
                .Select(year => (Start: year.Index + year.Length, Year: (Match?)year))
                .Concat(Regex.Matches(raw, @"(?<=[ ._+])(?=[A-Za-z0-9])")
                    .Select(match => (Start: match.Index, Year: (Match?)null)));

            foreach (var candidate in starts)
            {
                var year = candidate.Year;
                var cursor = candidate.Start;
                var insertions = new List<int>();
                var hasResolution = false;
                var hasSource = false;
                var hasCodec = false;
                var invalidOrder = false;

                while (cursor < raw.Length)
                {
                    var previous = cursor;
                    while (cursor < raw.Length && " ._+".Contains(raw[cursor]))
                        cursor++;

                    if (cursor >= raw.Length) break;

                    var match = vocabulary.Pattern.Match(raw, cursor);
                    if (match.Success && match.Index == cursor &&
                        ReadKind(match) is { } known)
                    {
                        if (year is not null && cursor == previous && cursor == year.Index + year.Length)
                            insertions.Add(cursor);

                        Observe(known);
                        cursor += match.Length;
                    }
                    else
                    {
                        var end = cursor;
                        while (end < raw.Length && char.IsAsciiLetterOrDigit(raw[end]))
                            end++;

                        if (end - cursor is < 4 or > 64 ||
                            !GluedVideoBlockGate.Value.IsMatch(raw.AsSpan(cursor, end - cursor))) break;

                        var parts = Split(raw[cursor..end]);
                        if (parts is null || parts.Count < 2) break;

                        if (year is not null && cursor == year.Index + year.Length)
                            insertions.Add(cursor);

                        var position = cursor;
                        foreach (var part in parts)
                        {
                            Observe(part.Kind);
                            position += part.Length;
                            if (position < end) insertions.Add(position);
                        }

                        cursor = end;
                    }

                    if (invalidOrder) break;
                    if (hasResolution && hasSource && hasCodec)
                    {
                        if (insertions.Count == 0 || !HasTechnicalTail(cursor)) break;

                        if (year is not null &&
                            insertions.Contains(year.Index + year.Length))
                            gluedYear = year;

                        var normalized = original;
                        foreach (var position in insertions.Distinct().OrderByDescending(x => x))
                            normalized = normalized.Insert(position, " ");

                        return normalized;
                    }
                }

                void Observe(string kind)
                {
                    // Without a year boundary, do not infer a title cut from a
                    // source/codec before the first resolution (e.g. BluRayx265).
                    if (year is null && !hasResolution && kind is "source" or "codec")
                        invalidOrder = true;
                    hasResolution |= kind == "resolution";
                    hasSource |= kind == "source";
                    hasCodec |= kind == "codec";
                }
            }

            return original;

            bool HasTechnicalTail(int end)
            {
                // A compact chain inside the work title is not a suffix.
                // Require a connected technical tail or a terminal signature.
                // Audio/channel digits and the existing group syntax are valid.
                while (end < raw.Length)
                {
                    var tail = raw[end..];
                    if (TerminalSignature(tail) || TokenGap(tail)) return true;
                    var dash = tail.IndexOf('-');
                    if (dash >= 0 && TokenGap(tail[..dash]) &&
                        TerminalSignature(tail[dash..])) return true;

                    var next = vocabulary.Pattern.Match(raw, end);
                    if (!next.Success || !TokenGap(raw[end..next.Index])) return false;
                    end = next.Index + next.Length;
                }
                return true;
            }

            string? ReadKind(Match match)
            {
                foreach (var rule in vocabulary.Rules)
                {
                    if (!match.Groups[rule.Group].Success) continue;

                    if (rule.Kind == "literal" && FindVideoMarker(match.Value) is { } marker && marker.Value == "WEB")
                        return "source";

                    if (rule.Kind == "codec" && rule.Value == "AC3")
                        return null;

                    return rule.Kind is "language" or "resolution" or "source" or "codec"
                        ? rule.Kind : null;
                }

                return null;
            }

            List<(int Length, string Kind)>? Split(string value)
            {
                var failed = new HashSet<int>();
                return Visit(0);

                List<(int Length, string Kind)>? Visit(int start)
                {
                    if (start == value.Length) return [];
                    if (failed.Contains(start)) return null;

                    for (var length = value.Length - start; length >= 2; length--)
                    {
                        var fragment = value.Substring(start, length);
                        var match = vocabulary.Pattern.Match(fragment);

                        if (!match.Success || match.Index != 0 ||
                            match.Length != fragment.Length ||
                            (ReadKind(match) ?? (fragment.Equals("AC3", StringComparison.OrdinalIgnoreCase) ? "audio" : null)) is not { } kind) continue;

                        var rest = Visit(start + length);
                        if (rest is null) continue;

                        rest.Insert(0, (length, kind));
                        return rest;
                    }

                    failed.Add(start);
                    return null;
                }
            }
        }

        private static bool TryBridgeVideoSequence(string raw, List<SuffixToken> originalTokens, SuffixToken resolution)
        {
            if (resolution.Kind != "resolution" || resolution.Value.Equals("4k", StringComparison.OrdinalIgnoreCase))
                return false;

            // MA inside an existing DTS-HD MA token is audio metadata.
            var matches = VideoBridges.Matches(raw, resolution.End)
                .Where(m => !m.Groups["webInterstitial"].Success ||
                    !originalTokens.Any(t => t.Start <= m.Index && t.End >= m.Index + m.Length))
                .ToArray();
            if (matches.Length == 0) return false;

            // Treat compound bridge candidates atomically during qualification.
            // Unqualified candidates leave the original lexer output untouched.
            var tokens = originalTokens.Where(t => t.Start >= resolution.End &&
                    !matches.Any(m => m.Index < t.End && m.Index + m.Length > t.Start))
                .Concat(matches.Select(m => new SuffixToken(m.Index, m.Index + m.Length, m.Value,
                    m.Groups["webInterstitial"].Success ? "web-bridge" :
                    m.Groups["fullDisc"].Success ? "disc-bridge" :
                    m.Groups["discCodec"].Success ? "disc-codec" : "bridge",
                    m.Groups["webService"].Success ? "WEB" : m.Groups["vhsAudio"].Success ? "VHSRip" : null)))
                .OrderBy(t => t.Start).ToList();
            var qualified = new List<SuffixToken>();
            var end = resolution.End;
            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.Start < end || token.Kind == "resolution" ||
                    raw.AsSpan(end, token.Start - end).ContainsAnyExcept(" ._+-\t".AsSpan())) return false;
                if (token.Anchor || token.Kind == "disc-codec")
                {
                    if (qualified.Count == 0 || token.Value.Equals("PROPER", StringComparison.OrdinalIgnoreCase) ||
                        (token.Kind == "disc-codec" && !qualified.Any(b => b.Kind == "disc-bridge")) ||
                        qualified.Any(bridge => bridge.Normalized switch
                        {
                            "WEB" => !IsWebSource(token),
                            "VHSRip" => token.Kind != "codec" || token.Normalized == "AC3",
                            _ => false
                        }) ||
                        (qualified.Any(b => b.Kind == "web-bridge") &&
                            (!IsWebSource(token) || !HasConnectedVideoCodec(raw, tokens, i))))
                        return false;
                    AddVideoBridges(originalTokens, qualified);
                    return true;
                }
                if (token.Kind is "bridge" or "web-bridge" or "disc-bridge") qualified.Add(token);
                end = token.End;
            }
            return false;
        }

        private static Match? CompactVideoLabel(string gap)
        {
            if (gap.Length is < 5 or > 16) return null;
            var match = Regex.Match(gap, @"^[ ._]+(?<label>[A-Za-z][A-Za-z0-9]{2,7})[ ._]+$");
            if (!match.Success) return null;
            var label = match.Groups["label"];
            // GER is scoped by the film language rule, even when it looks like an unknown acronym.
            return !label.Value.Equals("GER", StringComparison.OrdinalIgnoreCase) && label.Value.Count(char.IsUpper) >= 2 && label.Value.Count(char.IsLower) <= 1 ? match : null;
        }

        private static int ConnectedVideoSource(string raw, List<SuffixToken> tokens, int resolutionIndex)
        {
            var source = tokens.FindIndex(resolutionIndex + 1, t => t.Anchor);
            return source >= 0 && (tokens[source].Kind == "source" || IsWebSource(tokens[source])) &&
                HasConnectedVideoCodec(raw, tokens, source) ? source : -1;
        }

        private const int VideoEvidenceWindow = 160;

        private static bool TryBridgeUnknownVideoLabel(string raw, List<SuffixToken> tokens, SuffixToken anchor)
        {
            if (anchor.Kind is not ("resolution" or "source")) return false;
            var index = tokens.IndexOf(anchor);
            var end = anchor.End;
            var bridged = false;
            for (var i = index + 1; i < tokens.Count && tokens[i].Start - anchor.End <= VideoEvidenceWindow; i++)
            {
                var token = tokens[i];
                if (token.Start < end || token.Kind == anchor.Kind) return false;
                var gap = raw.AsSpan(end, token.Start - end);
                if (gap.TrimStart().StartsWith("-")) return false;
                if (!VideoTokenGap(gap))
                {
                    if (!QualifiedVideoGap(gap)) return false;
                    bridged = true;
                }
                if (bridged && (token.Kind is "resolution" or "source" or "source-hint" or "codec-hint" ||
                    token.Kind == "codec" && token.Normalized != "AC3" ||
                    token.LegacyCodec))
                    return HasReleasePrefix();
                end = token.End;
            }
            return false;

            bool HasReleasePrefix()
            {
                // Do not infer metadata from the title or an episode subject. The
                // anchor needs a release prefix that independently locates this zone.
                var prefix = raw[..anchor.Start];
                var year = FindYearCandidates(prefix).LastOrDefault();
                var dated = year is not null && IsMetadataWords(prefix[(year.Index + year.Length)..]);
                var precededByLanguage = false;
                for (var i = index - 1; i >= 0 && anchor.Start - tokens[i].End <= VideoEvidenceWindow &&
                    tokens[i].Kind is "flag" or "language"; i--)
                {
                    var prefixGap = raw.AsSpan(tokens[i].End, tokens[i + 1].Start - tokens[i].End);
                    if (!VideoTokenGap(prefixGap) && !QualifiedVideoGap(prefixGap)) break;
                    if (tokens[i].Kind == "language")
                    {
                        precededByLanguage = true;
                        break;
                    }
                }
                return dated || precededByLanguage;
            }
        }

        private static bool VideoTokenGap(ReadOnlySpan<char> gap)
            => gap.IndexOfAnyExcept(" ._+-/()[]\t0123456789") < 0 &&
               (gap.Length < 4 || !gap.ContainsAnyInRange('0', '9') ||
                !Regex.IsMatch(gap, @"(?<!\d)(?:19|20)\d{2}(?!\d)"));

        private static bool QualifiedVideoGap(ReadOnlySpan<char> gap)
        {
            // The normalized view has spaces for scene separators. Require
            // acronym, mixed-case or alphanumeric shape for each unknown label.
            if (gap.Length is < 3 or > VideoEvidenceWindow || !char.IsWhiteSpace(gap[0]) || !char.IsWhiteSpace(gap[^1]))
                return false;
            foreach (var part in gap.SplitAny(" ._"))
            {
                var label = gap[part];
                if (label.IsEmpty) continue;
                if (label.Length is < 2 or > 16 || !char.IsAsciiLetter(label[0]) || VideoDistributionTags.IsMatch(label) ||
                    Regex.IsMatch(label, @"[^A-Za-z0-9]|^(?i:GER|S\d+(?:[ED]\d+)?|E\d+)$"))
                    return false;
                var technicalShape = false;
                foreach (var character in label[1..])
                    technicalShape |= char.IsAsciiLetterUpper(character) || char.IsAsciiDigit(character);
                if (!technicalShape) return false;
            }
            return true;
        }

        private static int VideoLanguageBoundary(string raw, List<SuffixToken> tokens, int resolutionIndex, UnifiedCategory category)
        {
            var right = resolutionIndex;
            while (right > 0 && (tokens[right - 1].Kind == "language" || tokens[right - 1].Kind == "flag" &&
                    tokens[right - 1].Value.Equals("AD", StringComparison.OrdinalIgnoreCase)) &&
                TokenGap(raw[tokens[right - 1].End..tokens[right].Start]))
                right--;
            // A compact distribution label may occur directly after the
            // release year, before a fully corroborated language/format chain.
            if (category == UnifiedCategory.Film &&
                right < resolutionIndex &&
                tokens[right].Kind == "language" &&
                ConnectedVideoSource(raw, tokens, resolutionIndex) >= 0)
            {
                var prefixBeforeLanguage = raw[..tokens[right].Start];
                var candidate = Regex.Match(prefixBeforeLanguage,
                    @"\S[ ._]+(?:19|20)\d{2}[ ._]+(?<label>[A-Za-z][A-Za-z0-9]{3,7})[ ._]+$");

                if (candidate.Success)
                {
                    var label = candidate.Groups["label"];
                    var compactGap = "." + label.Value + ".";
                    var acronym = CompactVideoLabel(compactGap) is not null;
                    var mixedCase = label.Value.Count(char.IsUpper) >= 3 &&
                        label.Value.Count(char.IsLower) <= 2;

                    if ((acronym || mixedCase) &&
                        FindYearCandidates(raw[..label.Index]).Count == 1 &&
                        !Regex.IsMatch(label.Value,
                            @"(?i)^(?:DOC|S\d+|E\d+|S\d+E\d+|S\d+D\d+|\d+x\d+|DC|THEATRICAL|UNRATED|IMAX|FINAL|COMPLETE|PACK)$") &&
                        !label.Value.Equals("GER", StringComparison.OrdinalIgnoreCase) &&
                        !tokens.Any(t => t.Kind is not ("revision" or "extra") && t.Start < label.Index + label.Length &&
                            t.End > label.Index))
                        return label.Index;
                }
            }

            var left = right - 1;
            if (right == resolutionIndex || left < 0 || tokens[left].Kind != "language" ||
                CompactVideoLabel(raw[tokens[left].End..tokens[right].Start]) is null ||
                ConnectedVideoSource(raw, tokens, resolutionIndex) < 0)
                return tokens[resolutionIndex].Start;

            var boundary = tokens[left].End;
            while (left > 0 && tokens[left - 1].Kind == "language" &&
                TokenGap(raw[tokens[left - 1].End..tokens[left].Start]))
                left--;
            // Keep the left-hand languages for the regular suffix trim. Require
            // an adjacent date so an earlier title word cannot become the boundary.
            var prefix = raw[..tokens[left].Start].TrimEnd(' ', '.', '_', ')');
            return Regex.IsMatch(prefix, @"\S[ ._(]+(?:19|20)\d{2}$") ? boundary : tokens[resolutionIndex].Start;
        }

        private static bool IsWebSource(SuffixToken token) => token.Normalized is "WEB" or "WEB-DL" or "WEBRip" or "WEBCap";

        private static bool HasConnectedVideoCodec(string raw, List<SuffixToken> tokens, int sourceIndex)
        {
            var end = tokens[sourceIndex].End;
            for (var i = sourceIndex + 1; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (!TokenGap(raw[end..token.Start]) || token.Kind is "source" or "resolution" or "extra" or "web-service" or "revision" ||
                    token.NumericVideoResolution || IsWebSource(token)) return false;
                if ((token.Kind == "codec" && token.Normalized != "AC3") || token.LegacyCodec)
                    return true;
                end = token.End;
            }
            return false;
        }

        private static void AddVideoBridges(List<SuffixToken> tokens, List<SuffixToken> bridges)
        {
            tokens.RemoveAll(t => bridges.Any(b => b.Start < t.End && b.End > t.Start));
            foreach (var token in bridges)
            {
                // Spelling and concatenation variants are format evidence only inside
                // a chain bounded by a resolution and an independent technical anchor.
                if (token.Normalized == "VHSRip")
                    tokens.Add(token with { Kind = "source" });
                else if (token.Value.Equals("BuRay", StringComparison.OrdinalIgnoreCase))
                    tokens.Add(token with { Kind = "source", Normalized = "BluRay" });
                else if (token.Value.StartsWith("BluRay", StringComparison.OrdinalIgnoreCase))
                {
                    var split = token.Start + "BluRay".Length;
                    tokens.Add(new(token.Start, split, token.Value[..6], "source", "BluRay"));
                    var codec = token.Value[6..].ToLowerInvariant();
                    tokens.Add(new(split, token.End, codec, "codec", codec));
                }
                else tokens.Add(token);
            }
            tokens.Sort((left, right) => left.Start.CompareTo(right.Start));
        }

        private static bool TokenGap(string value)
            => value.All(c => char.IsWhiteSpace(c) || char.IsDigit(c) || "._+-/()[]".Contains(c));

        private static bool TerminalSignature(string value)
            => string.IsNullOrWhiteSpace(value.Trim(' ', '.', '(', ')', '[', ']')) ||
               Regex.IsMatch(value, @"^\s*[-_]\s*[\p{L}0-9][\p{L}0-9 ._\-]{0,50}[\])]?[\s.]*$") ||
               Regex.IsMatch(value, @"(?i)^\s*[\])]?(?:\s*\[[a-f0-9]{8}\])?\s*$");

        private static bool EstablishedSequence(string raw, List<SuffixToken> tokens, int index, bool video = false)
        {
            var anchors = tokens[index].Anchor ? 1 : 0;
            var end = tokens[index].End;
            for (var j = index + 1; j < tokens.Count; j++)
            {
                if (!TokenGap(raw[end..tokens[j].Start]) ||
                    video && tokens[index].Normalized == "WEB" && !VideoTokenGap(raw.AsSpan(end, tokens[j].Start - end)))
                    break;
                if (tokens[j].Anchor && ++anchors >= 2) return true;
                end = tokens[j].End;
            }
            // Once two independent technical tokens agree, later unknown text is suffix
            // content, not a reason to put all the preceding technical tokens in the title.
            return anchors >= 2 || TerminalSignature(raw[end..]);
        }

        private static bool TryBridgeBdRemuxLanguageTail(string raw, List<SuffixToken> tokens, SuffixToken resolution)
        {
            if (resolution.Kind != "resolution" || resolution.Value.Equals("4k", StringComparison.OrdinalIgnoreCase) ||
                !Regex.IsMatch(raw[resolution.End..],
                    @"(?i)^\s+CUSTOM\s+MULTI\d*\s+(?<lang>FR|EN|DE|ES|IT|PT)-(?!\k<lang>\b)(?:FR|EN|DE|ES|IT|PT)\s+\d{3}$"))
                return false;

            var source = Regex.Match(raw[..resolution.Start], @"(?i)\b(?:19|20)\d{2}\s+(?<disc>BD\s+REMUX)\s+$");
            if (!source.Success) return false;
            var disc = source.Groups["disc"];
            AddVideoBridges(tokens, [new(disc.Index, disc.Index + disc.Length, disc.Value, "source", "BluRay")]);
            return true;
        }

        private static bool IsDatedDiscSequence(string raw, List<SuffixToken> tokens, int index)
        {
            var disc = tokens[index];
            if (disc.Kind != "disc" && !disc.Value.Equals("ISO", StringComparison.OrdinalIgnoreCase) &&
                disc is not { Kind: "source-hint", Normalized: "BluRay" }) return false;

            var year = FindYearCandidates(raw[..disc.Start]).LastOrDefault();
            if (year is null || !raw.AsSpan(year.Index + year.Length, disc.Start - year.Index - year.Length)
                    .Trim().IsEmpty || raw.Length - disc.Start > VideoEvidenceWindow)
                return false;

            // A disc layout has no mandatory resolution or video codec. The
            // language and audio must independently corroborate the container.
            var language = false;
            var audio = false;
            var previous = disc;
            for (var i = index + 1; i < tokens.Count; i++)
            {
                var token = tokens[i];
                var gap = raw.AsSpan(previous.End, token.Start - previous.End);
                // The lexer may see only the first member of a language pair.
                if (previous.Kind == "language" &&
                    gap.Length > 3 && gap[0] == '-' && char.IsAsciiLetter(gap[1]) && char.IsAsciiLetter(gap[2]))
                {
                    var end = char.IsAsciiLetter(gap[3]) ? 4 : 3;
                    if (end < gap.Length && char.IsWhiteSpace(gap[end]))
                        gap = gap[end..];
                }
                if (!VideoTokenGap(gap) && !QualifiedVideoGap(gap)) return false;
                language |= token.Kind == "language";
                audio |= token.Kind == "audio" || token.Kind == "video" && !token.NumericVideoResolution &&
                    !token.Value.Equals("PROPER", StringComparison.OrdinalIgnoreCase);
                previous = token;
            }
            return language && audio &&
                (VideoTokenGap(raw.AsSpan(previous.End)) || TerminalSignature(raw[previous.End..]));
        }

        private static int FindVideoTechnicalStart(string raw, List<SuffixToken> tokens, UnifiedCategory category)
        {
            for (var i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Start == 0) continue;
                if (category is UnifiedCategory.Film or UnifiedCategory.Animation or UnifiedCategory.Spectacle &&
                    IsDatedDiscSequence(raw, tokens, i))
                    return tokens[i].Start;
                if (!tokens[i].Anchor) continue;
                var anchor = tokens[i];
                var established = EstablishedSequence(raw, tokens, i, video: true);
                if (!established && !TryBridgeVideoSequence(raw, tokens, anchor) && !TryBridgeUnknownVideoLabel(raw, tokens, anchor) &&
                    !TryBridgeBdRemuxLanguageTail(raw, tokens, anchor)) continue;
                i = tokens.IndexOf(anchor);
                var start = anchor.Start;
                var rich = tokens.Skip(i).Any(t => t.RichVideo);
                for (var j = i - 1; j >= 0 && TokenGap(raw[tokens[j].End..start]) && !raw[tokens[j].End..start].Any(char.IsDigit); j--)
                {
                    var token = tokens[j];
                    // Leave languages to TrimVideoSuffix: it tracks their removal as
                    // evidence for the existing edition/pack cleanup rules.
                    if (token.Kind == "language") break;
                    if (token.Kind is "extra" or "revision" or "extension") break;
                    if (token.Kind is "web-service" or "source-hint" or "codec-hint")
                    {
                        // Do not move the work boundary over contextual words without
                        // independent evidence locating the metadata after a year.
                        var year = FindYearCandidates(raw[..token.Start]).LastOrDefault();
                        if (!rich || year is null || !IsMetadataWords(raw[(year.Index + year.Length)..token.Start]))
                            break;
                    }
                    if (token.Kind is "flag" or "light" or "service" or "distribution")
                    {
                        var yearBefore = Regex.IsMatch(raw[..token.Start].TrimEnd(' ', '.', '_'), @"\b(?:19|20)\d{2}$");
                        if (!rich && !yearBefore) break;
                        if (token.Kind is "service" or "distribution" || Regex.IsMatch(token.Value, @"(?i)^(SD|AD|PCM)$"))
                        {
                            var previousMetadata = j > 0 && TokenGap(raw[tokens[j - 1].End..token.Start]) &&
                                (tokens[j - 1].Kind is "language" or "flag");
                            if (!yearBefore && (!previousMetadata || token.Value != token.Value.ToUpperInvariant())) break;
                        }
                    }
                    start = token.Start;
                }
                if (established && anchor.Kind == "resolution")
                    start = Math.Min(start, VideoLanguageBoundary(raw, tokens, i, category));
                // Keep a recognized technical block atomic, including its opening delimiter.
                var open = Math.Max(raw.LastIndexOf('[', start), raw.LastIndexOf('(', start));
                var close = Math.Max(raw.LastIndexOf(']', start), raw.LastIndexOf(')', start));
                if (open > close && TokenGap(raw[(open + 1)..start])) start = open;
                return start > 0 ? start : tokens[i].Start;
            }
            return raw.Length;
        }

        private static int FindGameMetadataStart(string raw, List<SuffixToken> tokens, Match terminalScene)
        {
            var boundary = raw.Length;
            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.Kind == "distribution") continue; // Evidence within a suffix, never a work boundary by itself.
                if (token.Kind == "scene" && raw[token.Start] != '-' &&
                    token.Value.Trim('.', '_', '+').Equals("Reloaded", StringComparison.OrdinalIgnoreCase))
                    continue; // The bare word can name the release's remaster.
                if (token.Kind == "edition" && RxGameEditionShort.IsMatch(token.Value))
                {
                    var block = Math.Max(raw.LastIndexOf('(', token.Start), raw.LastIndexOf('[', token.Start));
                    if (block < 0 || (block != token.Start && !TokenGap(raw[(block + 1)..token.Start])) ||
                        raw.IndexOf(raw[block] == '[' ? ']' : ')', token.End) < 0)
                        continue;
                }
                // A terminal signature does not make an otherwise unqualified edition disposable.
                if (token.Kind == "metadata" && RxGameEditionFull.IsMatch(token.Value) &&
                    terminalScene.Success && !tokens.Any(t => t.Kind is "version" or "build")) continue;
                // An edition is not disposable merely because language/platform tags follow.
                // Retain legacy cleanup only inside an explicit version/build distribution.
                if (token.Kind == "edition" && !tokens.Skip(i + 1).Any(t => t.Kind is "version" or "build"))
                {
                    var block = Math.Max(raw.LastIndexOf('(', token.Start), raw.LastIndexOf('[', token.Start));
                    var inMetadataBlock = block >= 0 && (block == token.Start || TokenGap(raw[(block + 1)..token.Start])) &&
                        raw.IndexOf(raw[block] == '[' ? ']' : ')', token.End) >= 0 &&
                        tokens.Skip(i + 1).Any(t => t.Kind == "metadata");
                    if (!inMetadataBlock) continue;
                }
                var start = token.Start;
                if (start == 0 || (!"._+-".Contains(raw[start]) && char.IsLetterOrDigit(raw[start - 1]))) continue;
                if (token.Kind == "platform" && !Regex.IsMatch(token.Value.Trim(' ', '.', '_', '-'),
                        @"(?i)^(PC|winmac|macwin|linux|macos|windows|x64|x86|win64|win32|amd64|gog|steam|egs|iso|win|mac)$") &&
                    !IsQualifiedGamePortable(token.Value, raw[token.End..])) continue;
                // A distributor signature can close a work title ending in a storefront name.
                if (token.Kind == "platform" && raw[start] != '-' && GameStorefront.IsMatch(token.Value.Trim(' ', '.', '_', '-')) &&
                    !tokens.Where((_, index) => index != i).Any(other =>
                        (other.Kind is "platform" or "language" or "version" or "build" or "naked") &&
                        (other.End <= token.Start && TokenGap(raw[other.End..token.Start]) ||
                         token.End <= other.Start && TokenGap(raw[token.End..other.Start]))))
                    continue;
                var accepted = token.Kind is "version" or "build" or "platform"
                    ? EstablishedSequence(raw, tokens, i)
                    : GameTailIsKnown(raw, tokens, i);
                // Unknown words after a version normally keep it in the title.
                // Recognize only complete distribution chains observed locally,
                // at the version boundary so preceding editions/DLC names survive.
                if (token.Kind == "version" && (IsKnownGameVersionTail(raw[token.End..]) ||
                    IsKnownCombinedGameVersion(raw[start..])))
                    accepted = true;
                if (token.Kind is "version" or "build")
                {
                    var block = Math.Max(raw.LastIndexOf('(', start), raw.LastIndexOf('[', start));
                    if (block >= 0 && (block == start || TokenGap(raw[(block + 1)..start])) &&
                        raw.IndexOf(raw[block] == '[' ? ']' : ')', token.End) >= 0)
                    {
                        accepted = true; // Explicit version/build in a closed metadata block.
                        start = block;
                    }
                }
                if (token.Kind == "naked")
                {
                    while (start < raw.Length && "._+-".Contains(raw[start])) start++;
                    var parts = raw[start..token.End].Split('.');
                    accepted = !(parts.Length == 2 && parts.Any(part => part.Length == 4)) &&
                        (parts.Length >= 3 || tokens.Skip(i + 1).Any(t => t.Kind is "platform" or "scene")) &&
                        GameTailIsKnown(raw, tokens, i);
                    if (accepted && parts[0].Length == 4) start += parts[0].Length + 1;
                }
                if (token.Kind == "language")
                    accepted &= (tokens.Any(t => t.Anchor || t.Kind is "scene" or "naked")) &&
                        (token.Value.Trim(' ', '.', '_', '-') == token.Value.Trim(' ', '.', '_', '-').ToUpperInvariant() ||
                        RxContextHardLanguage.IsMatch(token.Value.Trim(' ', '.', '_', '-')) ||
                         token.Value.Trim(' ', '.', '_', '-').Equals("anglais", StringComparison.OrdinalIgnoreCase));
                if (token.Kind == "scene") accepted = raw[token.Start] == '-' ||
                    (raw[start] == '[' && raw.IndexOf(']', token.End) >= 0 && tokens.Skip(i + 1).Any(t => t.Kind == "metadata")) ||
                    (accepted && (raw[token.Start] == '[' || boundary < raw.Length || tokens.Skip(i + 1).Any(t => t.Kind == "metadata")));
                if (!accepted) continue;
                var open = Math.Max(raw.LastIndexOf('(', start), raw.LastIndexOf('[', start));
                var close = Math.Max(raw.LastIndexOf(')', start), raw.LastIndexOf(']', start));
                var inBlock = open >= 0 && open > close;
                if (inBlock && token.Kind is "metadata" or "platform" or "language")
                {
                    // Do not leave half a bracketed producer tag or DLC count in TitleClean.
                    if (start > open && !TokenGap(raw[(open + 1)..start])) continue;
                    start = open;
                }
                if (token.Kind == "metadata")
                {
                    var number = Regex.Match(token.Value, @"^[._-]?\d+(?=[._-](?i:bonus|ost|dlc))");
                    if (number.Success && !inBlock) start += number.Length;
                }
                boundary = Math.Min(boundary, start);
            }
            return boundary;
        }

        private static bool GameTailIsKnown(string raw, List<SuffixToken> tokens, int first)
        {
            var signature = RxGameReleaseGroup.Match(raw);
            var end = signature.Success ? signature.Index : raw.Length;
            var cursor = tokens[first].Start;
            for (var i = first; i < tokens.Count && tokens[i].End <= end; i++)
            {
                if (!TokenGap(raw[cursor..tokens[i].Start])) return false;
                cursor = tokens[i].End;
            }
            return cursor <= end && TokenGap(raw[cursor..end]);
        }

        public static TechnicalSuffix Analyze(string raw, string original, UnifiedCategory category)
        {
            var game = category == UnifiedCategory.JeuWindows;
            var enriched = SupportsGluedVideoTokens(category) && MayContainEnrichedMarker(raw);
            var tokens = ReadSuffixTokens(raw, game, category: category, enriched: enriched);
            var terminalScene = game ? RxGameTerminalScene.Match(raw) : Match.Empty;
            var boundary = game ? FindGameMetadataStart(raw, tokens, terminalScene) : FindVideoTechnicalStart(raw, tokens, category);
            if (terminalScene.Success) boundary = Math.Min(boundary, terminalScene.Index);
            var suffix = tokens.Where(t => t.Start >= boundary).ToList();
            var source = suffix.FirstOrDefault(t => t.Kind == "source")?.Normalized ?? ProjectVideoSource(raw, suffix);
            // Retain the existing codec priority, including the MPEG2/AC3 combination.
            var codecs = suffix.Where(t => t.Kind == "codec").Select(t => t.Normalized).ToHashSet();
            var codec = codecs.Contains("MPEG2") && codecs.Contains("AC3") ? "MPEG2/AC3" :
                Codecs.Select(c => c.value).FirstOrDefault(codecs.Contains);
            var resolution = suffix.FirstOrDefault(t => t.Kind == "resolution") ??
                suffix.FirstOrDefault(t => t.NumericVideoResolution);
            if (codec is null or "AC3")
            {
                var legacyCodec = suffix.FirstOrDefault(t => t.LegacyCodec)?.Normalized;
                if (legacyCodec is null && resolution is not null)
                {
                    var vc1 = Vc1InSuffix.Match(raw, resolution.End);
                    var previous = vc1.Success ? suffix.LastOrDefault(t => t.End <= vc1.Index) : null;
                    if (previous is not null && TokenGap(raw[previous.End..vc1.Index]) &&
                        (source is not null || HasConnectedFullDisc(raw, suffix, resolution.End, vc1.Index)))
                        legacyCodec = "VC-1";
                }
                codec = legacyCodec ?? suffix.FirstOrDefault(t => t.Kind == "codec-hint" &&
                    HasConnectedVideoAnchor(raw, suffix, t, allowResolution: true))?.Normalized ?? codec;
            }
            var gameResolution = game ? RxRes.Match(raw) : Match.Empty;
            var videoResolution = ResolveVideoResolution(raw, suffix, resolution, source, codec);
            int? episodeLanguageStart = null;
            if (category is UnifiedCategory.Serie or UnifiedCategory.Anime or UnifiedCategory.Emission &&
                source is not null && codec is not (null or "AC3"))
            {
                var format = tokens.FindIndex(t => t.Start >= boundary);
                if (format >= 0)
                {
                    if (tokens[format].Kind == "language")
                        episodeLanguageStart = tokens[format].Start;
                    var next = tokens[format].Start;
                    for (var i = format - 1; episodeLanguageStart is null && i >= 0; i--)
                    {
                        var token = tokens[i];
                        if (next < token.End || !VideoTokenGap(raw.AsSpan(token.End, next - token.End))) break;
                        if (token.Kind == "language")
                            episodeLanguageStart = token.Start;
                        else if (token.Kind is not ("flag" or "service" or "extra" or "web-service" or "revision"))
                            break;
                        next = token.Start;
                    }
                }
            }

            var groupInput = original;
            var alternate = SupportsGluedVideoTokens(category) &&
                source is not null && videoResolution is not null && codec is not (null or "AC3") &&
                original.EndsWith(')')
                ? AlternateVideoTitle.Match(original) : Match.Empty;
            if (alternate.Success && IsMetadataWords(alternate.Groups["title"].Value))
                alternate = Match.Empty;
            if (alternate.Success) groupInput = original[..alternate.Index];
            var group = terminalScene.Success ? terminalScene.Groups["group"].Value :
                ExtractSequenceGroup(groupInput, category, boundary < raw.Length,
                    !SupportsGluedVideoTokens(category) ? false : SharesMarkerGate(raw, groupInput) ? enriched : null);
            return new(boundary, codec == "VC-1" || suffix.Any(t => t.RichVideo),
                gameResolution.Success ? NormalizeResolution(gameResolution.Value) : videoResolution, source, codec,
                group, episodeLanguageStart, alternate.Success && group is not null ? alternate.Groups["title"].Value : null);
        }

        // A labelled release group before the parentheses is required below.
        // Title parentheses, dates, editions and bare distribution labels do not qualify.
        private static readonly Regex AlternateVideoTitle = new(
            @"\s+\((?<title>\p{L}[\p{L}'’ -]*\s[\p{L}'’ -]+)\)$", RegexOptions.Compiled);

        private static string? ResolveVideoResolution(string raw, List<SuffixToken> suffix,
            SuffixToken? explicitResolution, string? source, string? codec)
        {
            if (explicitResolution is not null)
            {
                var value = NormalizeResolution(explicitResolution.Value);
                var conflicting = suffix.Any(t => (t.Kind == "resolution" || t.NumericVideoResolution) &&
                    NormalizeResolution(t.Value) != value && HasConnectedVideoAnchor(raw, suffix, t));
                return conflicting ? null : value;
            }
            // An announced light encode only supplies dimensions inside a
            // corroborated source/codec chain. A standalone HDLight is a flag.
            if (source is null || codec is null) return null;
            var light = suffix.Where(t => t.Kind == "light" && HasConnectedVideoAnchor(raw, suffix, t))
                .Select(t => NormalizeResolution(t.Value[..^5].TrimEnd(' ', '.', '_', '-')))
                .Distinct().ToArray();
            return light.Length == 1 ? light[0] : null;
        }

        private static bool HasConnectedVideoAnchor(string raw, List<SuffixToken> suffix, SuffixToken light, bool allowResolution = false)
        {
            var index = suffix.IndexOf(light);
            return Connected(-1) || Connected(1);

            bool Connected(int direction)
            {
                var previous = light;
                for (var i = index + direction; i >= 0 && i < suffix.Count; i += direction)
                {
                    var next = suffix[i];
                    var start = direction < 0 ? next.End : previous.End;
                    var end = direction < 0 ? previous.Start : next.Start;
                    if (end < start || !TokenGap(raw[start..end])) return false;
                    if (next.Kind is "source" or "codec" || IsWebSource(next) ||
                        allowResolution && next.Kind == "resolution") return true;
                    previous = next;
                }
                return false;
            }
        }

        private static bool HasConnectedFullDisc(string raw, List<SuffixToken> suffix, int resolutionEnd, int codecStart)
        {
            var end = resolutionEnd;
            var fullDisc = false;
            foreach (var token in suffix)
            {
                if (token.Start < resolutionEnd) continue;
                if (token.End > codecStart) break;
                if (!TokenGap(raw[end..token.Start])) return false;
                fullDisc |= token.Kind == "disc-bridge";
                end = token.End;
            }
            return fullDisc && TokenGap(raw[end..codecStart]);
        }

        private static string? ProjectVideoSource(string raw, List<SuffixToken> suffix)
        {
            for (var i = 0; i < suffix.Count; i++)
            {
                var token = suffix[i];
                if (!token.SourceHint && token is not { Kind: "distribution", Normalized: "BluRay" } &&
                    token is not { Kind: "bridge", Normalized: "WEB" }) continue;
                if (HasNearbyAnchor(-1)) return token.Normalized;
                if (!HasNearbyAnchor(1)) continue;
                if (token.Normalized != "WEB") return token.Normalized;

                // A leading WEB could be a title word. Require independent
                // release metadata before it as well as a connected format after it.
                var year = FindYearCandidates(raw[..token.Start]).LastOrDefault();
                if (year is not null && IsMetadataWords(Regex.Replace(raw[(year.Index + year.Length)..token.Start],
                        @"(?:^|\s)AD(?=\s|$)", " ")))
                    return token.Normalized;

                var prefix = raw[..token.Start];
                var structure = RxSeasonEpisode.Matches(prefix).LastOrDefault() ??
                    RxSeasonOnly.Matches(prefix).LastOrDefault();
                if (structure is not null && ReadSuffixTokens(raw[(structure.Index + structure.Length)..token.Start], false)
                    .Any(t => t.Kind == "language"))
                    return token.Normalized;

                bool HasNearbyAnchor(int direction)
                {
                    var previous = token;
                    for (var j = i + direction; j >= 0 && j < suffix.Count; j += direction)
                    {
                        var next = suffix[j];
                        var start = direction < 0 ? next.End : previous.End;
                        var end = direction < 0 ? previous.Start : next.Start;
                        if (end < start || !VideoTokenGap(raw.AsSpan(start, end - start)) &&
                            !QualifiedVideoGap(raw.AsSpan(start, end - start))) break;
                        if ((next.Anchor && next.Normalized is not ("WEB" or "HDRip")) &&
                            !next.Value.Equals("PROPER", StringComparison.OrdinalIgnoreCase)) return true;
                        previous = next;
                    }
                    return false;
                }
            }
            return null;
        }

        // A dot and a space have the same meaning for the word prefilter
        // and its compound separator. Other normalizations are tested anew.
        private static bool SharesMarkerGate(string normalized, string original)
        {
            if (normalized.Length != original.Length) return false;
            for (var i = 0; i < original.Length; i++)
            {
                if (original[i] != normalized[i] && (original[i] != '.' || normalized[i] != ' '))
                    return false;
            }
            return true;
        }

        private static string? ExtractSequenceGroup(string raw, UnifiedCategory category, bool hasSuffix, bool? enriched)
        {
            if (!raw.AsSpan().ContainsAny('-', '_')) return null;
            // Search after technical context, rather than blindly taking the last hyphen
            // of a compound group or a natural title such as Half-Life.
            var originalTokens = ReadSuffixTokens(raw, category == UnifiedCategory.JeuWindows, forGroup: true, category: category, enriched: enriched);
            foreach (Match dash in Regex.Matches(raw, "[-_]"))
            {
                if (originalTokens.Any(t => t.Start < dash.Index && t.End > dash.Index)) continue;
                var group = raw[(dash.Index + 1)..].Trim();
                if (group.Length is < 2 or > 30 || !Regex.IsMatch(group, @"^[A-Za-z0-9_]+(?:[.\-][A-Za-z0-9_]+){0,4}$")) continue;
                var previous = originalTokens.LastOrDefault(t => t.End <= dash.Index);
                var gap = previous is null ? "" : raw[previous.End..dash.Index];
                var anchored = false;
                if (previous is not null)
                {
                    for (var i = originalTokens.IndexOf(previous); i >= 0; i--)
                    {
                        if (originalTokens[i].Anchor) { anchored = true; break; }
                        if (i == 0 || !TokenGap(raw[originalTokens[i - 1].End..originalTokens[i].Start])) break;
                    }
                }
                // Unknown words do not establish a separator inside free text. A spaced
                // dash after suffix evidence is an explicit terminal signature delimiter.
                var compact = gap.TrimStart(' ', '.', '_', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9').TrimEnd(' ', '.', '_');
                var technicalGap = compact.Length > 0 && ReadSuffixTokens(compact, category == UnifiedCategory.JeuWindows)
                    .Any(t => t.Start == 0 && t.End == compact.Length && t.Anchor);
                var adjacent = previous is not null && previous.Start > 0 && (hasSuffix || anchored) &&
                    (TokenGap(gap) || technicalGap ||
                        (dash.Index > 0 && char.IsWhiteSpace(raw[dash.Index - 1]) &&
                         dash.Index + 1 < raw.Length && char.IsWhiteSpace(raw[dash.Index + 1]) &&
                         Regex.IsMatch(gap, @"^[._ ]+[A-Za-z]+[._ ]*$")));
                if (dash.Value == "_" && (char.IsDigit(group[0]) || previous?.End != dash.Index)) continue;
                // A separator must follow suffix evidence, not an arbitrary earlier token
                // in the work name or an alternate title. Known terminal scene names also
                // support releases whose distribution label is not in the vocabulary.
                var scene = category == UnifiedCategory.JeuWindows && RxGameScene.IsMatch("-" + group);
                var qualifiesPrevious = previous is not null && (previous.Anchor ||
                    previous.Kind is "metadata" or "language" or "flag" or "scene" or "edition" or "distribution" ||
                    anchored && previous.Kind is "extra" or "source-hint" or "codec-hint" or "revision");
                if ((!adjacent || !qualifiesPrevious) && !scene)
                    continue;
                if (category == UnifiedCategory.JeuWindows && ReadSuffixTokens(group, true)
                    .Any(t => t.Kind is "version" or "build" || (t.Kind == "platform" && t.End < group.Length))) continue;
                var withoutExtension = Regex.Replace(group, @"(?i)(?:\.(?:mkv|mp4|avi))+$", "");
                if (SupportsGluedVideoTokens(category))
                {
                    var dot = withoutExtension.LastIndexOf('.');
                    if (dot > 0 && VideoMarkers.TryGetValue(withoutExtension[(dot + 1)..], out var extension) &&
                        extension.Kind == "extension")
                        withoutExtension = withoutExtension[..dot];
                }
                if (category != UnifiedCategory.JeuWindows)
                {
                    if (ReadSuffixTokens(withoutExtension, false).Any(t => t.Anchor)) continue;
                    var repeatedFormat = Regex.Match(withoutExtension, @"(?i)^(?<res>\d{3,4}[pi])(?<codec>[xh]26[45])$");
                    if (repeatedFormat.Success && previous?.Kind == "codec" &&
                        previous.Value.Equals(repeatedFormat.Groups["codec"].Value, StringComparison.OrdinalIgnoreCase) &&
                        originalTokens.Any(t => t.End <= previous.Start && (t.Kind == "resolution" || t.NumericVideoResolution) &&
                            t.Value.Equals(repeatedFormat.Groups["res"].Value, StringComparison.OrdinalIgnoreCase))) return null;
                }
                if (hasSuffix || category == UnifiedCategory.JeuWindows)
                    return category == UnifiedCategory.JeuWindows ? group : withoutExtension;
            }
            return null;
        }
    }
}
