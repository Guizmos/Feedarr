using System.Text.Json;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Services.Matching;

internal enum FamilyMediaScope { Unknown, Film, Series, Programme, UnitaryShow, RecurringShow, Anime, Game, Audio, Print, Comic }
internal enum FamilyCheckState { Satisfied, Missing, Unresolved, Contradictory, NotApplicable }
internal sealed record FamilyCheck(string Requirement, FamilyCheckState State, IReadOnlyList<string> Provenance);
internal sealed record FamilyDecision(FamilyMediaScope Scope, CandidateDecision Decision, SearchIdentity? Identity,
    string Reason, IReadOnlyList<FamilyCheck> Checks);

// Offline admission after collection and ranking. This layer can withhold the
// proposed identity. It neither changes the score nor promotes another row.
internal static class MatchingFamilyPolicy
{
    internal static FamilyDecision Decide(TitleInterpretation title, CandidateRankingContext context,
        CandidateRankingResult ranking, ExactIdentityDecision exact, IReadOnlyList<MatchingEvidence> evidence,
        RoutingQualification? routing = null, IReadOnlyList<MovieHistoryObservation>? movieHistories = null)
    {
        var scope = Scope(context.Category, context.ExpectedMediaType);
        if (exact.Outcome is ExactIdentityOutcome.PreserveExisting or ExactIdentityOutcome.Abstain)
            return new(scope, CandidateDecision.Ambiguous, null, exact.Reason, []);
        var identity = exact.Outcome == ExactIdentityOutcome.Admissible ? exact.Identity : ranking.SelectedIdentity;
        if (identity is null)
            return new(scope, ranking.Decision, null, ranking.Reasons.FirstOrDefault() ?? "no-scoring-proposal", []);

        var ranked = ranking.Candidates.FirstOrDefault(c => c.Identity == identity);
        var query = exact.RetainedQuery(context, identity, ranked);
        var assessment = new Assessment(evidence, identity, query);
        assessment.Check("complete-pool", "coverage-attestation", e => Concordant(e, EvidenceReliability.Qualified));
        assessment.Check("typed-canonical-identity", "candidate-type", e => Concordant(e, EvidenceReliability.Observed));
        var exactUsesDifferentQuery = exact.Outcome == ExactIdentityOutcome.Admissible && exact.QueryIndex != ranked?.QueryIndex;
        var veto = !exact.DirectVideo && (ranked?.Contradictions.Any(v => v.IsStrong &&
            (!exactUsesDifferentQuery || !MatchingEvidenceVector.DependsOnQuery(v.Code, context))) == true ||
            exactUsesDifferentQuery && evidence.Any(e => e.Identity == identity && e.Provenance == "ranker-check" &&
                e.AppliesTo(query) && e.State == EvidenceState.Contradictory));
        assessment.Require("ranking-veto", veto ? FamilyCheckState.Contradictory : FamilyCheckState.Satisfied, "ranker-check");
        if (routing is not null && identity.MediaType is SearchMediaType.Movie or SearchMediaType.Series)
        {
            var expectedRoute = identity.MediaType == SearchMediaType.Movie ? "movie" : "tv";
            var route = routing.Decision == "search" && routing.ProviderSearchType == expectedRoute
                ? FamilyCheckState.Satisfied : routing.ProviderSearchType is not null
                    ? FamilyCheckState.Contradictory : FamilyCheckState.Unresolved;
            assessment.Require("qualified-video-route", route, "routing-qualification");
        }

        if (!exact.DirectVideo) switch (scope)
        {
            case FamilyMediaScope.Film or FamilyMediaScope.UnitaryShow:
                CheckFilm(title, context, assessment, HomonymPolicy.MovieOriginalYear(identity, movieHistories),
                    exact.Reason == "qualified-near-year-exact-identity");
                break;
            case FamilyMediaScope.Series or FamilyMediaScope.Programme or FamilyMediaScope.RecurringShow:
                CheckTelevision(title, context, assessment, exact.Outcome == ExactIdentityOutcome.Admissible);
                break;
            case FamilyMediaScope.Anime:
                CheckAnime(context, assessment);
                break;
            case FamilyMediaScope.Game:
                CheckGame(title, context, assessment);
                break;
            case FamilyMediaScope.Audio:
                assessment.Check("artist", "audio-evidence-artist", e => Concordant(e, EvidenceReliability.Qualified));
                assessment.Check("publication-form", "audio-evidence-kind", e => Observed(e) &&
                    Field(e, "Observed").GetString() is "album" or "track" or "single" or "ep");
                assessment.Check("audio-edition", "audio-evidence-edition", e => Concordant(e, EvidenceReliability.Qualified),
                    context.AudioEdition is not null);
                break;
            case FamilyMediaScope.Print or FamilyMediaScope.Comic:
                CheckPrint(context, assessment);
                break;
            default:
                assessment.Require("supported-family", FamilyCheckState.Unresolved, "matching-context");
                break;
        }

        var blocker = assessment.Checks.FirstOrDefault(c => c.State is not (FamilyCheckState.Satisfied or FamilyCheckState.NotApplicable));
        return blocker is null ? new(scope, CandidateDecision.Accept, identity,
                exact.Outcome == ExactIdentityOutcome.Admissible ? exact.Reason : "family-admissible-scoring-proposal", assessment.Checks.AsReadOnly()) :
            new(scope, CandidateDecision.Ambiguous, null, "family-" + blocker.Requirement + "-" + blocker.State.ToString().ToLowerInvariant(),
                assessment.Checks.AsReadOnly());
    }

