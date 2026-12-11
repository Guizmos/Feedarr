using Feedarr.Api.Services.Posters;
using System.Globalization;
using System.Text.Json.Serialization;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Services.Matching;

internal enum ExactIdentityOutcome { Admissible, ScoringAllowed, Abstain, PreserveExisting }

internal sealed record ExactIdentityDecision(ExactIdentityOutcome Outcome, string Reason,
    SearchIdentity? Identity = null, IReadOnlyList<SearchIdentity>? Contenders = null)
{
    [JsonIgnore]
    internal HomonymResolution? Homonyms { get; init; }
    internal int? QueryIndex { get; init; }

    internal SearchCandidate? RetainedQuery(CandidateRankingContext context, SearchIdentity? identity,
        RankedSearchCandidate? ranked)
    {
        var index = Outcome == ExactIdentityOutcome.Admissible && Identity == identity ? QueryIndex : ranked?.QueryIndex;
        return index is >= 0 && index < context.Queries.Count ? context.Queries[index.Value] : null;
    }
}

// A premiere value observed independently for a typed, verified catalogue link.
internal sealed record ExactPremiereEvidence(SearchIdentity Identity, SearchIdentity Witness, int Year);

// Offline policy. Completeness must be attested by the caller for the pool and
// relevant aliases/enrichment. A successful response or a small pool cannot prove it.
internal static class ExactIdentityPolicy
{
    internal static ExactIdentityDecision Evaluate(TitleInterpretation title, CandidateRankingContext context,
        IReadOnlyList<ProviderSearchCandidate> pool, bool complete, CandidateRankingPolicy? policy = null,
        IReadOnlyList<ExactPremiereEvidence>? premieres = null, IReadOnlyList<MovieHistoryObservation>? movieHistories = null,
        OfflineCandidateEvaluations? evaluations = null)
    {
        if (context.IsLocked || context.HasManualCorrection || context.EstablishedIdentity is not null)
            return new(ExactIdentityOutcome.PreserveExisting, "existing-identity-or-lock-preserved");
        if (!complete) return new(ExactIdentityOutcome.Abstain, "incomplete-candidate-coverage");

        policy ??= new();
        policy.Validate();
        if (pool.Count > policy.MaximumResults || context.ExpectedMediaType == SearchMediaType.Unknown ||
            context.Queries.Count is 0 or > SearchCandidateGenerator.MaxCandidates ||
            context.RssEvidence is { ConflictingClaims: true })
            return new(ExactIdentityOutcome.Abstain, "invalid-or-conflicting-scope");

        var temporal = title.Read(context.Category).Temporal;
        if (temporal.Any(o => o.Uncertainty.HasFlag(TemporalUncertainty.ConflictingEvidence)))
            return new(ExactIdentityOutcome.Abstain, "conflicting-work-years");
        var parsedYear = SingleWorkYear(temporal);
        var workYear = context.ConfirmedYear ?? parsedYear;
        if (context.ConfirmedYear is { } confirmed && parsedYear is { } parsed && parsed != confirmed)
            return new(ExactIdentityOutcome.Abstain, "conflicting-work-years");

        RankedSearchCandidate Assess(ProviderSearchCandidate row, SearchCandidate query, int index) =>
            evaluations is null ? SearchCandidateRanker.Evaluate(context, query, index, row, policy) : evaluations.Read(row, index);

        var queries = context.Queries.Select((query, index) => (Query: query, Index: index)).ToArray();
        var groups = pool.GroupBy(c => SearchCandidateRanker.Key(c.Identity))
            .OrderBy(g => g.Key.Provider, StringComparer.Ordinal).ThenBy(g => g.Key.Type)
            .ThenBy(g => g.Key.Id, StringComparer.Ordinal).ToArray();
        var rivals = new List<SearchIdentity>();
        var candidates = new Dictionary<SearchIdentity, int>();
        var compared = new List<HomonymRival>();
        var exactFound = false;
        var externalOwners = new Dictionary<(string Provider, SearchMediaType Type, string Id), SearchIdentity>();
        foreach (var group in groups)
        {
            // Different proven media types cannot be rivals. Keep same-type rows
            // with absent metadata and plausible titles in the identity comparison.
            if (group.Key.Type != context.ExpectedMediaType)
            {
                exactFound |= group.Any(row => queries.Any(q => OfficialExact(q.Query.Title, row)));
                continue;
            }
            var identity = new SearchIdentity(group.Key.Provider, group.Key.Type, group.Key.Id);
            var matches = queries.SelectMany(q => group.Where(row => OfficialExact(q.Query.Title, row))
                .Select(row => (Row: row, q.Query, q.Index))).ToArray();
            if (matches.Length == 0)
            {
                if (group.Any(row => queries.Any(q => PlausibleRival(context, q.Query, row, workYear, policy, () => Assess(row, q.Query, q.Index)))))
                {
                    rivals.Add(identity);
                    compared.Add(new(identity, group.ToArray(), OwnsTitle: false, Admissible: false));
                }
                continue;
            }

            exactFound = true;
            var years = group.Where(r => r.Year.HasValue).Select(r => r.Year!.Value).Distinct().ToArray();
            if (years.Length > 1 || group.Select(r => r.Season).OfType<int>().Distinct().Skip(1).Any() ||
                group.Select(r => r.Episode).OfType<int>().Distinct().Skip(1).Any() ||
                group.Select(r => r.Category).OfType<UnifiedCategory>().Distinct().Skip(1).Any() ||
                ConflictingScope(group) || ConflictingLinks(group) || SharedLink(group, identity, externalOwners))
                return new(ExactIdentityOutcome.Abstain, "conflicting-provider-records", Contenders: [identity]);

            // A different work year can exclude a known-year neighbor. A capture
            // that contains an incomplete record must keep the neighbor plausible.
            if (workYear.HasValue && years is [var year] &&
                Math.Abs((long)year - workYear.Value) > (context.ConfirmedYear.HasValue ? policy.ConfirmedYearTolerance : policy.ParsedYearTolerance) &&
                group.All(r => r.Year.HasValue) && identity.MediaType is SearchMediaType.Movie or SearchMediaType.Series)
            {
                compared.Add(new(identity, group.ToArray(), OwnsTitle: true, Admissible: false, ExcludedByWorkYear: true));
                continue;
            }

            rivals.Add(identity);
            var originalYear = HomonymPolicy.MovieOriginalYear(identity, movieHistories);
            var admittedQuery = matches.Where(hit => (!workYear.HasValue || !originalYear.HasValue || originalYear == workYear) && Admissible(hit.Row, hit.Query, context, temporal, workYear, Assess(hit.Row, hit.Query, hit.Index), premieres ?? []) &&
                group.All(row => !Assess(row, hit.Query, hit.Index).Contradictions.Any(veto => veto.IsStrong && veto.Code is not
                        ("title-similarity-insufficient" or "title-number-mismatch" or "title-numeric-punctuation-mismatch"))))
                .Select(hit => (int?)hit.Index).FirstOrDefault();
            if (admittedQuery is { } index) candidates.Add(identity, index);
            compared.Add(new(identity, group.ToArray(), OwnsTitle: true, Admissible: admittedQuery.HasValue));
        }

        if (!exactFound) return new(ExactIdentityOutcome.ScoringAllowed, "no-official-exact-title");
        var homonyms = HomonymPolicy.Compare(context, temporal, workYear, compared, premieres ?? [], movieHistories);
        if (rivals.Count > 1)
        {
            if (homonyms is { Outcome: HomonymOutcome.Discriminated, Preferred: { } winner })
                return new(ExactIdentityOutcome.Admissible, "homonym-discriminated-by-established-evidence",
                    winner, rivals.AsReadOnly()) { Homonyms = homonyms, QueryIndex = candidates[winner] };
            return new(ExactIdentityOutcome.Abstain, "plausible-identity-collision", Contenders: rivals.AsReadOnly()) { Homonyms = homonyms };
        }
        if (candidates.Count == 1)
        {
            var (winner, index) = candidates.Single();
            return new(ExactIdentityOutcome.Admissible, "unique-supported-exact-identity",
                winner, rivals.AsReadOnly()) { Homonyms = homonyms, QueryIndex = index };
        }
        return new(ExactIdentityOutcome.Abstain, rivals.Count == 0 ? "exact-type-or-work-year-mismatch" :
            "exact-evidence-unresolved-or-contradicted", Contenders: rivals.AsReadOnly()) { Homonyms = homonyms };
    }

