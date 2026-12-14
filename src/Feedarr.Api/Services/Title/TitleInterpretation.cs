using System.Text.RegularExpressions;
using Feedarr.Api.Models;

namespace Feedarr.Api.Services.Titles;

// One per raw title and matching attempt. Categories can intentionally select
// different parsing policies; the cached projections are read-only to consumers.
internal sealed class TitleInterpretation(string? raw)
{
    private readonly Dictionary<UnifiedCategory, TitleReading> _readings = new();
    public string Raw { get; } = raw ?? "";

    public TitleReading Read(UnifiedCategory category)
    {
        if (!_readings.TryGetValue(category, out var reading))
        {
            reading = new TitleParser().ReadTitle(Raw, category);
            _readings.Add(category, reading);
        }
        return reading;
    }

    // V2 checks whether the projected year is written with any of its
    // legacy delimiters. This hint does not certify temporal role or scope.
    internal bool HasLegacyYearDelimiter(int year)
        => Regex.IsMatch(Raw, @"[\[(]\s*" + year + @"\s*[\])]");

    public static TitleInterpretation For(string? raw, TitleInterpretation? existing)
        => existing is not null && string.Equals(existing.Raw, raw ?? "", StringComparison.Ordinal)
            ? existing : new(raw);
}

internal sealed record TitleSegment(string Kind, string Value, int Start, int Length);

internal sealed class TitleReading(string raw, ParsedTitle parsed, Func<IReadOnlyList<TemporalOccurrence>> qualify)
{
    private readonly Lazy<IReadOnlyList<TemporalOccurrence>> _temporal = new(qualify);
    private IReadOnlyList<TitleSegment>? _segments;

    public ParsedTitle Parsed { get; } = parsed;
    public IReadOnlyList<TemporalOccurrence> Temporal => _temporal.Value;
    public IReadOnlyList<TitleSegment> Segments => _segments ??= AlignSegments(raw, Parsed);

    private static IReadOnlyList<TitleSegment> AlignSegments(string raw, ParsedTitle parsed)
    {
        // Only project spans that can be aligned to a contiguous occurrence.
        // The parsed values are still available when a normalization removed
        // intervening words or an equivalent segment appears more than once.
        var segments = new List<TitleSegment>();
        Add("title", parsed.TitleClean);
        Add("edition", parsed.Edition);
        Add("alternate_title", parsed.AlternateTitle);
        Add("episode_subject", parsed.EpisodeSubject);
        return segments.AsReadOnly();

        void Add(string kind, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var words = Regex.Matches(value, @"[\p{L}\p{N}]+");
            if (words.Count == 0) return;
            var pattern = @"(?<![\p{L}\p{N}])" +
                string.Join(@"[^\p{L}\p{N}]+", words.Select(w => Regex.Escape(w.Value))) + @"(?![\p{L}\p{N}])";
            var matches = Regex.Matches(raw, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (matches.Count == 1) segments.Add(new(kind, value, matches[0].Index, matches[0].Length));
        }
    }
}
