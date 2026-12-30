using System.Globalization;
using System.Text.RegularExpressions;

namespace Feedarr.Api.Services.Matching;

internal static class GameTitleComparison
{
    private static readonly string[] Romans =
        ["i", "ii", "iii", "iv", "v", "vi", "vii", "viii", "ix", "x", "xi", "xii", "xiii", "xiv", "xv", "xvi", "xvii", "xviii", "xix", "xx"];

    // Require canonical groups of three and a nonzero leading group.
    private static readonly Regex GroupedInteger = new(@"(?<![\p{L}\d.,])([1-9]\d{0,2})(?:,\d{3})+(?![\p{L}\d]|[.,]\d)");
    private static readonly Regex NumericOperator = new(@"\d+(?:(?<operator>\s*[/,:;+*=×÷]\s*|\.)(?=\d))?");
    private static readonly Regex PairedInstallments = new(
        @"^(?<series>[a-z]+(?: [a-z]+)+) (?<first>[ivx]+)\s*/\s*\k<first>-(?<part>[1-9]\d*)(?<suffix>(?: [a-z]+)*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string Ungroup(string title) => GroupedInteger.Replace(title, match => match.Value.Replace(",", ""));
    private static (int Position, string Operator)[] Operators(string title) => NumericOperator.Matches(Ungroup(title))
        .Select((match, index) => (Position: index, Operator: match.Groups["operator"].Value.Trim()))
        .Where(token => token.Operator.Length > 0).ToArray();

    internal static bool NumericPunctuationAgrees(string left, string right) =>
        Operators(left).SequenceEqual(Operators(right));

    internal static bool Equivalent(string left, string right)
    {
        if (!NumericPunctuationAgrees(left, right)) return false;
        left = Ungroup(left);
        right = Ungroup(right);
        var strict = TitleNormalizer.NormalizeTitleStrict(left);
        if (strict.Length == 0) return false;
        if (strict == TitleNormalizer.NormalizeTitleStrict(right)) return true;

        var a = TitleNormalizer.NormalizeApostropheOmissions(left);
        var b = TitleNormalizer.NormalizeApostropheOmissions(right);
        if (a == b) return true;
        // Only compare a Roman numeral with its Arabic spelling in a terminal installment position.
        var aEnd = a.LastIndexOf(' ');
        var bEnd = b.LastIndexOf(' ');
        if (aEnd <= 0 || aEnd != bEnd || !a.AsSpan(0, aEnd).SequenceEqual(b.AsSpan(0, bEnd))) return false;
        var aNumber = Array.IndexOf(Romans, a[(aEnd + 1)..]) + 1;
        var bNumber = Array.IndexOf(Romans, b[(bEnd + 1)..]) + 1;
        return aNumber > 0 && b[(bEnd + 1)..] == aNumber.ToString(CultureInfo.InvariantCulture) ||
            bNumber > 0 && a[(aEnd + 1)..] == bNumber.ToString(CultureInfo.InvariantCulture);
    }

    internal static bool AbbreviatedBundle(string query, ProviderSearchCandidate row, OfficialProviderTitle official)
    {
        if (row.Game is not { Kind: "Bundle" } || official.Kind != ProviderTitleKind.ResponseTitle) return false;
        var match = PairedInstallments.Match(row.Title.Trim());
        if (!match.Success) return false;
        var series = match.Groups["series"].Value.ToLowerInvariant();
        var numeral = match.Groups["first"].Value.ToLowerInvariant();
        if (!Romans.Contains(numeral)) return false;
        var first = string.Concat(series.Split(' ').Select(word => word[0])) + numeral;
        var second = first + " " + match.Groups["part"].Value;
        var suffix = match.Groups["suffix"].Value.ToLowerInvariant();
        if (TitleNormalizer.NormalizeTitleStrict(query) != $"{series} {first} {second}{suffix}" ||
            Operators(query).Length != 0) return false;
        // The initials are derived from the primary series name. Both
        // abbreviations still need separate aliases owned by this bundle.
        var aliases = OfficialCompoundTitle.Verified(row).Where(title => title.Kind == ProviderTitleKind.Alternative)
            .Select(title => TitleNormalizer.NormalizeTitleStrict(title.Title)).ToHashSet(StringComparer.Ordinal);
        return aliases.Contains(first) && aliases.Contains(second);
    }
}
