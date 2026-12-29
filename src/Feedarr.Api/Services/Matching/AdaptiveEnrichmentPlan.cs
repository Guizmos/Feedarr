using System.Globalization;
using System.Text.Json;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Services.Matching;

internal enum EnrichmentDisposition { Protected, Resolved, CoverageInsufficient, DefinitiveContradiction, PotentiallyResolvable, EvidenceUnavailable }
internal enum EnrichmentCapability { TelevisionProgramme, TelevisionEpisode, IndependentTelevisionPremiere, MovieReleaseHistory, MovieAliases, AnimeDetails, GameProjection, AudioProjection, PrintProjection, ReleaseDiscriminator }
internal enum EnrichmentPriority { DiscriminatingScope, OwnedTitle }
internal enum EnrichmentState { Proposed, CaptureUnavailable, AlreadyAttempted, ContradictoryCapture, BudgetUnavailable, RivalEvidenceUnavailable, NoExistingProof }
internal enum EnrichmentAttemptOutcome { Insufficient, Unavailable, Contradictory, Observed }

internal sealed record EnrichmentKey(SearchIdentity Identity, EnrichmentCapability Capability, string Scope);
internal sealed record EnrichmentAttempt(EnrichmentKey Key, EnrichmentAttemptOutcome Outcome);
internal sealed record EnrichmentReplayState(IReadOnlyList<EnrichmentAttempt>? Attempts = null,
    IReadOnlyList<EnrichmentKey>? AvailableProjections = null, int? RemainingLogicalRequests = null);
internal sealed record EnrichmentNeed(EnrichmentKey Key, EnrichmentPriority Priority, EnrichmentState State,
    IReadOnlyList<string> MissingProofs, string ReevaluateWhen);
internal sealed record EnrichmentBudget(int? ExistingIdentityLimit, int? ExistingLogicalLimit, int? KnownRemainingLogicalRequests);
internal sealed record AdaptiveEnrichmentPlan(EnrichmentDisposition Disposition, string Reason,
    SearchIdentity? Identity, IReadOnlyList<SearchIdentity> Rivals, IReadOnlyList<SearchIdentity> Excluded,
    IReadOnlyList<EnrichmentNeed> Needs, EnrichmentBudget Budget);

