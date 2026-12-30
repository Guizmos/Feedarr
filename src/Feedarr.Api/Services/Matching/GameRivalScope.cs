namespace Feedarr.Api.Services.Matching;

// An unknown edition can block an exact identity even when it cannot itself
// pass the ranker's edition requirement.
internal static class GameRivalScope
{
    internal static bool IsCommercialEditionOf(GameEvidence? edition, GameEvidence? parent) =>
        edition is { Pc: true, VersionParent.Provider: "igdb", Kind: "Main Game" or "Bundle",
            Edition: "deluxe" or "ultimate" or "goty" or "gold" or "complete" or "definitive" } &&
        parent is { Pc: true, Kind: "Main Game", Edition: null, VersionParent: null } &&
        edition.VersionParent == parent.Identity;

    internal static bool MatchesEdition(GameEvidence? proof, string? requested, int? requestedYear, int? candidateYear) =>
        (requested is null || proof?.Kind != "Update") &&
        (requested == GameCandidateAdapter.CandidateEdition(proof, requested) ||
         requested is null && proof?.Edition is "remake" or "remaster" &&
         requestedYear.HasValue && candidateYear == requestedYear);

    internal static bool Supports(CandidateRankingContext context, ProviderSearchCandidate row) =>
        row.Game is { Pc: true } proof && proof.Identity == row.Identity &&
        (context.GameEdition is null ? !Incompatible(context, row) :
            MatchesEdition(proof, context.GameEdition, null, row.Year));

    internal static int? YearForComparison(CandidateRankingContext context, ProviderSearchCandidate row, int? requested)
    {
        // A release can carry the original work year alongside a verified
        // commercial edition. Keep the edition's own date in the catalogue.
        if (context.ConfirmedYear is null && requested is not null && context.GameEdition is not null &&
            row.Game is { CommercialOriginalYear: { } original } && requested == original && Supports(context, row))
            return original;
        return row.Year;
    }

    internal static bool Incompatible(CandidateRankingContext context, ProviderSearchCandidate row)
    {
        if (row.Identity.MediaType != SearchMediaType.Game || row.Game is not { } proof || proof.Identity != row.Identity)
            return false;
        if (proof.Pc == false || proof.Kind == "Mod" && context.GameEdition != "mod") return true;
        if (context.GameEdition is not null && proof.Kind == "Update") return true;
        if (context.GameEdition is "remake" or "remaster" && proof.Edition is null &&
            proof is { Kind: "Main Game", VersionParent: null })
            return true;
        return GameCandidateAdapter.CandidateEdition(proof, context.GameEdition) is not null &&
            !MatchesEdition(proof, context.GameEdition, context.ConfirmedYear, row.Year) &&
            !context.Queries.Any(query => MatchesEdition(proof, context.GameEdition, context.ConfirmedYear ?? query.Year, row.Year));
    }
}