    internal static FamilyMediaScope Scope(UnifiedCategory category, SearchMediaType mediaType) => (category, mediaType) switch
    {
        (UnifiedCategory.Spectacle, SearchMediaType.Movie) => FamilyMediaScope.UnitaryShow,
        (UnifiedCategory.Spectacle, SearchMediaType.Series) => FamilyMediaScope.RecurringShow,
        (UnifiedCategory.Emission, SearchMediaType.Series) => FamilyMediaScope.Programme,
        (_, SearchMediaType.Movie) => FamilyMediaScope.Film,
        (_, SearchMediaType.Series) => FamilyMediaScope.Series,
        (_, SearchMediaType.Anime) => FamilyMediaScope.Anime,
        (_, SearchMediaType.Game) => FamilyMediaScope.Game,
        (_, SearchMediaType.Audio) => FamilyMediaScope.Audio,
        (_, SearchMediaType.Book) => FamilyMediaScope.Print,
        (_, SearchMediaType.Comic) => FamilyMediaScope.Comic,
        _ => FamilyMediaScope.Unknown
    };

    private static void CheckFilm(TitleInterpretation title, CandidateRankingContext context, Assessment assessment, int? originalYear, bool nearExact)
    {
        var year = context.ConfirmedYear ?? ExactIdentityPolicy.WorkYear(title.Read(context.Category).Temporal, context);
        if (year.HasValue && originalYear.HasValue && originalYear != year)
            assessment.Require("verified-original-year", FamilyCheckState.Contradictory, "movie-release-history");
        var releaseIdentity = assessment.VerifiedReleaseIdentity;
        assessment.Require("official-title-or-release-identity", releaseIdentity ? FamilyCheckState.Satisfied :
            assessment.State("ranker-title-comparison", OwnedTitle), "ranker-title-comparison", "matching-context-identity", "rss-id-and-synopsis");
        assessment.Require("original-year-or-release-identity",
            releaseIdentity ? FamilyCheckState.Satisfied : year is null ?
                FamilyCheckState.Unresolved : assessment.State("candidate-year-comparison", e =>
                    Concordant(e, EvidenceReliability.Observed) && Number(Field(e, "Candidate")) is { } observed &&
                    (observed == year || nearExact && Math.Abs(observed - year.Value) <= new CandidateRankingPolicy().ParsedYearTolerance)),
            "candidate-year-comparison", "title-interpretation", "matching-context-identity", "rss-id-and-synopsis");
    }

    private static void CheckTelevision(TitleInterpretation title, CandidateRankingContext context, Assessment assessment, bool exactAdmission)
    {
        var scoped = context.Season.HasValue || context.Episode.HasValue || context.AirDate is not null;
        assessment.Check("verified-season", "television-verified-season", e =>
            Concordant(e, EvidenceReliability.Verified), context.Season.HasValue);
        assessment.Check("verified-episode", "television-verified-episode", e =>
            Concordant(e, EvidenceReliability.Verified), context.Episode.HasValue);
        assessment.Check("verified-broadcast-date", "television-air-date", e =>
            Concordant(e, EvidenceReliability.Qualified), context.AirDate is not null);
        if (exactAdmission) return;

        var linked = assessment.VerifiedReleaseIdentity ||
            assessment.State("verified-catalogue-link", e => Concordant(e, EvidenceReliability.Verified)) == FamilyCheckState.Satisfied;
        // Scope can establish the programme alongside a provider-owned title;
        // it does not corroborate a first-air year.
        var year = context.ConfirmedYear ?? ExactIdentityPolicy.WorkYear(title.Read(context.Category).Temporal, context);
        var workYearAgrees = year.HasValue && assessment.State("candidate-year-comparison", e =>
            Concordant(e, EvidenceReliability.Observed) && Number(Field(e, "Candidate")) == year) == FamilyCheckState.Satisfied;
        var owned = assessment.State("ranker-title-comparison", OwnedTitle) == FamilyCheckState.Satisfied;
        assessment.Require("programme-identity", linked && (owned || assessment.VerifiedReleaseIdentity) ||
            owned && (scoped || workYearAgrees) ? FamilyCheckState.Satisfied : FamilyCheckState.Unresolved,
            "ranker-title-comparison", "verified-catalogue-link", "candidate-year-comparison", "television-evidence");
    }

