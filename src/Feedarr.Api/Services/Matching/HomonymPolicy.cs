using System.Globalization;
using Feedarr.Api.Services.Titles;
using Feedarr.Api.Services.Posters;

namespace Feedarr.Api.Services.Matching;

internal enum HomonymOutcome { Discriminated, Favoured, Collision, AllExcluded }
internal enum HomonymStanding { Discriminated, Favoured, Plausible, Excluded }
internal enum HomonymProof { VerifiedReleaseIdentity, IndependentPremiere, QualifiedWorkYear, VerifiedReleaseAlias, OwnedTitle, SpecializedScope, Lexical }

internal sealed record HomonymIdentity(SearchIdentity Identity, HomonymStanding Standing, IReadOnlyList<HomonymProof> Proofs, string Reason);
internal sealed record HomonymResolution(HomonymOutcome Outcome, SearchIdentity? Preferred, IReadOnlyList<HomonymIdentity> Identities);
internal sealed record HomonymRival(SearchIdentity Identity, IReadOnlyList<ProviderSearchCandidate> Rows,
    bool OwnsTitle, bool Admissible, bool ExcludedByWorkYear = false);

// An evidence comparison between canonical rivals. Proof order can explain a
// preference, but only a positive exclusion for every rival resolves a collision.
internal static class HomonymPolicy
{
    internal static HomonymResolution? Compare(CandidateRankingContext context, IReadOnlyList<TemporalOccurrence> temporal,
        int? workYear, IReadOnlyList<HomonymRival> rivals, IReadOnlyList<ExactPremiereEvidence> premieres,
        IReadOnlyList<MovieHistoryObservation>? movieHistories = null, string? releaseAlias = null)
    {
        if (rivals.Count < 2) return null;
        var targetYear = workYear ?? SingleHypothesis(temporal);
        var compareAliases = context.ExpectedMediaType == SearchMediaType.Movie && workYear.HasValue && releaseAlias is not null &&
            rivals.All(r => r.ExcludedByWorkYear || r.Rows.All(row => row.Year == workYear) &&
                movieHistories?.Any(h => h.Identity == r.Identity && h.TitlesChecked) == true);
        var profiles = rivals.Select(r => Profile(context, r, workYear, targetYear, premieres, movieHistories,
            compareAliases || context.ExpectedMediaType == SearchMediaType.Series ? releaseAlias : null)).ToArray();
        var poolIdentities = profiles.Select(p => SearchCandidateRanker.Key(p.Rival.Identity)).ToHashSet();
        var hasUncollectedGameRelation = profiles.Any(p => p.Rival.Rows.Any(r => r.Game?.Identity == r.Identity &&
            r.Game.RelatedIdentities.Any(i => !r.Game.RelationWasRead(i) && !poolIdentities.Contains(SearchCandidateRanker.Key(i)))));
        var sharedIdentityClaim = profiles.SelectMany(p => p.Rival.Rows
                .SelectMany(r => r.KnownExternalIdentities ?? []).Append(p.Rival.Identity)
                .Select(SearchCandidateRanker.Key).Distinct())
            .GroupBy(i => i).Any(g => g.Skip(1).Any());
        var aliasOwners = profiles.Where(p => compareAliases && p.Proofs.Contains(HomonymProof.VerifiedReleaseAlias)).ToArray();
        // An original-year or identity proof cannot select a rival that contradicts
        // a covered title suffix found on another identity.
        var resolved = profiles.Where(p => !sharedIdentityClaim && p.Rival.Admissible &&
                (aliasOwners.Length == 0 || aliasOwners.Contains(p)) && profiles.Where(q => q != p)
                .All(q => Exclusion(context, p, q, targetYear, hasUncollectedGameRelation) is not null))
            .ToArray();

        if (resolved is [var winner])
            return new(HomonymOutcome.Discriminated, winner.Rival.Identity, profiles.Select(p =>
                p == winner ? Describe(p, HomonymStanding.Discriminated, "all-other-identities-excluded") :
                    Describe(p, HomonymStanding.Excluded, Exclusion(context, winner, p, targetYear, hasUncollectedGameRelation)!)).ToArray());

        var plausible = profiles.Where(p => !p.Rival.ExcludedByWorkYear).ToArray();
        var best = plausible.Where(p => plausible.All(q => CompareProofs(p, q) >= 0)).ToArray();
        var favoured = !sharedIdentityClaim && best is [var single] ? single : null;
        var outcome = plausible.Length == 0 ? HomonymOutcome.AllExcluded :
            favoured is null ? HomonymOutcome.Collision : HomonymOutcome.Favoured;
        return new(outcome, favoured?.Rival.Identity, profiles.Select(DescribeUnresolved).ToArray());

        HomonymIdentity DescribeUnresolved(RivalProfile profile)
        {
            if (profile == favoured)
                return Describe(profile, HomonymStanding.Favoured,
                    hasUncollectedGameRelation ? "related-game-outside-observed-rivals" : "stronger-proof-with-plausible-rivals");
            var exclusion = profile.Rival.ExcludedByWorkYear ? "qualified-work-year-mismatch" :
                favoured is { Rival.Admissible: true } ? Exclusion(context, favoured, profile, targetYear, hasUncollectedGameRelation) : null;
            return exclusion is not null ? Describe(profile, HomonymStanding.Excluded, exclusion) :
                Describe(profile, HomonymStanding.Plausible, sharedIdentityClaim ? "shared-identity-claim" : "incompatibility-not-established");
        }
    }