// A plan describes gaps in the frozen evidence. It does not collect results,
// reserve requests, change decisions, or treat a request as a corroboration.
internal static class AdaptiveEnrichmentPlanner
{
    internal static AdaptiveEnrichmentPlan Create(TitleInterpretation title, CandidateRankingContext context,
        IReadOnlyList<ProviderSearchCandidate> candidates, bool complete, CandidateRankingResult ranking,
        ExactIdentityDecision exact, FamilyDecision family, IReadOnlyList<MatchingEvidence> evidence,
        IReadOnlyList<ExactPremiereEvidence>? premieres = null, EnrichmentReplayState? state = null,
        IReadOnlyList<MovieHistoryObservation>? movieHistories = null)
    {
        state ??= new();
        var budget = ExistingBudget(context, candidates, state.RemainingLogicalRequests);
        AdaptiveEnrichmentPlan Stop(EnrichmentDisposition disposition, string reason, SearchIdentity? identity = null) =>
            new(disposition, reason, identity, [], [], [], budget);

        if (exact.Outcome == ExactIdentityOutcome.PreserveExisting || ranking.PreserveExisting)
            return Stop(EnrichmentDisposition.Protected, "existing-identity-or-lock-preserved", context.EstablishedIdentity);
        if (!complete || ranking.Reasons.Contains("provider-result-limit-exceeded"))
            return new(EnrichmentDisposition.CoverageInsufficient, "candidate-coverage-required", null,
                candidates.Select(row => Canonical(row.Identity)).Distinct().OrderBy(id => id.Provider, StringComparer.Ordinal)
                    .ThenBy(id => id.MediaType).ThenBy(id => id.Id, StringComparer.Ordinal).ToArray(), [], [], budget);
        if (family.Decision == CandidateDecision.Accept)
            return Stop(EnrichmentDisposition.Resolved, "identity-already-resolved", family.Identity);
        if (exact.Reason is "conflicting-provider-records" or "conflicting-work-years" or "exact-type-or-work-year-mismatch" ||
            context.RssEvidence is { ConflictingClaims: true } ||
            family.Checks.Any(c => c.Requirement is "qualified-video-route" or "verified-original-year" &&
                c.State == FamilyCheckState.Contradictory))
            return Stop(EnrichmentDisposition.DefinitiveContradiction, exact.Outcome == ExactIdentityOutcome.Abstain ? exact.Reason : family.Reason);

        if (candidates.Count == 0 && context.ExpectedMediaType is SearchMediaType.Movie or SearchMediaType.Series)
            return Stop(EnrichmentDisposition.EvidenceUnavailable, "no-video-candidates-in-covered-search");

        var pool = candidates.GroupBy(c => Canonical(c.Identity)).OrderBy(g => g.Key.Provider, StringComparer.Ordinal)
            .ThenBy(g => g.Key.MediaType).ThenBy(g => g.Key.Id, StringComparer.Ordinal).ToArray();
        var compared = exact.Homonyms?.Identities;
        if (compared?.Any(i => i.Reason == "shared-identity-claim") == true)
            return new(EnrichmentDisposition.DefinitiveContradiction, "identity-ownership-conflict", null,
                compared.Select(i => i.Identity).ToArray(), [], [], budget);
        var excludedByExact = compared?.Where(i => i.Standing == HomonymStanding.Excluded).Select(i => i.Identity).ToHashSet() ?? [];
        var contenders = exact.Contenders?.ToHashSet();
        var excluded = new List<SearchIdentity>();
        var rivals = new List<SearchIdentity>();
        var needs = new List<EnrichmentNeed>();
        var missingRelatedGame = false;
        var temporal = title.Read(context.Category).Temporal;
        var workYear = context.ConfirmedYear ?? ExactIdentityPolicy.SingleWorkYear(temporal);
        var premiereYear = workYear ?? HomonymPolicy.SingleHypothesis(temporal);
        foreach (var group in pool)
        {
            var id = group.Key;
            var rows = group.ToArray();
            var assessed = ranking.Candidates.FirstOrDefault(c => c.Identity == id);
            var query = exact.RetainedQuery(context, id, assessed);
            var facts = evidence.Where(e => e.Identity == id && e.AppliesTo(query)).ToArray();
            if (excludedByExact.Contains(id) || id.MediaType != context.ExpectedMediaType ||
                assessed?.Contradictions.Any(veto => Definitive(veto, id, facts, context, rows)) == true ||
                facts.Any(f => f.Provenance is "television-verified-season" or "television-verified-episode" &&
                    f.State == EvidenceState.Contradictory && f.Reliability == EvidenceReliability.Verified))
            {
                excluded.Add(id);
                continue;
            }
            if (contenders is { Count: > 0 } && !contenders.Contains(id)) continue;

            rivals.Add(id);
            missingRelatedGame |= rows.Any(r => r.Game?.Identity == r.Identity &&
                r.Game.RelatedIdentities.Any(link => !r.Game.RelationWasRead(link) && !pool.Any(g => g.Key == Canonical(link))));

            switch (id.MediaType)
            {
                case SearchMediaType.Series when id.Provider is "tmdb" or "tvmaze":
                    PlanTelevision(context, id, rows, facts, premiereYear, premieres ?? [], needs);
                    break;
                case SearchMediaType.Movie when id.Provider == "tmdb":
                    if (movieHistories?.Any(history => history.Identity == id && history.OriginalYear.HasValue) != true &&
                        workYear.HasValue && (contenders is { Count: > 1 } || rows.All(r => r.Year is null) ||
                        family.Checks.Any(c => c.Requirement == "original-year-or-release-identity" && c.State != FamilyCheckState.Satisfied)))
                        Add(needs, id, EnrichmentCapability.MovieReleaseHistory, "original-release", EnrichmentPriority.DiscriminatingScope,
                            ["verify-first-original-release-and-separate-local-reissues"]);
                    else if (!OwnsMatchingTitle(facts) && rows.Any(r => SearchCandidateRanker.CanGainMovieTitleEvidence(context, r)))
                        Add(needs, id, EnrichmentCapability.MovieAliases, "work-title", EnrichmentPriority.OwnedTitle, ["owned-official-alias"]);
                    break;
                case SearchMediaType.Anime when id.Provider == "jikan":
                    if ((context.Season.HasValue || context.Episode.HasValue) &&
                        !Concordant(facts, "anime-evidence") || rows.Any(r => r.Anime?.AlternativeIdentityUnverified == true))
                        Add(needs, id, EnrichmentCapability.AnimeDetails, EpisodeScope(context), EnrichmentPriority.DiscriminatingScope,
                            ["qualified-format-season-episode-or-alternative-relation"]);
                    break;
                case SearchMediaType.Game:
                    if (family.Checks.Any(c => c.Requirement == "game-edition-context" && c.State != FamilyCheckState.Satisfied))
                    {
                        Add(needs, id, EnrichmentCapability.ReleaseDiscriminator, "release-edition", EnrichmentPriority.DiscriminatingScope,
                            ["qualified-edition-in-release-context"], EnrichmentState.NoExistingProof);
                        break;
                    }
                    var gameProofs = new List<string>();
                    if (!Concordant(facts, "game-evidence-pc")) gameProofs.Add("verified-pc-platform");
                    if (context.GameEdition is not null && !Concordant(facts, "game-effective-edition"))
                        gameProofs.Add("commercial-edition-or-standalone-content");
                    if (gameProofs.Count > 0)
                        Add(needs, id, EnrichmentCapability.GameProjection, "platform-and-edition", EnrichmentPriority.DiscriminatingScope, gameProofs.ToArray());
                    break;
                case SearchMediaType.Audio:
                    if (string.IsNullOrWhiteSpace(context.AudioArtist))
                    {
                        Add(needs, id, EnrichmentCapability.ReleaseDiscriminator, "release-artist", EnrichmentPriority.DiscriminatingScope,
                            ["artist-in-release-context"], EnrichmentState.NoExistingProof);
                        break;
                    }
                    if (!Concordant(facts, "audio-evidence-artist") || !HasValue(facts, "audio-evidence-kind"))
                        Add(needs, id, EnrichmentCapability.AudioProjection, "artist-and-publication", EnrichmentPriority.DiscriminatingScope,
                            ["verified-artist-and-publication-form"]);
                    break;
                case SearchMediaType.Book or SearchMediaType.Comic:
                    if (context.PrintAuthor is null && context.PrintIsbn is null && context.PrintNumber is null)
                    {
                        Add(needs, id, EnrichmentCapability.ReleaseDiscriminator, "release-print-identity", EnrichmentPriority.DiscriminatingScope,
                            ["author-isbn-or-issue-in-release-context"], EnrichmentState.NoExistingProof);
                        break;
                    }
                    var printProofs = family.Checks.Where(c => c.State is FamilyCheckState.Missing or FamilyCheckState.Unresolved)
                        .Select(c => c.Requirement).ToArray();
                    if (printProofs.Length > 0 || !HasValue(facts, "print-evidence-scope"))
                        Add(needs, id, EnrichmentCapability.PrintProjection, "work-edition-or-issue", EnrichmentPriority.DiscriminatingScope,
                            printProofs.Length > 0 ? printProofs : ["catalogue-scope"]);
                    break;
            }
        }

        if (missingRelatedGame)
            return new(EnrichmentDisposition.CoverageInsufficient, "related-game-outside-observed-pool", null,
                rivals.AsReadOnly(), excluded.AsReadOnly(), [], budget);
        if (rivals.Count == 0 && excluded.Count > 0)
            return new(EnrichmentDisposition.DefinitiveContradiction, "all-observed-identities-excluded",
                null, [], excluded.AsReadOnly(), [], budget);

        if (needs.Count == 0)
            foreach (var id in rivals)
                Add(needs, id, EnrichmentCapability.ReleaseDiscriminator, "work-identity", EnrichmentPriority.DiscriminatingScope,
                    ["independent-discriminator-not-available-in-current-projections"], EnrichmentState.NoExistingProof);

        var scoped = needs.OrderBy(n => n.Priority).ThenBy(n => n.Key.Identity.Provider, StringComparer.Ordinal)
            .ThenBy(n => n.Key.Identity.Id, StringComparer.Ordinal).ThenBy(n => n.Key.Capability)
            .Select(n => ApplyCaptureState(n, state, n.Key.Capability == EnrichmentCapability.GameProjection &&
                candidates.Any(row => row.Game?.Identity == n.Key.Identity))).ToArray();
        if (rivals.Count > 1)
        {
            var stalled = scoped.Where(n => n.State is EnrichmentState.AlreadyAttempted or EnrichmentState.ContradictoryCapture
                or EnrichmentState.CaptureUnavailable).Select(ProofPath).ToHashSet();
            // The same discriminator must be assessable for all its remaining
            // rivals. Another independent path may still resolve the collision.
            scoped = scoped.Select(n => n.State == EnrichmentState.Proposed && stalled.Contains(ProofPath(n))
                ? n with { State = EnrichmentState.RivalEvidenceUnavailable } : n).ToArray();
        }
        var requestNeeds = scoped.Where(n => n.State == EnrichmentState.Proposed && !CaptureOnly(n.Key.Capability)).ToArray();
        var aliasOnlyTelevision = requestNeeds.Count(n => n.Key.Capability == EnrichmentCapability.TelevisionProgramme &&
            n.Priority == EnrichmentPriority.OwnedTitle);
        var overBudget = requestNeeds.Length > 0 && (
            budget.ExistingIdentityLimit is { } identityLimit && rivals.Count > identityLimit ||
            budget.ExistingLogicalLimit is { } limit && requestNeeds.Length > limit ||
            budget.KnownRemainingLogicalRequests is { } remaining && requestNeeds.Length > remaining ||
            aliasOnlyTelevision > TelevisionCandidates.AliasFallbackLimit);
        if (overBudget)
            scoped = scoped.Select(n => n.State == EnrichmentState.Proposed && !CaptureOnly(n.Key.Capability)
                ? n with { State = EnrichmentState.BudgetUnavailable } : n).ToArray();

        var hasProposal = scoped.Any(n => n.State == EnrichmentState.Proposed);
        return new(hasProposal ? EnrichmentDisposition.PotentiallyResolvable : EnrichmentDisposition.EvidenceUnavailable,
            hasProposal ? "replay-only-after-new-scoped-evidence" : overBudget ? "existing-budget-insufficient" :
                scoped.Length > 0 ? "proof-unavailable-or-attempt-exhausted" : "no-supported-discriminating-enrichment",
            exact.Homonyms?.Preferred ?? ranking.SelectedIdentity ?? (rivals.Count == 1 ? rivals[0] : null),
            rivals.AsReadOnly(), excluded.AsReadOnly(), scoped, budget);
    }