    private static void CheckAnime(CandidateRankingContext context, Assessment assessment)
    {
        assessment.Check("anime-format", "anime-evidence-format", e =>
            Observed(e) && JikanCandidateAdapter.SupportsFormat(Field(e, "Observed").GetString()));
        assessment.Check("anime-season", "anime-evidence", e =>
            Concordant(e, EvidenceReliability.Verified) &&
            Number(Field(Field(e, "Observed"), "SeasonOrdinal")) == context.Season, context.Season.HasValue);
        assessment.Check("anime-episode", "anime-evidence", e =>
            Concordant(e, EvidenceReliability.Verified) && True(Field(e, "Observed"), "EpisodeVerified"), context.Episode.HasValue);
    }

    private static void CheckGame(TitleInterpretation title, CandidateRankingContext context, Assessment assessment)
    {
        var scope = GameSearchScope.Read(title.Raw);
        var requested = GameCandidateAdapter.QualifiedEdition(title.Raw, scope);
        assessment.Check("pc-platform", "game-evidence-pc", e => Concordant(e, EvidenceReliability.Verified));
        // Distribution origin and included DLC are contextual facts. Neither
        // attests PC support or licenses selecting a different work/edition.
        if (requested is not null && requested != context.GameEdition)
            assessment.Require("game-edition-context", FamilyCheckState.Unresolved, "title-interpretation", "game-evidence-edition");
        assessment.Check("game-edition-or-content", "game-effective-edition", e => Concordant(e, EvidenceReliability.Qualified),
            context.GameEdition is not null || requested is not null);
    }

    private static void CheckPrint(CandidateRankingContext context, Assessment assessment)
    {
        assessment.Check("print-scope", "print-evidence-scope", e => Observed(e) &&
            Field(e, "Observed").GetString() is "work" or "edition" or "issue" or "series");
        assessment.Check("author", "print-evidence-author", e => Concordant(e, EvidenceReliability.Qualified), context.PrintAuthor is not null);
        assessment.Check("edition-isbn", "print-evidence-isbn", e => Concordant(e, EvidenceReliability.Verified), context.PrintIsbn is not null);
        assessment.Check("issue-number", "print-evidence-number", e => Concordant(e, EvidenceReliability.Qualified), context.PrintNumber is not null);
        assessment.Check("print-edition", "print-evidence-edition", e => Concordant(e, EvidenceReliability.Qualified), context.PrintEdition is not null);
        assessment.Check("edition-language", "print-evidence-language", e => Concordant(e, EvidenceReliability.Qualified), context.PrintLanguage is not null);
        if (context.PrintAuthor is null && context.PrintIsbn is null && context.PrintNumber is null)
            assessment.Require("print-discriminator", FamilyCheckState.Missing, "print-evidence-author", "print-evidence-isbn", "print-evidence-number");
    }

    private static bool Concordant(MatchingEvidence e, EvidenceReliability floor) =>
        e.State == EvidenceState.Concordant && e.Reliability >= floor;
    private static bool Observed(MatchingEvidence e) => (e.State is EvidenceState.Observed or EvidenceState.Concordant) &&
        e.Reliability >= EvidenceReliability.Observed;
    private static bool OwnedTitle(MatchingEvidence e) => Observed(e) &&
        (Field(e, "Official").ValueKind == JsonValueKind.String || Field(e, "Compound").ValueKind == JsonValueKind.Object);
    private static JsonElement Field(MatchingEvidence e, string name) => Field(e.Value, name);
    private static JsonElement Field(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var field) ? field : default;
    private static int? Number(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
    private static bool True(JsonElement value, string name) => Field(value, name).ValueKind == JsonValueKind.True;

    private sealed class Assessment(IReadOnlyList<MatchingEvidence> facts, SearchIdentity identity, SearchCandidate? query)
    {
        internal List<FamilyCheck> Checks { get; } = new();
        internal bool VerifiedReleaseIdentity =>
            State("matching-context-identity", e => Concordant(e, EvidenceReliability.Verified)) == FamilyCheckState.Satisfied ||
            State("rss-id-and-synopsis", e => Concordant(e, EvidenceReliability.Verified)) == FamilyCheckState.Satisfied;

        internal void Require(string requirement, FamilyCheckState state, params string[] provenance) =>
            Checks.Add(new(requirement, state, provenance));

        internal void Check(string requirement, string provenance, Func<MatchingEvidence, bool> satisfies, bool applicable = true) =>
            Require(requirement, applicable ? State(provenance, satisfies) : FamilyCheckState.NotApplicable, provenance);

        internal FamilyCheckState State(string provenance, Func<MatchingEvidence, bool> satisfies)
        {
            var relevant = facts.Where(e => e.Provenance == provenance && e.AppliesTo(query) &&
                (e.Identity == identity || e.Identity is null && e.Dimension == EvidenceDimension.Coverage)).ToArray();
            if (relevant.Any(e => e.State == EvidenceState.Contradictory)) return FamilyCheckState.Contradictory;
            if (relevant.Any(satisfies)) return FamilyCheckState.Satisfied;
            return relevant.All(e => e.State == EvidenceState.Absent) ? FamilyCheckState.Missing : FamilyCheckState.Unresolved;
        }
    }
}