    private static int CompareProofs(RivalProfile left, RivalProfile right)
    {
        foreach (var proof in Enum.GetValues<HomonymProof>())
        {
            var order = left.Proofs.Contains(proof).CompareTo(right.Proofs.Contains(proof));
            if (order != 0) return order;
        }
        return 0;
    }

    private sealed record RivalProfile(HomonymRival Rival, int? IndependentYear, int? OriginalMovieYear, MovieHistoryObservation? MovieScope, IReadOnlyList<HomonymProof> Proofs);

    private static RivalProfile Profile(CandidateRankingContext context, HomonymRival rival, int? workYear,
        int? targetYear, IReadOnlyList<ExactPremiereEvidence> premieres, IReadOnlyList<MovieHistoryObservation>? movieHistories, string? releaseAlias)
    {
        var proof = new List<HomonymProof>();
        if (rival.Rows.Any(r => MatchesTrusted(context.TrustedIdentityHint, r) || context.RssEvidence?.Supports(r) == true))
            proof.Add(HomonymProof.VerifiedReleaseIdentity);
        var independent = IndependentYear(rival.Identity, rival.Rows, premieres);
        if (independent.HasValue && independent == targetYear) proof.Add(HomonymProof.IndependentPremiere);
        var originalMovieYear = MovieOriginalYear(rival.Identity, movieHistories);
        if (workYear.HasValue && (originalMovieYear.HasValue ? originalMovieYear == workYear : rival.Rows.Any(r => r.Year == workYear)))
            proof.Add(HomonymProof.QualifiedWorkYear);
        if (releaseAlias is not null && (context.ExpectedMediaType != SearchMediaType.Series || rival.OwnsTitle && rival.Admissible) &&
            rival.Rows.SelectMany(OfficialCompoundTitle.Verified)
                .Any(t => TitleNormalizer.NormalizeTitleStrict(t.Title) == releaseAlias))
            proof.Add(HomonymProof.VerifiedReleaseAlias);
        if (rival.OwnsTitle) proof.Add(HomonymProof.OwnedTitle);
        if (rival.Rows.Any(r => HasSpecializedScope(context, r))) proof.Add(HomonymProof.SpecializedScope);
        proof.Add(HomonymProof.Lexical);
        return new(rival, independent, originalMovieYear, movieHistories?.FirstOrDefault(h => h.Identity == rival.Identity), proof.AsReadOnly());
    }

    internal static int? MovieOriginalYear(SearchIdentity identity, IReadOnlyList<MovieHistoryObservation>? histories)
    {
        if (histories is null || identity is not { Provider: "tmdb", MediaType: SearchMediaType.Movie }) return null;
        var years = histories.Where(h => h.Identity == identity && h.OriginalYear.HasValue)
            .Select(h => h.OriginalYear).Distinct().ToArray();
        return years is [>= 1801 and <= 2099] ? years[0] : null;
    }

    private static bool MatchesTrusted(SearchIdentity? hint, ProviderSearchCandidate row) =>
        hint is not null && (SearchCandidateRanker.Key(hint) == SearchCandidateRanker.Key(row.Identity) ||
            SearchCandidateRanker.VerifiedTelevisionLink(row, ScopedTelevision(row)) is { } verified &&
            SearchCandidateRanker.Key(verified) == SearchCandidateRanker.Key(hint));

    internal static int? IndependentYear(SearchIdentity identity, IReadOnlyList<ProviderSearchCandidate> rows,
        IReadOnlyList<ExactPremiereEvidence> premieres)
    {
        if (identity.MediaType != SearchMediaType.Series || premieres.Count == 0) return null;
        var witnesses = rows.Select(r => SearchCandidateRanker.VerifiedTelevisionLink(r, ScopedTelevision(r)))
            .OfType<SearchIdentity>().Distinct().ToArray();
        if (witnesses is not [var witness]) return null;
        var years = PremiereCorroboration.ObservedYears(identity, witness, premieres);
        return years is [>= 1801 and <= 2099] && rows.All(r => r.Year is null || r.Year == years[0]) ? years[0] : null;
    }

