using System.Text.Json;
using System.Text.Json.Serialization;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Services.Matching;

internal enum EvidenceDimension
{
    Identity, Title, Similarity, Temporal, Type, Family, Structure, Edition, Platform,
    Contributor, Corroboration, Coverage, Enrichment, Contradiction
}
internal enum EvidenceState { Absent, Observed, Concordant, Contradictory, NotEvaluable }
internal enum EvidenceReliability { Unestablished, Hypothetical, Observed, Qualified, Verified }

// Attributions track the field. The independent source groups all observations
// from one catalogue record, even when aliases and queries differ.
internal sealed record EvidenceSource(string Channel, SearchIdentity? Record = null);
internal sealed record MatchingEvidence(EvidenceDimension Dimension, string Scope, SearchIdentity? Identity,
    EvidenceSource Source, string Provenance, EvidenceState State, EvidenceReliability Reliability, JsonElement Value,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SearchCandidate? Query = null)
{
    internal bool AppliesTo(SearchCandidate? retained) => Query is null || Query == retained;
}

// One collector per offline evaluation. It records facts before score projection
// and keeps diagnostics outside the ranking result and the V2 wire shapes.
internal sealed class MatchingEvidenceVector
{
    private static readonly JsonSerializerOptions Serialization = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };
    private static readonly EvidenceSource Release = new("release");
    private readonly SortedDictionary<ObservationKey, MatchingEvidence> _observations = new();
    private readonly Dictionary<object, string> _encoded = new();

    private string Encode(object? value)
    {
        if (value is null) return "null";
        if (!_encoded.TryGetValue(value, out var text))
            _encoded.Add(value, text = JsonSerializer.Serialize(value, Serialization));
        return text;
    }

    private static class EncodedEnum<T> where T : struct, Enum
    {
        internal static readonly Dictionary<T, string> Values = Enum.GetValues<T>()
            .ToDictionary(value => value, value => JsonSerializer.Serialize(value, Serialization));
    }

    // Same field order as the diagnostic JSON. Keeping components separate
    // avoids serializing the value and the surrounding observation twice.
    private readonly record struct ObservationKey(string Dimension, string Scope, string Identity, string Source,
        string Provenance, string State, string Reliability, string Value, string? Query) : IComparable<ObservationKey>
    {
        public int CompareTo(ObservationKey other)
        {
            var order = string.CompareOrdinal(Dimension, other.Dimension);
            if (order != 0) return order;
            order = string.CompareOrdinal(Scope, other.Scope);
            if (order != 0) return order;
            order = string.CompareOrdinal(Identity, other.Identity);
            if (order != 0) return order;
            order = string.CompareOrdinal(Source, other.Source);
            if (order != 0) return order;
            order = string.CompareOrdinal(Provenance, other.Provenance);
            if (order != 0) return order;
            order = string.CompareOrdinal(State, other.State);
            if (order != 0) return order;
            order = string.CompareOrdinal(Reliability, other.Reliability);
            if (order != 0) return order;
            // A number can be a prefix of another JSON value. In the complete
            // key it is followed by a comma or closing brace, not end of string.
            if (Value.Length < other.Value.Length && other.Value.StartsWith(Value, StringComparison.Ordinal))
                return (Query is null ? '}' : ',').CompareTo(other.Value[Value.Length]);
            if (other.Value.Length < Value.Length && Value.StartsWith(other.Value, StringComparison.Ordinal))
                return Value[other.Value.Length].CompareTo(other.Query is null ? '}' : ',');
            order = string.CompareOrdinal(Value, other.Value);
            if (order != 0) return order;
            if (Query is null) return other.Query is null ? 0 : 1;
            return other.Query is null ? -1 : string.CompareOrdinal(Query, other.Query);
        }
    }

    internal IReadOnlyList<MatchingEvidence> Read() => _observations.Values.ToArray();

    internal void RecordInput(TitleInterpretation title, CandidateRankingContext context, bool complete,
        RoutingQualification? routing = null, bool includeTitleSegments = true)
    {
        var reading = title.Read(context.Category);
        Add(EvidenceDimension.Coverage, "pool", null, new("capture"), "coverage-attestation",
            complete ? EvidenceState.Concordant : EvidenceState.NotEvaluable,
            complete ? EvidenceReliability.Qualified : EvidenceReliability.Unestablished, complete);
        Add(EvidenceDimension.Family, "classification", null, Release, "matching-context",
            EvidenceState.Observed, EvidenceReliability.Observed, context.Category);
        Add(EvidenceDimension.Type, "work", null, Release, "matching-context",
            context.ExpectedMediaType == SearchMediaType.Unknown ? EvidenceState.NotEvaluable : EvidenceState.Observed,
            EvidenceReliability.Observed, new { context.ExpectedMediaType, reading.Parsed.MediaType });
        if (context.ConfirmedYear.HasValue)
            Add(EvidenceDimension.Temporal, "work-year", null, Release, "matching-context-confirmed-year",
                EvidenceState.Observed, EvidenceReliability.Qualified, context.ConfirmedYear);
        Add(EvidenceDimension.Family, "routing", null, Release, "routing-qualification",
            routing is null ? EvidenceState.NotEvaluable : EvidenceState.Observed,
            routing is null ? EvidenceReliability.Unestablished : EvidenceReliability.Qualified, routing);
        if (reading.Temporal.Count == 0)
            Add(EvidenceDimension.Temporal, "release", null, Release, "title-interpretation",
                EvidenceState.Absent, EvidenceReliability.Unestablished, null);
        foreach (var occurrence in reading.Temporal)
        {
            var uncertain = occurrence.Interpretations.Any(i => i.Confidence == TemporalConfidence.Hypothetical) ||
                occurrence.Uncertainty.HasFlag(TemporalUncertainty.CompetingInterpretations);
            var state = occurrence.Uncertainty.HasFlag(TemporalUncertainty.ConflictingEvidence) ? EvidenceState.Contradictory :
                uncertain ? EvidenceState.NotEvaluable : EvidenceState.Observed;
            Add(EvidenceDimension.Temporal, "release", null, Release, "title-interpretation", state,
                uncertain ? EvidenceReliability.Hypothetical : EvidenceReliability.Qualified, occurrence);
        }
        foreach (var query in context.Queries)
            Add(EvidenceDimension.Title, "query", null, Release, "search-proposal",
                EvidenceState.Observed, EvidenceReliability.Qualified, query);
        if (includeTitleSegments)
            foreach (var segment in reading.Segments)
                Add(segment.Kind == "edition" ? EvidenceDimension.Edition : segment.Kind == "episode_subject" ?
                    EvidenceDimension.Structure : EvidenceDimension.Title, segment.Kind, null, Release,
                    "title-interpretation", EvidenceState.Observed, EvidenceReliability.Qualified, segment);
        Add(EvidenceDimension.Edition, "release", null, Release, "parsed-edition",
            reading.Parsed.Edition is null ? EvidenceState.Absent : EvidenceState.Observed,
            reading.Parsed.Edition is null ? EvidenceReliability.Unestablished : EvidenceReliability.Qualified, reading.Parsed.Edition);
    }

    internal void RecordEvaluation(CandidateRankingContext context, SearchCandidate query, ProviderSearchCandidate row,
        string matchedTitle, double similarity, OfficialProviderTitle? official, CompoundTitleEvidence? compound,
        int? comparisonYear, bool hypothesis, List<string> positive, List<CandidateContradiction> contradictions)
    {
        var identity = Canonical(row.Identity);
        var catalogue = new EvidenceSource("catalogue", identity);
        bool Has(string code) => positive.Contains(code);
        bool Contradicts(string code) => contradictions.Any(c => c.Code == code);
        EvidenceState Compared(object? value, bool agrees, bool contradicts) => contradicts ? EvidenceState.Contradictory :
            value is null ? EvidenceState.Absent : agrees ? EvidenceState.Concordant : EvidenceState.Observed;
        void Fact(EvidenceDimension dimension, string scope, string provenance, object? value,
            bool agrees = false, bool contradicts = false, EvidenceReliability reliability = EvidenceReliability.Observed, SearchCandidate? comparedQuery = null)
            => Add(dimension, scope, identity, catalogue, provenance, Compared(value, agrees, contradicts),
                value is null ? EvidenceReliability.Unestablished : reliability, value, comparedQuery);

        Fact(EvidenceDimension.Identity, "work", "candidate-identity", identity,
            Has("trusted-identity-agrees"), Contradicts("invalid-provider-identity") || Contradicts("trusted-identity-mismatch"));
        Fact(EvidenceDimension.Type, "work", "candidate-type", identity.MediaType, Has("media-type-agrees"), Contradicts("media-type-mismatch"));
        Fact(EvidenceDimension.Family, "classification", "candidate-category", row.Category, Has("category-agrees"), Contradicts("category-mismatch"));
        Fact(EvidenceDimension.Title, "work", "search-title", string.IsNullOrWhiteSpace(row.Title) ? null : row.Title);
        foreach (var alternative in row.AlternativeTitles ?? [])
            Fact(EvidenceDimension.Title, "work", "unqualified-alias", alternative, reliability: EvidenceReliability.Unestablished);
        foreach (var name in SearchCandidateRanker.OwnedRankingTitles(row).Where(t => !string.IsNullOrWhiteSpace(t.Title)))
            Fact(EvidenceDimension.Title, "work", name.Source.ToString(), new { name.Title, name.Kind, name.Language },
                reliability: EvidenceReliability.Verified);
        Add(EvidenceDimension.Similarity, "work-title", identity, catalogue, "ranker-title-comparison",
            string.IsNullOrEmpty(matchedTitle) ? EvidenceState.NotEvaluable : Compared(similarity, similarity == 1, Contradicts("title-similarity-insufficient")),
            EvidenceReliability.Qualified, new { query.Title, query.Origin, Matched = matchedTitle, Similarity = similarity,
                Official = official?.Source, Compound = compound }, query);
        var yearContradiction = Contradicts("parsed-year-mismatch") || Contradicts("confirmed-year-mismatch") ||
            Contradicts("invalid-provider-year") || Contradicts("hypothesis-year-disagrees");
        var yearState = yearContradiction ? EvidenceState.Contradictory : row.Year is null ? EvidenceState.Absent :
            hypothesis ? EvidenceState.NotEvaluable : Has("year-agrees") || Has("parsed-year-nearby") ? EvidenceState.Concordant : EvidenceState.Observed;
        Add(EvidenceDimension.Temporal, "work-year", identity, catalogue, "candidate-year-comparison", yearState,
            row.Year is null ? EvidenceReliability.Unestablished : hypothesis ? EvidenceReliability.Hypothetical : EvidenceReliability.Observed,
            new { Candidate = row.Year, Requested = comparisonYear, query.YearEvidence, Hypothesis = hypothesis }, query);

        var crossLink = Has("verified-cross-provider-tv-identity") ? row.Television?.CorroboratingIdentity : null;
        var links = row.KnownExternalIdentities ?? [];
        if (links.Count == 0)
            Fact(EvidenceDimension.Identity, "external-link", "candidate-external-link", null);
        foreach (var link in links)
        {
            var verified = link == crossLink || Has("trusted-identity-agrees") &&
                context.TrustedIdentityHint is { } hint && Canonical(link) == Canonical(hint);
            Fact(EvidenceDimension.Identity, "external-link", "candidate-external-link", Canonical(link),
                verified, link.MediaType != identity.MediaType, verified ? EvidenceReliability.Verified : EvidenceReliability.Observed);
        }
        if (crossLink is not null)
            Add(EvidenceDimension.Corroboration, "work-identity", identity, new("catalogue", Canonical(crossLink)),
                "verified-catalogue-link", EvidenceState.Concordant, EvidenceReliability.Verified, Canonical(crossLink));
        else if (context.ExpectedMediaType == SearchMediaType.Series)
            Fact(EvidenceDimension.Corroboration, "work-identity", "verified-catalogue-link", null);
        if (context.TrustedIdentityHint is { } trusted)
            Add(EvidenceDimension.Identity, "trusted-hint", identity, Release, "matching-context-identity",
                Contradicts("trusted-identity-mismatch") ? EvidenceState.Contradictory :
                    Has("trusted-identity-agrees") ? EvidenceState.Concordant : EvidenceState.NotEvaluable,
                Has("trusted-identity-agrees") ? EvidenceReliability.Verified : EvidenceReliability.Qualified, Canonical(trusted));
        if (query.Origin == SearchCandidateOrigin.BroadcastSuffixHypothesis)
            Fact(EvidenceDimension.Structure, "network", "television-network",
                new { Requested = query.ScopeSuffix, Observed = row.Television?.Identity == row.Identity ?
                    row.Television.NetworkNames?.Distinct().Order(StringComparer.Ordinal).ToArray() : null },
                Has("verified-broadcast-network-suffix"), reliability: EvidenceReliability.Qualified, comparedQuery: query);
        if (context.RssEvidence is { } rss)
            Add(EvidenceDimension.Corroboration, "work-identity", identity, new("indexer"), "rss-id-and-synopsis",
                rss.ConflictingClaims ? EvidenceState.Contradictory :
                Has("rss-id-and-official-synopsis-agree") ? EvidenceState.Concordant : EvidenceState.NotEvaluable,
                Has("rss-id-and-official-synopsis-agree") ? EvidenceReliability.Verified : EvidenceReliability.Unestablished,
                new { rss.TmdbId, rss.TvdbId, rss.ImdbId, rss.ConflictingClaims, HasSynopsis = !string.IsNullOrWhiteSpace(rss.Synopsis) });
        else if (context.ExpectedMediaType is SearchMediaType.Movie or SearchMediaType.Series)
            Add(EvidenceDimension.Corroboration, "work-identity", identity, new("indexer"), "rss-id-and-synopsis",
                EvidenceState.Absent, EvidenceReliability.Unestablished, null);

        RecordSpecialized(context, query, row, identity, catalogue, positive, contradictions);
        foreach (var contradiction in contradictions)
            RecordContradiction(identity, contradiction, DependsOnQuery(contradiction.Code, context) ? query : null);
    }

    private void RecordSpecialized(CandidateRankingContext context, SearchCandidate query, ProviderSearchCandidate row, SearchIdentity identity,
        EvidenceSource catalogue, List<string> positive, List<CandidateContradiction> contradictions)
    {
        void Detail(EvidenceDimension dimension, string scope, string provenance, object? observed, object? requested,
            string? positiveCode = null, params string[] issueCodes)
        {
            var issues = contradictions.Where(c => issueCodes.Contains(c.Code)).ToArray();
            var verified = positiveCode is not null && positive.Contains(positiveCode);
            var agrees = verified || observed is not null && Equals(observed, requested);
            var state = issues.Any(c => c.IsStrong) ? EvidenceState.Contradictory : observed is null ? EvidenceState.Absent :
                issues.Length > 0 ? EvidenceState.NotEvaluable : agrees ? EvidenceState.Concordant : EvidenceState.Observed;
            Add(dimension, scope, identity, catalogue, provenance, state, observed is null ? EvidenceReliability.Unestablished :
                verified && dimension is EvidenceDimension.Platform or EvidenceDimension.Enrichment or EvidenceDimension.Identity ?
                    EvidenceReliability.Verified : agrees ? EvidenceReliability.Qualified : EvidenceReliability.Observed,
                new { Observed = observed, Requested = requested },
                issueCodes.Any(code => DependsOnQuery(code, context))
                    ? query : null);
        }

        if (context.ExpectedMediaType is SearchMediaType.Series or SearchMediaType.Anime)
        {
            Detail(EvidenceDimension.Structure, "season", "candidate-season", row.Season, context.Season,
                "season-agrees", "season-mismatch", "season-unavailable");
            Detail(EvidenceDimension.Structure, "episode", "candidate-episode", row.Episode, context.Episode,
                "episode-agrees", "episode-mismatch", "episode-unavailable");
        }
        switch (context.ExpectedMediaType)
        {
            case SearchMediaType.Movie:
                Detail(EvidenceDimension.Enrichment, "movie-release-history", "movie-release-history", null, null);
                break;
            case SearchMediaType.Series:
                var tv = row.Television?.Identity == row.Identity ? row.Television : null;
                Detail(EvidenceDimension.Enrichment, "television", "television-evidence", tv is null ? null :
                    new { tv.SeasonExists, tv.EpisodeExists, tv.EpisodeIdentity }, null, "verified-tv-structure");
                foreach (var episode in tv?.EpisodeIdentities ?? [])
                    Detail(EvidenceDimension.Identity, "episode", "television-episode-identity", episode, null);
                foreach (var airDate in tv?.AirDates ?? [])
                    Detail(EvidenceDimension.Temporal, "episode-date", "television-catalogue-date", airDate, null);
                Detail(EvidenceDimension.Temporal, "episode-date", "television-air-date", tv?.AirDate, context.AirDate,
                    "air-date-agrees", "air-date-mismatch", "air-date-unavailable");
                void RecordScope(string scope, bool forEpisode)
                {
                    var requested = forEpisode ? context.Episode : context.Season;
                    if (!requested.HasValue) return;
                    var state = TelevisionScopeQualification.Qualify(row.Identity, tv, context.Season, context.Episode, forEpisode);
                    Add(EvidenceDimension.Structure, scope, identity, catalogue, "television-verified-" + scope, state,
                        state is EvidenceState.Concordant or EvidenceState.Contradictory ? EvidenceReliability.Verified : EvidenceReliability.Unestablished,
                        new { Requested = requested, Flag = forEpisode ? tv?.EpisodeExists : tv?.SeasonExists,
                            tv?.EpisodeIdentity, Ids = tv?.EpisodeIdentities?.Distinct()
                                .OrderBy(x => x.Series.Provider, StringComparer.Ordinal).ThenBy(x => x.Series.MediaType)
                                .ThenBy(x => x.Series.Id, StringComparer.Ordinal).ThenBy(x => x.Id).ThenBy(x => x.Season).ThenBy(x => x.Number).ToArray() });
                }
                RecordScope("season", false);
                RecordScope("episode", true);
                break;
            case SearchMediaType.Anime:
                var anime = row.Anime?.Identity == row.Identity ? row.Anime : null;
                Detail(EvidenceDimension.Structure, "anime-format", "anime-evidence-format", anime?.Format, context.AnimeFormat,
                    null, "anime-format-mismatch", "anime-format-unsupported", "anime-episodic-format-mismatch");
                Detail(EvidenceDimension.Enrichment, "anime", "anime-evidence", anime is null ? null :
                    new { anime.Episodes, anime.SeasonOrdinal, anime.EpisodeVerified, anime.AlternativeIdentityUnverified },
                    null, "verified-anime-structure", "anime-alternative-identity-unverified", "anime-episode-out-of-range");
                foreach (var relation in anime?.Relations ?? [])
                    Detail(EvidenceDimension.Identity, "related-anime", "anime-evidence-relation", relation, null);
                break;
            case SearchMediaType.Game:
                var game = row.Game?.Identity == row.Identity ? row.Game : null;
                Detail(EvidenceDimension.Enrichment, "game", "game-evidence", game?.Identity, null);
                Detail(EvidenceDimension.Platform, "pc", "game-evidence-pc", game?.Pc, true,
                    "verified-pc-platform", "pc-platform-mismatch", "pc-platform-unavailable");
                Detail(EvidenceDimension.Edition, "game", "game-evidence-edition", game?.Edition, context.GameEdition,
                    null, "game-edition-mismatch", "game-related-editions-unresolved");
                if (context.GameEdition is not null)
                    Detail(EvidenceDimension.Edition, "game", "game-effective-edition",
                        GameCandidateAdapter.CandidateEdition(game, context.GameEdition), context.GameEdition,
                        null, "game-edition-mismatch", "game-related-editions-unresolved");
                if (game is not null)
                {
                    Detail(EvidenceDimension.Structure, "game-kind", "game-evidence-kind", game.Kind, null);
                    foreach (var relation in game.RelatedIdentities)
                        Detail(EvidenceDimension.Identity, "related-game", "game-evidence-relation", Canonical(relation), null);
                }
                break;
            case SearchMediaType.Audio:
                var audio = row.Audio?.Identity == row.Identity ? row.Audio : null;
                Detail(EvidenceDimension.Enrichment, "audio", "audio-evidence", audio?.Identity, null);
                Detail(EvidenceDimension.Contributor, "artist", "audio-evidence-artist", audio?.Artist, context.AudioArtist,
                    "audio-artist-agrees", "audio-artist-mismatch", "audio-artist-unavailable");
                Detail(EvidenceDimension.Structure, "audio-kind", "audio-evidence-kind", audio?.Kind, context.AudioKind,
                    null, "audio-release-type-mismatch", "audio-release-type-unverified");
                Detail(EvidenceDimension.Edition, "audio", "audio-evidence-edition", audio?.Edition, context.AudioEdition,
                    null, "audio-edition-mismatch");
                if (audio?.ReleaseGroup is { } group)
                    Detail(EvidenceDimension.Identity, "release-group", "audio-evidence-group", Canonical(group), null);
                break;
            case SearchMediaType.Book or SearchMediaType.Comic:
                var print = row.Print?.Identity == row.Identity ? row.Print : null;
                Detail(EvidenceDimension.Enrichment, "print", "print-evidence", print?.Identity, null);
                Detail(EvidenceDimension.Structure, "print-scope", "print-evidence-scope", print?.Scope, context.PrintScope,
                    null, "print-scope-mismatch", "print-scope-unavailable");
                Detail(EvidenceDimension.Identity, "edition-isbn", "print-evidence-isbn",
                    print?.Isbns is { Count: > 0 } isbns ? isbns.Distinct().Order(StringComparer.Ordinal).ToArray() : null, context.PrintIsbn,
                    "edition-isbn-agrees", "isbn-requires-edition-identity", "edition-isbn-unverified");
                Detail(EvidenceDimension.Contributor, "author", "print-evidence-author",
                    print?.Authors is { Count: > 0 } authors ? authors.Distinct().Order(StringComparer.Ordinal).ToArray() : null, context.PrintAuthor,
                    "author-agrees", "author-mismatch", "author-unavailable");
                Detail(EvidenceDimension.Structure, "issue", "print-evidence-number", print?.Number, context.PrintNumber,
                    "print-number-agrees", "print-number-mismatch", "print-number-unavailable", "issue-context-unavailable");
                Detail(EvidenceDimension.Edition, "print", "print-evidence-edition", print?.Edition, context.PrintEdition,
                    null, "print-edition-mismatch");
                Detail(EvidenceDimension.Edition, "language", "print-evidence-language", print?.Language, context.PrintLanguage,
                    null, "print-language-unverified", "language-requires-edition-evidence");
                break;
        }
    }

    internal void RecordOutcome(CandidateRankingResult ranked, ExactIdentityDecision exact,
        IReadOnlyList<ExactPremiereEvidence>? premieres)
    {
        foreach (var c in ranked.Candidates)
            foreach (var contradiction in c.Contradictions.Where(x => x.Code == "conflicting-provider-records"))
                RecordContradiction(c.Identity, contradiction);
        foreach (var group in (premieres ?? []).GroupBy(p => (Identity: Canonical(p.Identity), Witness: Canonical(p.Witness))))
        {
            var years = group.Select(p => p.Year).Distinct().ToArray();
            foreach (var year in years)
                Add(EvidenceDimension.Temporal, "work-premiere", group.Key.Identity,
                    new("catalogue", group.Key.Witness), "captured-premiere",
                    years.Length > 1 ? EvidenceState.Contradictory : EvidenceState.Observed,
                    EvidenceReliability.Observed, year);
        }
        var state = exact.Outcome switch
        {
            ExactIdentityOutcome.Admissible => EvidenceState.Concordant,
            ExactIdentityOutcome.Abstain when exact.Reason is "plausible-identity-collision" or "conflicting-provider-records" or
                "conflicting-work-years" or "exact-type-or-work-year-mismatch" => EvidenceState.Contradictory,
            ExactIdentityOutcome.PreserveExisting => EvidenceState.Observed,
            _ => EvidenceState.NotEvaluable
        };
        Add(state == EvidenceState.Contradictory ? EvidenceDimension.Contradiction : EvidenceDimension.Identity,
            "exact-policy", exact.Identity, new("policy"), "exact-outcome", state, EvidenceReliability.Qualified, exact);
    }

    internal static bool DependsOnQuery(string code, CandidateRankingContext context) => code is
        "title-similarity-insufficient" or "title-number-mismatch" or "title-numeric-punctuation-mismatch" or
        "empty-query-title" or "non-exact-title-needs-independent-evidence" or "numeric-title-needs-independent-identity" or
        "trailing-year-needs-independent-evidence" or "programme-subject-needs-episode-evidence" or "broadcast-suffix-unverified" or
        "invalid-query-year" or "query-year-evidence-missing" or "parsed-year-mismatch" or "hypothesis-year-disagrees" or
        "hypothesis-needs-independent-evidence" ||
        code == "provider-year-unavailable" && context.ConfirmedYear is null ||
        code is "game-edition-mismatch" or "game-related-editions-unresolved" &&
            context.GameEdition is null && context.ConfirmedYear is null;

    private void RecordContradiction(SearchIdentity identity, CandidateContradiction contradiction, SearchCandidate? query = null)
        => Add(EvidenceDimension.Contradiction, "ranking-context", identity, new("evaluation"), "ranker-check",
            contradiction.IsStrong ? EvidenceState.Contradictory : EvidenceState.NotEvaluable,
            EvidenceReliability.Qualified, contradiction, query);

    private void Add(EvidenceDimension dimension, string scope, SearchIdentity? identity, EvidenceSource source,
        string provenance, EvidenceState state, EvidenceReliability reliability, object? value, SearchCandidate? query = null)
    {
        var encodedValue = JsonSerializer.SerializeToElement(value, Serialization);
        var key = new ObservationKey(EncodedEnum<EvidenceDimension>.Values[dimension], Encode(scope), Encode(identity), Encode(source),
            Encode(provenance), EncodedEnum<EvidenceState>.Values[state], EncodedEnum<EvidenceReliability>.Values[reliability],
            encodedValue.GetRawText(), query is null ? null : Encode(query));
        _observations.TryAdd(key, new(dimension, scope, identity, source, provenance, state, reliability, encodedValue, query));
    }

    private static SearchIdentity Canonical(SearchIdentity identity)
    {
        var (provider, type, id) = SearchCandidateRanker.Key(identity);
        return new(provider, type, id);
    }
}
