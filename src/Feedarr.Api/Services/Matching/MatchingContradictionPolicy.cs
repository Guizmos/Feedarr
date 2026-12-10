using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Services.Matching;

internal enum ContradictionGrade { Missing, Uncertain, Explained, Significant, Veto, NotApplicable, Corroborated }

internal sealed record QualifiedContradiction(ContradictionGrade Grade, string Reason,
    EvidenceDimension Dimension, string Scope, SearchIdentity? Identity, EvidenceSource Source,
    string Provenance, EvidenceReliability Reliability, JsonElement Value, bool Binding = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SearchCandidate? Query = null);

// An offline reading of the same observations. It preserves inherited vetos;
// neither an explanation nor an independent witness adjusts a numeric score.
internal static class MatchingContradictionPolicy
{
    internal static IReadOnlyList<QualifiedContradiction> Qualify(TitleInterpretation title, CandidateRankingContext context,
        CandidateRankingResult ranking, ExactIdentityDecision exact, FamilyDecision family,
        IReadOnlyList<MatchingEvidence> evidence, IReadOnlyList<ExactPremiereEvidence>? premieres = null)
    {
        var temporal = title.Read(context.Category).Temporal;
        var result = new List<QualifiedContradiction>();
        foreach (var fact in evidence)
        {
            if (fact.Provenance == "candidate-year-comparison")
            {
                var (grade, reason) = CompareYear(fact, context, temporal, evidence, premieres ?? []);
                if (grade.HasValue) result.Add(FromFact(fact, grade.Value, reason));
                continue;
            }

            if (fact.Provenance == "ranker-check")
            {
                var code = Field(fact.Value, "Code").GetString()!;
                var strong = Field(fact.Value, "IsStrong").ValueKind == JsonValueKind.True;
                var ranked = ranking.Candidates.FirstOrDefault(c => c.Identity == fact.Identity);
                var binding = strong && fact.AppliesTo(exact.RetainedQuery(context, fact.Identity, ranked)) &&
                    (ranked?.Contradictions.Any(x => x.IsStrong && x.Code == code) == true ||
                        exact.Outcome == ExactIdentityOutcome.Admissible && exact.Identity == fact.Identity &&
                        exact.QueryIndex != ranked?.QueryIndex);
                result.Add(FromFact(fact, RankerGrade(code, strong), code, binding,
                    RankerDimension(code), RankerScope(code)));
                continue;
            }

            if (fact.Provenance == "exact-outcome")
            {
                if (exact.Outcome == ExactIdentityOutcome.Abstain)
                {
                    var grade = fact.State == EvidenceState.Contradictory ? ContradictionGrade.Veto : ContradictionGrade.Uncertain;
                    result.Add(FromFact(fact, grade, exact.Reason, binding: true));
                }
                continue;
            }

            if (fact.Dimension == EvidenceDimension.Coverage && fact.State != EvidenceState.Concordant)
            {
                result.Add(FromFact(fact, ContradictionGrade.Uncertain, "coverage-unproven", binding: true));
                continue;
            }

            if (fact.State == EvidenceState.Contradictory)
                result.Add(FromFact(fact, ContradictionGrade.Significant, "incompatible-observations"));
            else if (fact.State == EvidenceState.NotEvaluable && fact.Reliability == EvidenceReliability.Hypothetical)
                result.Add(FromFact(fact, ContradictionGrade.Uncertain, "competing-or-hypothetical-reading"));
        }

        // Family checks already express applicability and the selection guard.
        // Keep their source alongside the observed strength, not as a penalty.
        foreach (var check in family.Checks)
        {
            var grade = check.State switch
            {
                FamilyCheckState.Missing => ContradictionGrade.Missing,
                FamilyCheckState.Unresolved => ContradictionGrade.Uncertain,
                FamilyCheckState.Contradictory => ContradictionGrade.Significant,
                FamilyCheckState.NotApplicable => ContradictionGrade.NotApplicable,
                _ => (ContradictionGrade?)null
            };
            if (grade is null) continue;
            var subject = exact.Identity ?? ranking.SelectedIdentity;
            var retained = exact.RetainedQuery(context, subject, ranking.Candidates.FirstOrDefault(c => c.Identity == subject));
            var matched = evidence.FirstOrDefault(e => e.Identity == subject && e.AppliesTo(retained) && check.Provenance.Contains(e.Provenance) &&
                MatchesCheck(e.State, check.State));
            if (matched is not null)
                result.Add(FromFact(matched, grade.Value, check.Requirement, family.Decision != CandidateDecision.Accept &&
                    grade != ContradictionGrade.NotApplicable));
            else
                result.Add(new(grade.Value, check.Requirement, CheckDimension(check.Requirement), family.Scope.ToString(),
                    subject, new("family-policy"), string.Join(",", check.Provenance), EvidenceReliability.Unestablished,
                    JsonSerializer.SerializeToElement(check.State.ToString()),
                    family.Decision != CandidateDecision.Accept && grade != ContradictionGrade.NotApplicable));
        }
        return result.AsReadOnly();
    }