    private static void PlanTelevision(CandidateRankingContext context, SearchIdentity id, ProviderSearchCandidate[] rows,
        IReadOnlyList<MatchingEvidence> facts, int? year, IReadOnlyList<ExactPremiereEvidence> premieres, List<EnrichmentNeed> needs)
    {
        var scopeProofs = new List<string>();
        if (context.Season.HasValue && !Concordant(facts, "television-verified-season")) scopeProofs.Add("verified-season");
        if (context.Episode.HasValue && !Concordant(facts, "television-verified-episode")) scopeProofs.Add("verified-episode");
        if (context.AirDate is not null && !Concordant(facts, "television-air-date")) scopeProofs.Add("verified-broadcast-date");
        var programmeProofs = new List<string>();
        var programmeRequiredForEpisode = scopeProofs.Count > 0 && rows.All(r => r.Television?.Identity != r.Identity);
        if (programmeRequiredForEpisode) programmeProofs.Add("verified-programme-before-episode-lookup");
        else if (scopeProofs.Count > 0)
            Add(needs, id, EnrichmentCapability.TelevisionEpisode, EpisodeScope(context), EnrichmentPriority.DiscriminatingScope, scopeProofs.ToArray());

        var hasProgrammeIdentity = OwnsMatchingTitle(facts) || Concordant(facts, "matching-context-identity") ||
            Concordant(facts, "rss-id-and-synopsis");
        if (!hasProgrammeIdentity) programmeProofs.Add("owned-programme-title");
        if (year.HasValue && !HomonymPolicy.IndependentYear(id, rows, premieres).HasValue)
        {
            var links = facts.Where(e => e.Provenance == "verified-catalogue-link" && e.State == EvidenceState.Concordant &&
                e.Reliability == EvidenceReliability.Verified).Select(e => e.Source.Record).Distinct().ToArray();
            if (links is [var witness] && witness is not null)
            {
                var known = PremiereCorroboration.ObservedYears(id, witness, premieres);
                Add(needs, id, EnrichmentCapability.IndependentTelevisionPremiere, "work-premiere",
                    EnrichmentPriority.DiscriminatingScope, ["independent-first-air-year"],
                    known.Length == 0 ? EnrichmentState.Proposed : EnrichmentState.ContradictoryCapture);
            }
            else programmeProofs.Add("verified-catalogue-link-and-premiere");
        }
        if (programmeProofs.Count > 0)
            Add(needs, id, EnrichmentCapability.TelevisionProgramme, "programme", year.HasValue || programmeRequiredForEpisode ?
                EnrichmentPriority.DiscriminatingScope : EnrichmentPriority.OwnedTitle, programmeProofs.ToArray());
    }

