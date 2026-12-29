using System.Globalization;
using System.Text.Json;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;

namespace Feedarr.Api.Services.Igdb;

public sealed partial class IgdbClient
{
    private const int RelatedIdentityLimit = 8;

    private static bool HasCommercialEdition(CandidateRankingContext? context) =>
        context?.GameEdition is "deluxe" or "ultimate" or "complete" or "definitive" or "gold" or "goty";

    // An unavailable scoped window can fall back to the legacy path. A
    // complete scoped window replaces the legacy exact window and can spend
    // one call on related IDs before considering relevance search.
    internal static int ScopedGameCollectionLimit(CandidateRankingContext context) =>
        HasCommercialEdition(context) ? 9 : context.GameEdition == "remake" ? 7 : 6;

    private static string[] CommercialNames(string title, string edition)
    {
        var label = edition == "goty" ? "Game of the Year Edition" :
            char.ToUpperInvariant(edition[0]) + edition[1..] + " Edition";
        return [title, $"{title}: {label}", $"{title} {label}"];
    }

    private async Task<JsonElement?> TryReadCommercialWindowAsync(string title, CandidateRankingContext context, CancellationToken ct)
    {
        var names = CommercialNames(CleanQuery(title), context.GameEdition!).SelectMany(ExactNames)
            .Distinct(StringComparer.Ordinal).ToArray();
        try
        {
            return await ReadMatchingCandidatesAsync(title, exact: true, ct, scopedNames: names).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            MatchingAttemptDiagnostics.Current?.Collection("igdb_scoped_edition", "lookup_unavailable");
            return null;
        }
        catch (InvalidDataException error) when (error.Message == "game_provider_unavailable")
        {
            MatchingAttemptDiagnostics.Current?.Collection("igdb_scoped_edition", "lookup_unavailable");
            return null;
        }
    }

    private async Task<(JsonElement Window, GameObservation? Match)> QualifyScopedEditionAsync(string title,
        CandidateRankingContext context, JsonElement window, CancellationToken ct)
    {
        var rows = GameCandidateAdapter.Project("igdb", window, completeIgdbCollection: true);
        if (!rows.Any(row => GameRivalScope.Supports(context, row.Candidate))) return (window, null);

        var observed = rows.Select(row => row.Candidate.Identity).ToHashSet();
        var missing = rows.SelectMany(row => row.Candidate.Game!.RelatedIdentities)
            .Where(id => !observed.Contains(id)).Distinct().ToArray();
        if (missing.Length > RelatedIdentityLimit) return (window, null);
        if (missing.Length != 0)
        {
            if (GetCreds() is not { } credentials) return (window, null);
            JsonElement related;
            try
            {
                var ids = missing.Select(id => int.Parse(id.Id, CultureInfo.InvariantCulture)).Order().ToArray();
                related = await ReadCompleteMatchingWindowAsync(title, credentials, null, ct, relatedIds: ids).ConfigureAwait(false);
            }
            catch (Exception error) when (error is InvalidDataException or HttpRequestException)
            {
                MatchingAttemptDiagnostics.Current?.Collection("igdb_related_ids", "lookup_unavailable");
                return (window, null);
            }
            if (window.GetArrayLength() + related.GetArrayLength() > MatchingPageSize * MatchingMaximumPages)
                return (window, null);
            window = JsonSerializer.SerializeToElement(window.EnumerateArray().Concat(related.EnumerateArray()));
            rows = GameCandidateAdapter.Project("igdb", window, completeIgdbCollection: true);
            observed = rows.Select(row => row.Candidate.Identity).ToHashSet();
        }

        // Do not chase an unbounded graph. Any unresolved edge keeps the
        // exact scope from certifying the decision.
        if (rows.Any(row => row.Candidate.Game!.RelatedIdentities.Any(id => !observed.Contains(id))))
            return (window, null);
        var matches = rows.Where(row => GameRivalScope.Supports(context, row.Candidate)).ToArray();
        if (matches is not [var match] || string.IsNullOrWhiteSpace(match.Image))
            return (window, null);
        var proof = match.Candidate.Game!;
        var query = TitleNormalizer.NormalizeTitleStrict(title);
        bool IsBase(GameObservation row) => TitleNormalizer.NormalizeTitleStrict(row.Details.Title) == query;
        bool HasDirectedEditionEdge(GameObservation row)
        {
            var raw = window.EnumerateArray().Single(record =>
                record.GetProperty("id").GetInt32().ToString(CultureInfo.InvariantCulture) == row.Candidate.Identity.Id);
            bool PointsToMatch(string field) => raw.TryGetProperty(field, out var ids) && ids.ValueKind == JsonValueKind.Array &&
                ids.EnumerateArray().Any(id => id.TryGetInt32(out var n) &&
                    n.ToString(CultureInfo.InvariantCulture) == match.Candidate.Identity.Id);
            return PointsToMatch("remakes") || context.GameEdition != "remake" && PointsToMatch("remasters");
        }

        var parent = rows.SingleOrDefault(row => row.Candidate.Identity == proof.VersionParent);
        var commercialParent = parent is not null && IsBase(parent) &&
            GameRivalScope.IsCommercialEditionOf(proof, parent.Candidate.Game);
        var remakeOwners = proof.Kind is "Remake" or "Remaster"
            ? rows.Where(row => row.Candidate.Game?.Kind == "Main Game" &&
                ExactIdentityPolicy.OfficialExact(title, WithOfficialName(row)) && HasDirectedEditionEdge(row)).ToArray()
            : [];
        if (remakeOwners.Length > 1) return (window, null);

        var isRemake = context.GameEdition == "remake";
        var matchesSpelling = isRemake ? IsBase(match) :
            CommercialNames(title, context.GameEdition!).Skip(1).Any(name =>
                TitleNormalizer.NormalizeTitleStrict(name) == TitleNormalizer.NormalizeTitleStrict(match.Details.Title));
        if (!matchesSpelling || (isRemake ? proof.Kind != "Remake" : !commercialParent && remakeOwners.Length != 1))
            return (window, null);

        // Unknown type/scope or another PC remake stays a rival. A verified
        // parent/owner is retained as relation evidence, not as the edition.
        if (rows.Any(row => row.Candidate.Identity != match.Candidate.Identity &&
            !(commercialParent && row == parent) && !remakeOwners.Contains(row) &&
            !GameRivalScope.Incompatible(context, row.Candidate) &&
            !(isRemake && row.Candidate.Game?.Kind is "Remaster" or "Port" or "Expanded Game")))
            return (window, null);

        int? originalYear = commercialParent && parent!.Candidate.Year is { } original &&
            match.Candidate.Year >= original ? original : null;
        match = match with { Candidate = WithOfficialName(match, title) with
        {
            Game = proof with { VerifiedRelations = proof.RelatedIdentities, CommercialOriginalYear = originalYear }
        } };
        return (window, match);
    }
}