    internal static int? SingleWorkYear(IReadOnlyList<TemporalOccurrence> temporal)
    {
        var years = temporal.Where(o => !o.Uncertainty.HasFlag(TemporalUncertainty.CompetingInterpretations) &&
                o.Interpretations is [{ Role: TemporalRole.WorkYear, Scope: TemporalScope.Work,
                    Confidence: not TemporalConfidence.Hypothetical }])
            .Select(o => o.Value).Distinct(StringComparer.Ordinal).ToArray();
        return years is [var year] && int.TryParse(year, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value : null;
    }

    private static bool OfficialExact(string query, ProviderSearchCandidate row) =>
        OfficialCompoundTitle.Verified(row).Any(t => SameTitle(query, t.Title));

    private static bool SameTitle(string query, string title) =>
        (TitleNormalizer.NormalizeTitleStrict(query) is { Length: > 0 } strict && strict == TitleNormalizer.NormalizeTitleStrict(title) ||
         TitleNormalizer.NormalizeApostropheOmissions(query) is { Length: > 0 } compact && compact == TitleNormalizer.NormalizeApostropheOmissions(title)) &&
        OfficialCompoundTitle.NumericPunctuationAgrees(query, title);

    private static bool PlausibleRival(CandidateRankingContext context, SearchCandidate query,
        ProviderSearchCandidate row, int? workYear, CandidateRankingPolicy policy, Func<RankedSearchCandidate> assess) =>
        (!workYear.HasValue || !row.Year.HasValue ||
            Math.Abs((long)workYear.Value - row.Year.Value) <= (context.ConfirmedYear.HasValue ? policy.ConfirmedYearTolerance : policy.ParsedYearTolerance)) &&
        (SameTitle(query.Title, row.Title) ||
         OfficialCompoundTitle.Match(TitleNormalizer.NormalizeTitleStrict(query.Title), row) is not null ||
         OfficialCompoundTitle.Recognize(query, context, row, out _) is not null) &&
        assess().Contradictions.All(c => !c.IsStrong ||
            c.Code is "game-edition-mismatch" or "pc-platform-mismatch" &&
            !GameRivalScope.Incompatible(context, row));

    private static bool ConflictingScope(IEnumerable<ProviderSearchCandidate> group) =>
        group.Select(r => r.Television?.SeasonExists).OfType<bool>().Distinct().Skip(1).Any() ||
        group.Select(r => r.Television?.EpisodeExists).OfType<bool>().Distinct().Skip(1).Any() ||
        group.Select(r => r.Television?.AirDate).OfType<string>().Distinct().Skip(1).Any() ||
        group.Select(r => r.Game?.Pc).OfType<bool>().Distinct().Skip(1).Any() ||
        group.Select(r => r.Game?.Edition).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any();

    private static bool ConflictingLinks(IEnumerable<ProviderSearchCandidate> group) =>
        group.SelectMany(row => row.KnownExternalIdentities ?? []).Select(SearchCandidateRanker.Key)
            .GroupBy(id => (id.Provider, id.Type)).Any(ids => ids.Select(id => id.Id).Distinct().Skip(1).Any()) ||
        group.Any(row => (row.KnownExternalIdentities ?? []).Any(link => link.MediaType != row.Identity.MediaType ||
            string.Equals(link.Provider, row.Identity.Provider, StringComparison.OrdinalIgnoreCase) && link.Id != row.Identity.Id));

    private static bool SharedLink(IEnumerable<ProviderSearchCandidate> group, SearchIdentity identity,
        Dictionary<(string Provider, SearchMediaType Type, string Id), SearchIdentity> owners)
    {
        foreach (var link in group.SelectMany(row => row.KnownExternalIdentities ?? [])
            .Append(identity).Select(SearchCandidateRanker.Key).Distinct())
        {
            if (owners.TryGetValue(link, out var owner) && owner != identity) return true;
            owners[link] = identity;
        }
        return false;
    }

    private static bool Admissible(ProviderSearchCandidate row, SearchCandidate query,
        CandidateRankingContext context, IReadOnlyList<TemporalOccurrence> temporal, int? workYear, RankedSearchCandidate assessment,
        IReadOnlyList<ExactPremiereEvidence> premieres)
    {
        var independent = assessment.PositiveReasons.Contains("verified-cross-provider-tv-identity") ||
            assessment.PositiveReasons.Contains("trusted-identity-agrees");
        if (assessment.Contradictions.Any(c => c.Code != "hypothesis-needs-independent-evidence" || !independent))
            return false;
        // Keep the existing ID route authoritative when indexer identities are
        // present. The shadow has no resolution or ownership check for that route.
        if (context.RssEvidence is { TmdbId: not null } or { TvdbId: not null } or { ImdbId: not null } &&
            !assessment.PositiveReasons.Contains("rss-id-and-official-synopsis-agree"))
            return false;
        // A date or episode establishes scope. It cannot certify the premiere year.
        var structure = assessment.PositiveReasons.Contains("verified-tv-structure") ||
            assessment.PositiveReasons.Contains("verified-anime-structure");
        if (row.Identity.MediaType == SearchMediaType.Series &&
            (context.Season.HasValue || context.Episode.HasValue || context.AirDate is not null) &&
            (!structure || context.Season.HasValue && row.Television?.SeasonExists != true ||
                context.Episode.HasValue && row.Television?.EpisodeExists != true))
            return false;
        if (row.Identity.MediaType == SearchMediaType.Game &&
            !assessment.PositiveReasons.Contains("verified-pc-platform"))
            return false;
        if (query.Year is { } year && context.ConfirmedYear is null &&
            (workYear != year || query.YearEvidence == CandidateYearEvidence.Hypothesis) && context.AirDate is null)
        {
            // The V2 cross-catalogue link alone allows nearby premiere years.
            // Require the independent catalogue's actual premiere for this inference.
            return row.Year == year && assessment.PositiveReasons.Contains("verified-cross-provider-tv-identity") &&
                PremiereCorroboration.Qualify(row.Identity, row.Television?.CorroboratingIdentity, year, temporal, premieres)
                    == PremiereCorroborationState.Agrees;
        }
        if (workYear.HasValue) return row.Year == workYear;
        return independent || structure || row.Identity.MediaType is SearchMediaType.Game or SearchMediaType.Audio ||
            row.Identity.MediaType is SearchMediaType.Book or SearchMediaType.Comic &&
            assessment.PositiveReasons.Any(r => r is "edition-isbn-agrees" or "author-agrees" or "print-number-agrees");
    }
}
