namespace Feedarr.Api.Services.Matching;

// An unknown edition can block an exact identity even when it cannot itself
// pass the ranker's edition requirement.
internal static class GameRivalScope
{
    internal static bool MatchesEdition(GameEvidence? proof, string? requested, int? requestedYear, int? candidateYear) =>
        requested == GameCandidateAdapter.CandidateEdition(proof, requested) ||
        requested is null && proof?.Edition is "remake" or "remaster" &&
        requestedYear.HasValue && candidateYear == requestedYear;

    internal static bool Supports(CandidateRankingContext context, ProviderSearchCandidate row) =>
        row.Game is { Pc: true } proof && proof.Identity == row.Identity &&
        (context.GameEdition is null ? !Incompatible(context, row) :
            GameCandidateAdapter.CandidateEdition(proof, context.GameEdition) == context.GameEdition);

    internal static bool Incompatible(CandidateRankingContext context, ProviderSearchCandidate row)
    {
        if (row.Identity.MediaType != SearchMediaType.Game || row.Game is not { } proof || proof.Identity != row.Identity)
            return false;
        if (proof.Pc == false) return true;
        return GameCandidateAdapter.CandidateEdition(proof, context.GameEdition) is not null &&
            !MatchesEdition(proof, context.GameEdition, context.ConfirmedYear, row.Year) &&
            !context.Queries.Any(query => MatchesEdition(proof, context.GameEdition, context.ConfirmedYear ?? query.Year, row.Year));
    }
}