    internal static int? SingleHypothesis(IReadOnlyList<TemporalOccurrence> temporal)
    {
        var years = temporal.Where(o => o.Interpretations.Any(i => i.Role == TemporalRole.WorkYearHypothesis &&
            i.Scope == TemporalScope.Work) &&
            !o.Interpretations.Any(i => i.Role is TemporalRole.BroadcastYear or TemporalRole.EpisodeDate or TemporalRole.CalendarSeason))
            .Select(o => o.Value).Distinct(StringComparer.Ordinal).ToArray();
        return years is [var year] && int.TryParse(year, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static string? Exclusion(CandidateRankingContext context, RivalProfile winner, RivalProfile rival,
        int? targetYear, bool hasUncollectedGameRelation)
    {
        if (rival.Rival.ExcludedByWorkYear) return "qualified-work-year-mismatch";
        if (winner.Rival.Identity.MediaType == SearchMediaType.Game && hasUncollectedGameRelation) return null;
        if (context.TrustedIdentityHint is { } hint && winner.Rival.Rows.Any(r => MatchesTrusted(hint, r)))
        {
            var trusted = SearchCandidateRanker.Key(hint);
            var opponent = SearchCandidateRanker.Key(rival.Rival.Identity);
            if (opponent.Provider == trusted.Provider && opponent.Type == trusted.Type && opponent.Id != trusted.Id)
                return "verified-release-identity-mismatch";
        }
        if (targetYear.HasValue && winner.IndependentYear == targetYear && rival.IndependentYear is { } competingYear &&
            competingYear != targetYear)
            return "independently-verified-work-year-mismatch";
        if (targetYear.HasValue && winner.OriginalMovieYear == targetYear && rival.OriginalMovieYear is { } originalYear &&
            originalYear != targetYear)
            return "verified-original-movie-year-mismatch";
        if (winner.MovieScope is { RuntimeMinutes: >= 60, MatchingDistribution: true } &&
            rival.MovieScope is { RuntimeMinutes: <= 30, MatchingDistribution: false })
            return "documented-physical-feature-versus-short";
        if (context.ExpectedMediaType == SearchMediaType.Movie && winner.Proofs.Contains(HomonymProof.VerifiedReleaseAlias) &&
            !rival.Proofs.Contains(HomonymProof.VerifiedReleaseAlias))
            return "verified-release-alias-mismatch";
        if (context.GameEdition is not null &&
            winner.Rival.Rows.Any(row => GameRivalScope.Supports(context, row) &&
                rival.Rival.Rows.All(parent => GameRivalScope.IsCommercialEditionOf(row.Game, parent.Game))))
            return "verified-commercial-edition-parent-mismatch";
        if (winner.Rival.Rows.Any(r => HasSpecializedScope(context, r)) &&
            rival.Rival.Rows.All(r => IncompatibleSpecializedScope(context, r)))
            return "verified-specialized-scope-mismatch";
        return null;
    }

    private static bool HasSpecializedScope(CandidateRankingContext context, ProviderSearchCandidate row)
    {
        if (context.ExpectedMediaType == SearchMediaType.Game)
            return GameRivalScope.Supports(context, row);
        return VerifiedEpisodeDate(context, row) is { } date && date == context.AirDate;
    }

    private static bool IncompatibleSpecializedScope(CandidateRankingContext context, ProviderSearchCandidate row)
    {
        if (context.ExpectedMediaType == SearchMediaType.Game)
            return GameRivalScope.Incompatible(context, row);
        return VerifiedEpisodeDate(context, row) is { } date && date != context.AirDate;
    }

    private static string? VerifiedEpisodeDate(CandidateRankingContext context, ProviderSearchCandidate row)
    {
        var tv = ScopedTelevision(row);
        if (tv?.AirDate is not { } date || context.AirDate is null || !context.Season.HasValue || !context.Episode.HasValue ||
            row.Season != context.Season || row.Episode != context.Episode ||
            TelevisionScopeQualification.Qualify(row.Identity, tv, context.Season, context.Episode, forEpisode: false) != EvidenceState.Concordant ||
            TelevisionScopeQualification.Qualify(row.Identity, tv, context.Season, context.Episode, forEpisode: true) != EvidenceState.Concordant ||
            !DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ||
            !DateOnly.TryParseExact(context.AirDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ||
            (tv.AirDates ?? []).Any(d => d.Date != date))
            return null;
        return date;
    }

    private static TelevisionEvidence? ScopedTelevision(ProviderSearchCandidate row) =>
        row.Identity.MediaType == SearchMediaType.Series && row.Television?.Identity == row.Identity ? row.Television : null;

    private static HomonymIdentity Describe(RivalProfile profile, HomonymStanding standing, string reason) =>
        new(profile.Rival.Identity, standing, profile.Proofs, reason);
}
