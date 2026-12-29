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
    internal bool DirectVideo { get; init; }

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

        var reading = title.Read(context.Category);
        var temporal = reading.Temporal;
        if (temporal.Any(o => o.Uncertainty.HasFlag(TemporalUncertainty.ConflictingEvidence)))
            return new(ExactIdentityOutcome.Abstain, "conflicting-work-years");
        var parsedYear = WorkYear(temporal, context);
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
            var admittedQuery = matches.Where(hit => (!workYear.HasValue || !originalYear.HasValue || originalYear == workYear) && Admissible(hit.Row, hit.Query, context, temporal, workYear, policy, Assess(hit.Row, hit.Query, hit.Index), premieres ?? []) &&
                group.All(row => !Assess(row, hit.Query, hit.Index).Contradictions.Any(veto => veto.IsStrong && veto.Code is not
                        ("title-similarity-insufficient" or "title-number-mismatch" or "title-numeric-punctuation-mismatch"))))
                .Select(hit => (int?)hit.Index).FirstOrDefault();
            if (admittedQuery is { } index) candidates.Add(identity, index);
            compared.Add(new(identity, group.ToArray(), OwnsTitle: true, Admissible: admittedQuery.HasValue));
        }

        if (!exactFound) return new(ExactIdentityOutcome.ScoringAllowed, "no-official-exact-title");
        var releaseAlias = movieHistories?.Any(h => h.TitlesChecked) == true
            ? MovieTitleCandidates.ReleaseAlias(title, context.Category) : null;
        var queryYears = context.ExpectedMediaType == SearchMediaType.Series
            ? context.Queries.Where(q => q.Origin is SearchCandidateOrigin.Primary or SearchCandidateOrigin.AmbiguousTrailingNumber)
                .Select(q => q.Year).OfType<int>().Distinct().ToArray() : [];
        var priorityYear = workYear ?? (queryYears is [var proposed] && context.Queries.All(q => q.Year is null || q.Year == proposed)
            ? proposed : (int?)null);
        if (policy.ContextualVideoDecision && priorityYear is { } target && context.AirDate is null && releaseAlias is null &&
            context.ExpectedMediaType is SearchMediaType.Movie or SearchMediaType.Series &&
            (context.ExpectedMediaType != SearchMediaType.Movie ||
                !temporal.Any(o => o.Interpretations.Any(i => i.Role is
                    TemporalRole.LocalReleaseYear or TemporalRole.ReissueYear or TemporalRole.EditionYear))))
        {
            var exact = compared.Where(r => r.OwnsTitle && r.Rows.Any(row => row.Year == target)).ToArray();
            var tolerance = context.ConfirmedYear.HasValue ? policy.ConfirmedYearTolerance : policy.ParsedYearTolerance;
            var near = exact.Length == 0;
            var window = near ? compared.Where(r => r.OwnsTitle && r.Rows.Any(row => row.Year is { } observed &&
                Math.Abs(observed - target) <= tolerance)).ToArray() : exact;
            if (window is [{ Admissible: true } match] &&
                match.Rows.All(row => row.Year is { } observed && Math.Abs(observed - target) <= (near ? tolerance : 0)))
            {
                var query = context.Queries[candidates[match.Identity]];
                var titles = match.Rows.SelectMany(OfficialCompoundTitle.Verified)
                    .Where(t => t.Kind != ProviderTitleKind.Alternative && SameTitle(query.Title, t.Title)).ToArray();
                var corroborated = match.Rows.Any(row => context.RssEvidence?.Supports(row) == true ||
                    row.Identity.Provider == "tmdb" &&
                    context.RssEvidence?.TmdbId?.ToString(CultureInfo.InvariantCulture) == row.Identity.Id ||
                    row.Television?.SeasonExists == true || row.Television?.CorroboratingIdentity is not null) ||
                    titles.Where(t => t.Kind == ProviderTitleKind.Localized).Select(t => t.Language)
                        .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any();
                if (titles.Length > 0 && !compared.Where(r => !r.OwnsTitle).Any(r => SharedLink(r.Rows, r.Identity, externalOwners)) &&
                    compared.Where(r => r.Identity != match.Identity && !r.ExcludedByWorkYear).All(r =>
                    HomonymPolicy.MovieOriginalYear(r.Identity, movieHistories) != target &&
                    premieres?.Any(observation => observation.Identity == r.Identity && observation.Year == target) != true &&
                    r.Rows.All(row => row.Television?.SeasonExists == false ||
                        context.Episode.HasValue && row.Television?.EpisodeExists == false ||
                        !r.OwnsTitle && row.Television?.EpisodeExists != true ||
                        row.Year is { } observed && Math.Abs(observed - target) >
                            (near || workYear is null && row.Television?.SeasonExists == true ? tolerance : 0) ||
                        !near && corroborated && row.Year is null &&
                            row.Television?.SeasonExists != true && row.Television?.EpisodeExists != true)))
                    return new(ExactIdentityOutcome.Admissible, near
                        ? "qualified-near-year-exact-identity" : "qualified-exact-year-discriminates",
                        match.Identity, rivals.AsReadOnly()) { QueryIndex = candidates[match.Identity], DirectVideo = true };
            }
        }
        if (policy.ContextualVideoDecision && context is { ExpectedMediaType: SearchMediaType.Series,
                Season: > 0, AirDate: null } && context.Queries[0] is { } primary &&
            PreferredProgrammeIdentity(primary, pool, reading.Parsed.AlternateTitle) is { } programme && candidates.TryGetValue(programme, out var programmeIndex) &&
            compared.Single(r => r.Identity == programme).Rows.Any(row => row.Television?.SeasonExists == true &&
                (context.Episode is null || row.Television.EpisodeWithinSeason == true)) &&
            !compared.Where(r => r.Identity != programme).Any(r => SharedLink(r.Rows, r.Identity, externalOwners)))
            return new(ExactIdentityOutcome.Admissible, "qualified-parent-programme", programme, rivals.AsReadOnly())
                { QueryIndex = programmeIndex, DirectVideo = true };

        var corroboratingAlias = policy.ContextualVideoDecision && context.ExpectedMediaType == SearchMediaType.Series &&
            reading.Parsed.AlternateTitle is { } alternate ? TitleNormalizer.NormalizeTitleStrict(alternate) : releaseAlias;
        var homonyms = HomonymPolicy.Compare(context, temporal, workYear, compared, premieres ?? [], movieHistories, corroboratingAlias);
        if (rivals.Count > 1)
        {
            if (homonyms is { Outcome: HomonymOutcome.Discriminated, Preferred: { } winner })
                return new(ExactIdentityOutcome.Admissible, "homonym-discriminated-by-established-evidence",
                    winner, rivals.AsReadOnly()) { Homonyms = homonyms, QueryIndex = candidates[winner] };
            if (policy.ContextualVideoDecision && context.ExpectedMediaType == SearchMediaType.Series &&
                context.Season.HasValue && !workYear.HasValue && candidates.Count == 1 && candidates.Single() is var candidate &&
                context.Queries[candidate.Value].YearEvidence == CandidateYearEvidence.Hypothesis &&
                homonyms?.Identities.All(r => r.Reason != "shared-identity-claim") == true)
            {
                var proposedYear = context.Queries[candidate.Value].Year;
                var rss = context.RssEvidence;
                var datedRss = candidate.Key.Provider == "tmdb" && rss is { TmdbId: > 0 } &&
                    rss.TmdbId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) == candidate.Key.Id &&
                    compared.Single(r => r.Identity == candidate.Key).Rows.Any(row => row.Year == proposedYear &&
                        (rss.ImdbId is null || (row.KnownExternalIdentities ?? []).Any(link =>
                            link.Provider == "imdb" && link.Id == rss.ImdbId && link.MediaType == row.Identity.MediaType)));
                var rivalsOutsideYear = compared.Where(r => r.Identity != candidate.Key && !r.ExcludedByWorkYear).All(r =>
                    premieres?.Any(observation => observation.Identity == r.Identity && observation.Year == proposedYear) != true &&
                    (r.OwnsTitle ? r.Rows.All(row => row.Television?.SeasonExists == false ||
                        context.Episode.HasValue && row.Television?.EpisodeExists == false ||
                        row.Year.HasValue && row.Year != proposedYear) :
                        r.Rows.All(row => row.Television?.EpisodeExists != true)));
                if (datedRss && rivalsOutsideYear)
                    return new(ExactIdentityOutcome.Admissible, "rss-and-scoped-premiere-discriminate", candidate.Key,
                        rivals.AsReadOnly()) { Homonyms = homonyms, QueryIndex = candidate.Value };

                if (context.Episode.HasValue)
                {
                    var rank = SearchCandidateRanker.RankRaw(context, pool, policy, evaluations: evaluations);
                    if (rank.SelectedIdentity == candidate.Key &&
                        rank.Candidates.First().PositiveReasons.Contains("verified-tv-structure") &&
                        compared.Where(r => r.Identity != candidate.Key && !r.ExcludedByWorkYear).All(r =>
                            r.Rows.All(row => row.Television?.EpisodeExists != true &&
                                (!row.Year.HasValue || row.Year != proposedYear &&
                                    !pool.Any(selected => selected.Identity == candidate.Key && selected.Year == row.Year)))))
                        return new(ExactIdentityOutcome.Admissible, "hypothetical-year-contextual-margin", candidate.Key,
                            rivals.AsReadOnly()) { Homonyms = homonyms, QueryIndex = candidate.Value };
                }
            }
            return new(ExactIdentityOutcome.Abstain, "plausible-identity-collision", Contenders: rivals.AsReadOnly()) { Homonyms = homonyms };
        }
        if (candidates.Count == 1)
        {
            var (winner, index) = candidates.Single();
            var requestedYear = workYear ?? context.Queries[index].Year;
            var near = requestedYear.HasValue && compared.Single(r => r.Identity == winner).Rows.All(r =>
                r.Year is { } observed && Math.Abs(observed - requestedYear.Value) is > 0 &&
                Math.Abs(observed - requestedYear.Value) <= policy.ParsedYearTolerance);
            return new(ExactIdentityOutcome.Admissible, near && policy.ContextualVideoDecision && winner.MediaType is
                SearchMediaType.Movie or SearchMediaType.Series ? "qualified-near-year-exact-identity" : "unique-supported-exact-identity",
                winner, rivals.AsReadOnly()) { Homonyms = homonyms, QueryIndex = index };
        }
        return new(ExactIdentityOutcome.Abstain, rivals.Count == 0 ? "exact-type-or-work-year-mismatch" :
            "exact-evidence-unresolved-or-contradicted", Contenders: rivals.AsReadOnly()) { Homonyms = homonyms };
    }

    internal static SearchIdentity? PreferredProgrammeIdentity(SearchCandidate query,
        IReadOnlyList<ProviderSearchCandidate> rows, string? alternateTitle = null)
    {
        var exact = rows.Where(row => row.Identity is { Provider: "tmdb", MediaType: SearchMediaType.Series } &&
            OfficialExact(query.Title, row)).ToArray();
        if (query.Year is { } year)
        {
            var dated = exact.Where(row => row.Year == year).Select(row => row.Identity).Distinct().ToArray();
            return dated is [var match] && exact.All(row => row.Identity == match ||
                row.Year is { } rival && Math.Abs(rival - year) >
                    (query.YearEvidence == CandidateYearEvidence.Hypothesis ? new CandidateRankingPolicy().ParsedYearTolerance : 0))
                ? match : null;
        }
        if (query.Title.Count(char.IsLetter) < 3) return null;
        if (!string.IsNullOrWhiteSpace(alternateTitle) && !SameTitle(query.Title, alternateTitle))
        {
            var bilingual = exact.Where(row => row.Year.HasValue && OfficialExact(alternateTitle, row))
                .Select(row => row.Identity).Distinct().ToArray();
            if (bilingual is [var match] && !exact.Any(rival => rival.Identity != match &&
                rival.Year.HasValue && exact.Any(owner => owner.Identity == match && owner.Year == rival.Year)))
                return match;
        }
        var original = exact.Where(row => OfficialCompoundTitle.Verified(row).Any(t =>
            t.Kind == ProviderTitleKind.Original && SameTitle(query.Title, t.Title))).ToArray();
        if (original.Select(row => row.Identity).Distinct().ToArray() is not [var owned] ||
            original.Select(row => row.Year).Distinct().ToArray() is not [int premiere] ||
            exact.Any(row => row.Identity != owned && (row.Year is null || row.Year == premiere)))
            return null;
        return owned;
    }

    internal static int? WorkYear(IReadOnlyList<TemporalOccurrence> temporal, CandidateRankingContext context) =>
        SingleWorkYear(temporal) ?? (temporal.Count == 0 && context.ExpectedMediaType == SearchMediaType.Movie &&
            context.Queries is [{ Origin: SearchCandidateOrigin.Primary, YearEvidence: CandidateYearEvidence.Parsed, Year: { } parsed }]
            ? parsed : (int?)null);

    internal static int? SingleWorkYear(IReadOnlyList<TemporalOccurrence> temporal)
    {
        var years = temporal.Where(o => !o.Uncertainty.HasFlag(TemporalUncertainty.CompetingInterpretations) &&
                o.Interpretations is [{ Role: TemporalRole.WorkYear, Scope: TemporalScope.Work,
                    Confidence: not TemporalConfidence.Hypothetical }])
            .Select(o => o.Value).Distinct(StringComparer.Ordinal).ToArray();
        return years is [var year] && int.TryParse(year, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value : null;
    }

    internal static bool OfficialExact(string query, ProviderSearchCandidate row) =>
        OfficialCompoundTitle.Verified(row).Any(t => row.Identity.MediaType == SearchMediaType.Game
            ? GameTitleComparison.Equivalent(query, t.Title) || GameTitleComparison.AbbreviatedBundle(query, row, t)
            : SameTitle(query, t.Title));

    private static bool SameTitle(string query, string title) =>
        (TitleNormalizer.NormalizeTitleStrict(query) is { Length: > 0 } strict && strict == TitleNormalizer.NormalizeTitleStrict(title) ||
         TitleNormalizer.NormalizeApostropheOmissions(query) is { Length: > 0 } compact && compact == TitleNormalizer.NormalizeApostropheOmissions(title)) &&
        OfficialCompoundTitle.NumericPunctuationAgrees(query, title);

    private static bool PlausibleRival(CandidateRankingContext context, SearchCandidate query,
        ProviderSearchCandidate row, int? workYear, CandidateRankingPolicy policy, Func<RankedSearchCandidate> assess) =>
        (!workYear.HasValue || !row.Year.HasValue ||
            Math.Abs((long)workYear.Value - row.Year.Value) <= (context.ConfirmedYear.HasValue ? policy.ConfirmedYearTolerance : policy.ParsedYearTolerance)) &&
        ((row.Identity.MediaType == SearchMediaType.Game
            ? GameTitleComparison.Equivalent(query.Title, row.Title) : SameTitle(query.Title, row.Title)) ||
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
        CandidateRankingContext context, IReadOnlyList<TemporalOccurrence> temporal, int? workYear, CandidateRankingPolicy policy, RankedSearchCandidate assessment,
        IReadOnlyList<ExactPremiereEvidence> premieres)
    {
        var contextualVideo = policy.ContextualVideoDecision;
        var independent = assessment.PositiveReasons.Contains("verified-cross-provider-tv-identity") ||
            assessment.PositiveReasons.Contains("trusted-identity-agrees");
        // A numeric title keeps its punctuation/number vetoes. A verified exact
        // movie title and qualified matching work year supply the missing scope.
        var exactMovieYear = contextualVideo && row.Identity.MediaType == SearchMediaType.Movie &&
            workYear.HasValue && row.Year == workYear && query.Year == workYear &&
            query.YearEvidence == CandidateYearEvidence.Parsed;
        var episodeScopeSupportsIdentity = contextualVideo && row.Identity.MediaType == SearchMediaType.Series &&
            !workYear.HasValue && query.YearEvidence == CandidateYearEvidence.Hypothesis &&
            assessment.PositiveReasons.Contains("verified-tv-structure");
        var unscopedPremiere = contextualVideo && row.Identity.MediaType == SearchMediaType.Series &&
            context.Season is null && context.Episode is null && context.AirDate is null &&
            query.Origin == SearchCandidateOrigin.Primary && query.Year is { } requested && row.Year is { } premiere &&
            Math.Abs(premiere - requested) <= policy.ParsedYearTolerance && row.Identity.Provider == "tmdb";
        var programmeScope = contextualVideo && row.Identity.MediaType == SearchMediaType.Series &&
            context.AirDate is null && row.Television?.SeasonExists == true &&
            (context.Episode is null || row.Television.EpisodeWithinSeason == true) &&
            (query.Year is null || row.Year is { } observedPremiere &&
                Math.Abs(query.Year.Value - observedPremiere) <= policy.ParsedYearTolerance);
        var datedNumericProgramme = contextualVideo && row.Identity.MediaType == SearchMediaType.Series &&
            context.Season.HasValue && row.Television?.SeasonExists == true &&
            query.Year is { } qualifiedPremiere && query.YearEvidence == CandidateYearEvidence.Parsed &&
            row.Year == qualifiedPremiere;
        if (assessment.Contradictions.Any(c =>
            !(datedNumericProgramme && !c.IsStrong && c.Code == "numeric-title-needs-independent-identity") &&
            !(programmeScope && !c.IsStrong && c.Code is "episode-unavailable" or "hypothesis-year-disagrees" or "hypothesis-needs-independent-evidence") &&
            !(unscopedPremiere && !c.IsStrong && c.Code is "hypothesis-year-disagrees" or "hypothesis-needs-independent-evidence") &&
            !(episodeScopeSupportsIdentity && !c.IsStrong && c.Code == "hypothesis-year-disagrees") &&
            !(independent && c.Code == "hypothesis-needs-independent-evidence") &&
            !(exactMovieYear && !c.IsStrong && c.Code == "numeric-title-needs-independent-identity")))
            return false;
        if (context.RssEvidence is { TmdbId: not null } or { TvdbId: not null } or { ImdbId: not null })
        {
            var rss = context.RssEvidence;
            var tmdbId = rss.TmdbId?.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var tvdbId = rss.TvdbId?.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var directTmdb = row.Identity.Provider == "tmdb" && tmdbId is not null;
            if (directTmdb && row.Identity.Id != tmdbId ||
                (row.KnownExternalIdentities ?? []).Any(link =>
                    link.MediaType == row.Identity.MediaType && (link.Provider switch
                    {
                        "tmdb" => tmdbId is not null && link.Id != tmdbId,
                        "tvdb" => tvdbId is not null && link.Id != tvdbId,
                        "imdb" => rss.ImdbId is not null && link.Id != rss.ImdbId,
                        _ => false
                    })))
                return false;

            // A matching TMDB claim waives the synopsis requirement only. The
            // title, type and scope checks still determine admission.
            if (!directTmdb && !assessment.PositiveReasons.Contains("rss-id-and-official-synopsis-agree"))
                return false;
        }
        // A date or episode establishes scope. It cannot certify the premiere year.
        var structure = assessment.PositiveReasons.Contains("verified-tv-structure") ||
            assessment.PositiveReasons.Contains("verified-anime-structure");
        if (row.Identity.MediaType == SearchMediaType.Series &&
            (context.Season.HasValue || context.Episode.HasValue || context.AirDate is not null) &&
            (!structure && !programmeScope || context.Season.HasValue && row.Television?.SeasonExists != true ||
                context.Episode.HasValue && row.Television?.EpisodeExists != true && !programmeScope))
            return false;
        if (row.Identity.MediaType == SearchMediaType.Game &&
            !assessment.PositiveReasons.Contains("verified-pc-platform"))
            return false;
        if (query.Year is { } year && context.ConfirmedYear is null &&
            (workYear != year || query.YearEvidence == CandidateYearEvidence.Hypothesis) && context.AirDate is null)
        {
            var witness = assessment.PositiveReasons.Contains("verified-cross-provider-tv-identity")
                ? SearchCandidateRanker.VerifiedTelevisionLink(row, row.Television) : null;
            if (episodeScopeSupportsIdentity)
            {
                // Establish the programme without promoting the guessed year to a premiere.
                // Two observed but incompatible premiere years still contradict one another.
                var observed = PremiereCorroboration.ObservedYears(row.Identity, witness, premieres);
                return observed.Length <= 1 && (observed.Length == 0 || !row.Year.HasValue || row.Year == observed[0]);
            }
            return programmeScope || unscopedPremiere || row.Year == year && witness is not null &&
                PremiereCorroboration.Qualify(row.Identity, witness, year, temporal, premieres) == PremiereCorroborationState.Agrees;
        }
        if (workYear.HasValue) return (row.Identity.MediaType == SearchMediaType.Game
            ? GameRivalScope.YearForComparison(context, row, workYear) : row.Year) == workYear ||
            contextualVideo && context.ConfirmedYear is null && row.Year is { } observedYear &&
            row.Identity.MediaType is SearchMediaType.Movie or SearchMediaType.Series &&
            Math.Abs(observedYear - workYear.Value) <= policy.ParsedYearTolerance;
        return independent || structure || contextualVideo && row.Identity.MediaType == SearchMediaType.Series ||
            row.Identity.MediaType is SearchMediaType.Game or SearchMediaType.Audio ||
            row.Identity.MediaType is SearchMediaType.Book or SearchMediaType.Comic &&
            assessment.PositiveReasons.Any(r => r is "edition-isbn-agrees" or "author-agrees" or "print-number-agrees");
    }
}
