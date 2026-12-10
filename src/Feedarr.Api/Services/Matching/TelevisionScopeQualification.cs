namespace Feedarr.Api.Services.Matching;

// Scoped proof consumed only by the offline family policy. The legacy ranker
// and M3 retain their current eligibility checks.
internal static class TelevisionScopeQualification
{
    internal static EvidenceState Qualify(SearchIdentity identity, TelevisionEvidence? tv,
        int? season, int? episode, bool forEpisode)
    {
        if (tv is null) return EvidenceState.Absent;
        var exists = forEpisode ? tv.EpisodeExists : tv.SeasonExists;
        if (exists == false) return EvidenceState.Contradictory;
        // Only a positive owner-bound ID can substitute for an absent flag.
        // Entries for other catalogues cannot prove this row's scope.
        var direct = tv.EpisodeIdentity is { } primary ? new[] { primary } : Array.Empty<ProviderEpisodeIdentity>();
        var episodes = direct.Concat(tv.EpisodeIdentities ?? []).Where(p => p.Series == identity && p.Id > 0).Distinct().ToArray();
        if (episodes.Any(e => season.HasValue && e.Season != season || episode.HasValue && e.Number != episode) ||
            episodes.Select(e => e.Id).Distinct().Skip(1).Any())
            return EvidenceState.Contradictory;
        if (exists == true) return EvidenceState.Concordant;
        if (episodes.Length == 0) return EvidenceState.Absent;
        return season.HasValue && episode.HasValue ? EvidenceState.Concordant : EvidenceState.NotEvaluable;
    }
}