    private static (ContradictionGrade? Grade, string Reason) CompareYear(MatchingEvidence fact, CandidateRankingContext context,
        IReadOnlyList<TemporalOccurrence> temporal, IReadOnlyList<MatchingEvidence> evidence,
        IReadOnlyList<ExactPremiereEvidence> premieres)
    {
        var requested = Number(Field(fact.Value, "Requested"));
        var observed = Number(Field(fact.Value, "Candidate"));
        if (!requested.HasValue) return (ContradictionGrade.NotApplicable, "no-work-year-comparison-requested");
        var related = temporal.Where(o => o.Value == requested.Value.ToString(CultureInfo.InvariantCulture)).ToArray();
        if (!context.ConfirmedYear.HasValue && related.Length > 0 &&
            related.All(o => o.Interpretations.All(i => i.Scope is TemporalScope.Release or TemporalScope.Edition or
                TemporalScope.Episode or TemporalScope.Programme or TemporalScope.Distribution or TemporalScope.Title)))
            return (observed.HasValue && observed != requested ? ContradictionGrade.Explained : ContradictionGrade.NotApplicable,
                "date-in-a-different-scope");
        if (!observed.HasValue) return (ContradictionGrade.Missing, "candidate-work-year-unavailable");

        var hasLexicalHypothesis = !context.ConfirmedYear.HasValue &&
            related.Any(o => o.Interpretations.Any(i => i.Role == TemporalRole.WorkYearHypothesis)) &&
            ExactIdentityPolicy.SingleWorkYear(temporal) != requested;
        if ((Field(fact.Value, "Hypothesis").ValueKind == JsonValueKind.True || hasLexicalHypothesis) &&
            fact.Identity is { } identity)
        {
            var witnesses = evidence.Where(e => e.Identity == identity && e.Provenance == "verified-catalogue-link" &&
                    e.State == EvidenceState.Concordant && e.Reliability == EvidenceReliability.Verified)
                .Select(e => e.Source.Record).Distinct().ToArray();
            var support = PremiereCorroboration.Qualify(identity, witnesses.Length == 1 ? witnesses[0] : null,
                requested.Value, temporal, premieres);
            return support switch
            {
                PremiereCorroborationState.Agrees when observed == requested => (ContradictionGrade.Corroborated, "independent-work-premiere-agrees"),
                PremiereCorroborationState.Agrees or PremiereCorroborationState.Disagrees or PremiereCorroborationState.Conflicting =>
                    (ContradictionGrade.Significant, "independent-work-premiere-conflicts"),
                _ => (ContradictionGrade.Uncertain, "work-year-hypothesis-unverified")
            };
        }

        if (fact.State == EvidenceState.Contradictory)
            return (ContradictionGrade.Significant, "candidate-work-year-incompatible");
        if (observed != requested)
            return (ContradictionGrade.Uncertain, "nearby-work-years-without-scope-explanation");
        return (null, "");
    }

    private static bool MatchesCheck(EvidenceState state, FamilyCheckState check) => check switch
    {
        FamilyCheckState.Missing => state == EvidenceState.Absent,
        FamilyCheckState.Contradictory => state == EvidenceState.Contradictory,
        FamilyCheckState.Unresolved => state is EvidenceState.NotEvaluable or EvidenceState.Observed,
        _ => false
    };
    private static ContradictionGrade RankerGrade(string code, bool strong) => strong ? ContradictionGrade.Veto :
        code is "provider-year-unavailable" or "air-date-unavailable" or "season-unavailable" or "episode-unavailable" or
            "pc-platform-unavailable" or "anime-format-unavailable" or "author-unavailable" or "print-number-unavailable" or
            "print-scope-unavailable" or "audio-artist-unavailable" ? ContradictionGrade.Missing : ContradictionGrade.Uncertain;
    private static EvidenceDimension RankerDimension(string code) =>
        code.StartsWith("pc-platform", StringComparison.Ordinal) ? EvidenceDimension.Platform :
        code.Contains("edition", StringComparison.Ordinal) ? EvidenceDimension.Edition :
        code.Contains("year", StringComparison.Ordinal) || code.Contains("date", StringComparison.Ordinal) ? EvidenceDimension.Temporal :
        code.Contains("episode", StringComparison.Ordinal) || code.Contains("season", StringComparison.Ordinal) ? EvidenceDimension.Structure :
        code.Contains("title", StringComparison.Ordinal) ? EvidenceDimension.Title :
        code.Contains("type", StringComparison.Ordinal) ? EvidenceDimension.Type : EvidenceDimension.Contradiction;
    private static string RankerScope(string code) =>
        code.StartsWith("season", StringComparison.Ordinal) ? "season" :
        code.StartsWith("episode", StringComparison.Ordinal) || code.StartsWith("air-date", StringComparison.Ordinal) ? "episode" :
        code.StartsWith("game-related", StringComparison.Ordinal) ? "related-work-or-edition" :
        code.StartsWith("game-edition", StringComparison.Ordinal) ? "game-edition" :
        code.StartsWith("pc-platform", StringComparison.Ordinal) ? "pc" : "work";
    private static EvidenceDimension CheckDimension(string check) =>
        check.Contains("season", StringComparison.Ordinal) || check.Contains("episode", StringComparison.Ordinal) ? EvidenceDimension.Structure :
        check.Contains("date", StringComparison.Ordinal) || check.Contains("year", StringComparison.Ordinal) ? EvidenceDimension.Temporal :
        check.Contains("edition", StringComparison.Ordinal) ? EvidenceDimension.Edition :
        check.Contains("platform", StringComparison.Ordinal) ? EvidenceDimension.Platform : EvidenceDimension.Identity;
    private static QualifiedContradiction FromFact(MatchingEvidence fact, ContradictionGrade grade, string reason,
        bool binding = false, EvidenceDimension? dimension = null, string? scope = null) =>
        new(grade, reason, dimension ?? fact.Dimension, scope ?? fact.Scope, fact.Identity, fact.Source,
            fact.Provenance, fact.Reliability, fact.Value, binding, fact.Query);
    private static JsonElement Field(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var field) ? field : default;
    private static int? Number(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
}