    private static bool Definitive(CandidateContradiction veto, SearchIdentity id, IReadOnlyList<MatchingEvidence> facts,
        CandidateRankingContext context, IReadOnlyList<ProviderSearchCandidate> rows)
    {
        if (!veto.IsStrong) return false;
        if (veto.Code == "title-similarity-insufficient" && id.MediaType is SearchMediaType.Movie or SearchMediaType.Series)
            return false; // Existing owner-bound alias enrichment can repair this.
        return veto.Code switch
        {
            "game-edition-mismatch" or "pc-platform-mismatch" => rows.All(row => GameRivalScope.Incompatible(context, row)),
            "audio-release-type-mismatch" => HasValue(facts, "audio-evidence-kind"),
            "audio-edition-mismatch" => HasValue(facts, "audio-evidence-edition"),
            "print-scope-mismatch" => HasValue(facts, "print-evidence-scope"),
            "print-edition-mismatch" => HasValue(facts, "print-evidence-edition"),
            _ => true
        };
    }

    private static bool OwnsMatchingTitle(IReadOnlyList<MatchingEvidence> facts) =>
        facts.Any(f => f.Provenance == "ranker-title-comparison" && f.State == EvidenceState.Concordant &&
            (Property(f.Value, "Official").ValueKind == JsonValueKind.String || Property(f.Value, "Compound").ValueKind == JsonValueKind.Object));
    private static bool Concordant(IReadOnlyList<MatchingEvidence> facts, string provenance) =>
        facts.Any(f => f.Provenance == provenance && f.State == EvidenceState.Concordant && f.Reliability >= EvidenceReliability.Qualified) &&
        !facts.Any(f => f.Provenance == provenance && f.State == EvidenceState.Contradictory);
    private static bool HasValue(IReadOnlyList<MatchingEvidence> facts, string provenance) =>
        facts.Any(f => f.Provenance == provenance && Property(f.Value, "Observed").ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null));
    private static JsonElement Property(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) ? property : default;

    private static void Add(List<EnrichmentNeed> needs, SearchIdentity id, EnrichmentCapability capability, string scope,
        EnrichmentPriority priority, string[] proof, EnrichmentState state = EnrichmentState.Proposed) =>
        needs.Add(new(new(id, capability, scope), priority, state, proof, capability switch
        {
            EnrichmentCapability.TelevisionProgramme => "owner-verified-programme-facts-or-qualified-independent-link",
            EnrichmentCapability.TelevisionEpisode => "verified-requested-season-episode-or-date",
            EnrichmentCapability.IndependentTelevisionPremiere => "same-scope-premiere-from-the-verified-witness",
            EnrichmentCapability.MovieReleaseHistory => "qualified-original-release-history-for-plausible-rivals",
            EnrichmentCapability.MovieAliases => "new-title-with-verified-owner",
            EnrichmentCapability.AnimeDetails => "verified-format-episode-or-related-identity",
            EnrichmentCapability.ReleaseDiscriminator => "new-independent-release-identity-or-same-scope-evidence",
            _ => "new-facts-from-an-existing-captured-projection"
        }));

    private static EnrichmentNeed ApplyCaptureState(EnrichmentNeed need, EnrichmentReplayState state, bool projectionRead)
    {
        if (need.State != EnrichmentState.Proposed) return need;
        var outcomes = (state.Attempts ?? []).Where(a => SameKey(a.Key, need.Key)).Select(a => a.Outcome).ToArray();
        if (outcomes.Length > 0)
            return need with { State = outcomes.Contains(EnrichmentAttemptOutcome.Contradictory) ?
                EnrichmentState.ContradictoryCapture : EnrichmentState.AlreadyAttempted };
        return CaptureOnly(need.Key.Capability) && !(state.AvailableProjections ?? []).Any(key => SameKey(key, need.Key)) ?
            need with { State = projectionRead ? EnrichmentState.NoExistingProof : EnrichmentState.CaptureUnavailable } : need;
    }

    private static EnrichmentCapability ProofPath(EnrichmentNeed need) =>
        need.Key.Capability == EnrichmentCapability.TelevisionProgramme &&
        need.MissingProofs.Contains("verified-catalogue-link-and-premiere") ? EnrichmentCapability.IndependentTelevisionPremiere :
        need.Key.Capability == EnrichmentCapability.TelevisionProgramme &&
        need.MissingProofs.Contains("verified-programme-before-episode-lookup") ? EnrichmentCapability.TelevisionEpisode :
        need.Key.Capability;

    private static bool CaptureOnly(EnrichmentCapability capability) =>
        capability is EnrichmentCapability.GameProjection or EnrichmentCapability.AudioProjection or EnrichmentCapability.PrintProjection;
    private static bool SameKey(EnrichmentKey left, EnrichmentKey right) =>
        Canonical(left.Identity) == right.Identity && left.Capability == right.Capability && left.Scope == right.Scope;
    private static SearchIdentity Canonical(SearchIdentity identity)
    {
        var (provider, type, id) = SearchCandidateRanker.Key(identity);
        return new(provider, type, id);
    }
    private static string EpisodeScope(CandidateRankingContext context) => string.Create(CultureInfo.InvariantCulture,
        $"season={context.Season};episode={context.Episode};date={context.AirDate}");

    private static EnrichmentBudget ExistingBudget(CandidateRankingContext context, IReadOnlyList<ProviderSearchCandidate> pool, int? remaining)
    {
        if (context.ExpectedMediaType == SearchMediaType.Series)
        {
            var extended = TelevisionCandidates.ProjectionLimit(context, pool) == TelevisionCandidates.ExtendedCandidates;
            return new(extended ? TelevisionCandidates.ExtendedEvidence : TelevisionCandidates.NormalEvidence,
                extended ? TelevisionCandidates.LogicalRequestLimit : TelevisionCandidates.NormalLogicalRequestLimit, remaining);
        }
        return context.ExpectedMediaType switch
        {
            SearchMediaType.Movie => new(MovieTitleCandidates.MaximumIdentities, VideoSearchCollector.MaximumPages, remaining),
            SearchMediaType.Anime => new(JikanCandidateAdapter.MaximumEvidenceIdentities, JikanCandidateAdapter.LogicalRequestLimit, remaining),
            _ => new(null, null, remaining)
        };
    }
}
