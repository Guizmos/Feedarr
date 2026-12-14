using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Services.Matching;

internal static class MovieTitleCandidates
{
    // Same small evidence window as television; search collection remains unchanged.
    internal const int MaximumIdentities = 6;

    private static readonly Regex ReleaseAliasSuffix = new(
        @"\s+\((?<title>[^()\r\n]{1,200})\)(?:[. _-]+(?:MULTI|FRENCH|VFF|VFI|VFQ|VOSTFR))*\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static string? ReleaseAlias(TitleInterpretation title, UnifiedCategory category)
    {
        var parsed = title.Read(category).Parsed;
        if (string.IsNullOrEmpty(parsed.TitleClean) || parsed.Edition is not null || parsed.Season is not null)
            return null;
        var match = ReleaseAliasSuffix.Match(title.Raw);
        if (!match.Success) return null;
        // A trailer after the technical suffix can corroborate an identity without becoming a query.
        var prefix = new TitleInterpretation(title.Raw[..match.Index]).Read(category).Parsed;
        if (prefix.ReleaseGroup is null || prefix.Resolution is null || prefix.Codec is null ||
            prefix.TitleClean != parsed.TitleClean || prefix.Year != parsed.Year)
            return null;
        var fragment = TitleNormalizer.NormalizeTitleStrict(match.Groups["title"].Value);
        return fragment.Contains(' ') && fragment.Any(char.IsLetter) &&
            fragment != TitleNormalizer.NormalizeTitleStrict(parsed.TitleClean) ? fragment : null;
    }

    internal static Task<ProviderSearchCandidate[]> EnrichAsync(
        CandidateRankingContext context, ProviderSearchCandidate[] candidates,
        Func<string, CancellationToken, Task<JsonElement?>> get, CancellationToken ct) =>
        EnrichAsync(candidates, EvidenceIdentities(context, candidates), get, ct);

    internal static async Task<ProviderSearchCandidate[]> EnrichAsync(
        ProviderSearchCandidate[] candidates, SearchIdentity[] identities,
        Func<string, CancellationToken, Task<JsonElement?>> get, CancellationToken ct)
    {
        if (identities.Length == 0) return candidates;
        var titles = new Dictionary<SearchIdentity, OfficialProviderTitle[]>();
        foreach (var identity in identities)
        {
            ct.ThrowIfCancellationRequested();
            var response = await get(identity.Id, ct).ConfigureAwait(false);
            if (response is not { ValueKind: JsonValueKind.Object } value ||
                TelevisionCandidates.Number(value, "id")?.ToString(CultureInfo.InvariantCulture) != identity.Id ||
                !value.TryGetProperty("titles", out var aliases) || aliases.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("movie_title_evidence_invalid");
            var verified = new List<OfficialProviderTitle>();
            foreach (var alias in aliases.EnumerateArray())
            {
                if (TelevisionCandidates.Text(alias, "title") is not { Length: > 0 and <= 512 } title || string.IsNullOrWhiteSpace(title))
                    throw new InvalidDataException("movie_title_evidence_invalid");
                verified.Add(new(title, identity, ProviderTitleKind.Alternative, ProviderTitleSource.AlternativeTitlesEndpoint));
            }
            titles.Add(identity, verified.Distinct().ToArray());
        }
        // Keep all identities and every conflicting/missing metadata row. Only add scoped evidence.
        return candidates.Select(c => titles.TryGetValue(c.Identity, out var aliases)
            ? c with { OfficialTitles = (c.OfficialTitles ?? Array.Empty<OfficialProviderTitle>()).Concat(aliases).Distinct().ToArray() }
            : c).ToArray();
    }
    internal static SearchIdentity[] EvidenceIdentities(CandidateRankingContext context, ProviderSearchCandidate[] candidates,
        CandidateRankingResult? ranking = null)
    {
        if (context.ExpectedMediaType != SearchMediaType.Movie || context.IsLocked || context.HasManualCorrection ||
            context.EstablishedIdentity is not null || (ranking ?? SearchCandidateRanker.Rank(context, candidates)).Decision == CandidateDecision.Accept)
            return Array.Empty<SearchIdentity>();
        var identities = candidates.Where(c => SearchCandidateRanker.CanGainMovieTitleEvidence(context, c))
            .Select(c => c.Identity).Distinct().ToArray();
        return identities.Length <= MaximumIdentities ? identities : Array.Empty<SearchIdentity>();
    }

}
