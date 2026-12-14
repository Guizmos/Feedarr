using System.Globalization;
using System.Text.Json;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Categories;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Tmdb;
using Feedarr.Api.Services.Titles;
using SkiaSharp;

namespace Feedarr.Api.Services.Posters;

public sealed partial class PosterFetchService
{
    internal sealed class V3PublicationAttempt
    {
        private readonly ReleaseForPoster _snapshot;
        internal PosterFetchService Owner { get; }
        internal CandidateRankingContext? Context { get; }
        internal TitleInterpretation Title { get; }
        internal GameSearchScope? GameScope { get; }
        internal RoutingQualification? Route { get; }

        internal V3PublicationAttempt(PosterFetchService owner, ReleaseForPoster snapshot)
        {
            Owner = owner;
            _snapshot = snapshot.CopyMatchingSnapshot();
            Title = new(_snapshot.Title);
            if (!UnifiedCategoryMappings.TryParse(_snapshot.UnifiedCategory, out var category) &&
                !UnifiedCategoryMappings.TryParseKey(_snapshot.UnifiedCategory, out category)) return;
            if (category == UnifiedCategory.JeuWindows) GameScope = GameSearchScope.Read(Title.Raw);
            Route = InspectRouting(_snapshot, category, Title, GameScope);
            if (Route.Decision != "search" || _snapshot.ManualTitleOverride) return;
            if (CreateV3Context(Title, category, Route.ProviderSearchType, _snapshot.PublicationRawJson, GameScope) is { } context)
                Context = context with { Queries = Array.AsReadOnly(context.Queries.ToArray()) };
        }

        internal ReleaseForPoster CopySnapshot() => _snapshot.CopyMatchingSnapshot();
        internal string FilePrefix { get; } = $"matching-v3-{Guid.NewGuid():N}-";
    }

    // Only the decision engine can issue this capability. A FamilyDecision is
    // diagnostic data and cannot be passed back into the publication boundary.
    internal sealed class QualifiedV3Publication
    {
        private QualifiedV3Publication(V3PublicationAttempt attempt, SearchIdentity identity, string reason, string? type,
            int? tmdbId, CorroboratedVideoIds externalIds, ReleaseRepository.V3ReuseDonor? donor = null)
            => (Attempt, Identity, Reason, Type, TmdbId, ExternalIds, Donor) =
                (attempt, identity, reason, type, tmdbId, externalIds, donor);

        internal CorroboratedVideoIds ExternalIds { get; }
        internal ReleaseRepository.V3ReuseDonor? Donor { get; }

        internal static QualifiedV3Publication FromReuse(V3PublicationAttempt attempt,
            ReleaseRepository.V3ReuseDonor donor, string? type, int? tmdbId) =>
            new(attempt, donor.Identity, "versioned-local-identity-artwork-repair", type, tmdbId, donor.ExternalIds, donor);

        internal static QualifiedV3Publication? FromRss(V3PublicationAttempt attempt, SearchIdentity identity,
            CorroboratedVideoIds links, bool confirmed) => attempt.Context is { } context &&
            TryV3Identity(identity, MatchingFamilyPolicy.Scope(context.Category, context.ExpectedMediaType),
                out var type, out var tmdbId)
                ? new QualifiedV3Publication(attempt, identity, confirmed ? "qualified-rss-identity" : "rss-artwork-unconfirmed",
                    type, tmdbId, links) { ArtworkOnly = !confirmed } : null;

        private bool ArtworkOnly { get; init; }
        internal bool CanPublishIdentity => !ArtworkOnly;

        internal V3PublicationAttempt Attempt { get; }
        internal SearchIdentity Identity { get; }
        internal string Reason { get; }
        internal string? Type { get; }
        internal int? TmdbId { get; }

        internal static async Task<QualifiedV3Publication?> EvaluateAsync(V3PublicationAttempt attempt,
            ProviderSearchCandidate[] candidates, bool complete, CancellationToken ct,
            IReadOnlyList<ExactPremiereEvidence>? premieres = null, IReadOnlyList<MovieHistoryObservation>? histories = null) =>
            (await AdjudicateAsync(attempt, candidates, complete, 0, new Dictionary<EnrichmentRead, JsonElement?>(),
                null, ct, premieres, histories).ConfigureAwait(false)).Decision;

        internal static async Task<(QualifiedV3Publication? Decision, string Reason)> AdjudicateAsync(
            V3PublicationAttempt attempt, ProviderSearchCandidate[] candidates, bool complete, int requestsUsed,
            IReadOnlyDictionary<EnrichmentRead, JsonElement?> captures,
            Func<EnrichmentRead, CancellationToken, Task<JsonElement?>>? read, CancellationToken ct,
            IReadOnlyList<ExactPremiereEvidence>? premieres, IReadOnlyList<MovieHistoryObservation>? histories, CandidateRankingContext? contextOverride = null)
        {
            ct.ThrowIfCancellationRequested();
            if (!complete || (contextOverride ?? attempt.Context) is not { } context) return (null, "incomplete-candidate-coverage");
            var video = context.ExpectedMediaType is SearchMediaType.Movie or SearchMediaType.Series;
            var policy = video ? new CandidateRankingPolicy(ContextualVideoDecision: true,
                MaximumResults: context.ExpectedMediaType == SearchMediaType.Series
                    ? TelevisionCandidates.ProjectionLimit(context, candidates) : new CandidateRankingPolicy().MaximumResults) : null;
            var execution = await AdaptiveEnrichmentExecutor.ExecuteAsync(attempt.Title, context, candidates,
                complete, requestsUsed, captures, read, ct, premieres: premieres, movieHistories: histories,
                policy: policy, routing: attempt.Route, includeTitleSegments: false).ConfigureAwait(false);
            if (execution.Decision is not { Decision: CandidateDecision.Accept, Identity: { } identity } decision ||
                !TryV3Identity(identity, decision.Scope, out var type, out var tmdbId)) return (null, execution.StopReason);
            var ids = CorroboratedVideoIds.FromAccepted(execution.Candidates.Where(c => c.Identity == identity)
                .SelectMany(c => c.KnownExternalIdentities ?? []));
            foreach (var history in execution.MovieHistories.Where(h => h.Identity == identity))
                ids = ids.Merge(CorroboratedVideoIds.From(history.ImdbId, null));
            return ids.Conflict ? (null, "conflicting-provider-records") :
                (new(attempt, identity, decision.Reason, type, tmdbId, ids), decision.Reason);
        }
    }

    private static CandidateRankingContext? CreateV3Context(TitleInterpretation title, UnifiedCategory category, string? route,
        string? rawJson, GameSearchScope? gameScope)
    {
        var raw = title.Raw;
        switch (category)
        {
            case UnifiedCategory.Anime: return JikanCandidateAdapter.Context(raw);
            case UnifiedCategory.JeuWindows: return GameCandidateAdapter.Context(raw, title, gameScope);
            case UnifiedCategory.Audio:
                var (artist, audioTitle) = ParseAudioQuery(raw);
                return AudioCandidateAdapter.Context(raw, artist, audioTitle);
            case UnifiedCategory.Book or UnifiedCategory.Comic:
                var (author, printTitle) = category == UnifiedCategory.Book ? ParseBookQuery(raw) :
                    (null, title.Read(category).Parsed.TitleClean ?? raw);
                var isbn = category == UnifiedCategory.Book ? TryExtractIsbn(raw) : null;
                if (isbn is not null) printTitle = printTitle.Replace(isbn, "", StringComparison.Ordinal).Trim();
                return PrintCandidateAdapter.Context(raw, category, printTitle, author, isbn, title);
        }

        var rss = RssMatchingEvidence.Read(rawJson);
        if (route == "tv")
        {
            var parsed = TelevisionSearchInput.Parse(title);
            return new(TelevisionSearchInput.Queries(title), category, SearchMediaType.Series,
                Season: parsed.Season, Episode: parsed.Episode, AirDate: parsed.AirDate, RssEvidence: rss);
        }
        if (route == "movie")
            return new(SearchCandidateGenerator.Generate(new(raw, category == UnifiedCategory.Autre ? UnifiedCategory.Film : category), title),
                category, SearchMediaType.Movie, RssEvidence: rss);
        return null;
    }

    internal sealed record V3PosterMaterial(SearchIdentity Identity, TmdbClient.DetailsResult Details,
        string PosterPath, byte[] Bytes, AnimeEvidence? Anime = null, int? FanartId = null, string? GameArtworkOwner = null);

    internal sealed record V3PublicationResult(string Status, string? PosterFile = null);

    // Captured before collection for the selected V3 route and the isolated test entry point.
    internal V3PublicationAttempt? CaptureV3Publication(long id) =>
        _releases.GetForV3Publication(id) is { } snapshot ? new(this, snapshot) : null;

    internal async Task<V3PublicationResult> PublishV3Async(V3PublicationAttempt attempt, QualifiedV3Publication? decision,
        Func<SearchIdentity, CancellationToken, Task<V3PosterMaterial?>> materialize, CancellationToken ct, bool rssArtworkOnly = false)
    {
        ct.ThrowIfCancellationRequested();
        if (decision is null || !ReferenceEquals(decision.Attempt, attempt) || !ReferenceEquals(attempt.Owner, this))
            return new("inadmissible");

        rssArtworkOnly |= !decision.CanPublishIdentity;
        var (identity, type, tmdbId) = (decision.Identity, decision.Type, decision.TmdbId);
        var snapshot = attempt.CopySnapshot();
        try
        {
            _releases.ValidateV3Publication(snapshot);
            var material = await materialize(identity, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (material is null || material.Identity != identity || material.Bytes is not { Length: > 0 } ||
                string.IsNullOrWhiteSpace(material.PosterPath) ||
                (identity.Provider == "jikan" && material.Anime?.Identity != identity))
                return new("material-unavailable");

            var ids = decision.ExternalIds.Merge(material.Details.ExternalIds);
            if (ids.Conflict) return new("conflicting-provider-records");
            // The donor's links constrain repair. Only links observed again
            // in the selected material can be persisted on the target.
            var publicationIds = decision.Donor is null ? ids : material.Details.ExternalIds;
            var bytes = material.Bytes.ToArray();
            string extension;
            try
            {
                extension = PosterImageWriter.Validate(bytes, ct) switch
                {
                    SKEncodedImageFormat.Jpeg => ".jpg",
                    SKEncodedImageFormat.Png => ".png",
                    SKEncodedImageFormat.Webp => ".webp",
                    _ => throw new InvalidDataException("Unsupported poster format.")
                };
            }
            catch (InvalidDataException)
            {
                return new("artwork-format-rejected");
            }
            using var flatCache = await _releases.PosterLifecycle.EnterFlatCacheAsync(ct).ConfigureAwait(false);
            using var publication = await _releases.PosterLifecycle.EnterPublicationAsync(ct).ConfigureAwait(false);
            _releases.ValidateV3Publication(snapshot);
            Directory.CreateDirectory(PostersDirAbs);
            if (!PosterPathResolver.IsUnlinkedPath(PostersDirAbs)) throw new IOException("Unsafe poster root.");
            var file = $"{attempt.FilePrefix}{Guid.NewGuid():N}{extension}";
            var full = Path.Combine(PostersDirAbs, file);
            var committed = false;
            try
            {
                await WriteAtomicAsync(full, bytes, ct, validated: true).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (rssArtworkOnly)
                    _releases.PublishV3RssArtwork(snapshot, file, ComputeSha256Hex(bytes), ct);
                else
                    _releases.PublishAcceptedVideo(snapshot.Id, identity.Provider, identity.Id, tmdbId, type,
                    material.PosterPath, file, material.Details, material.Anime,
                    externalIds: publicationIds is { HasProof: true } ? publicationIds : null,
                    artwork: material.FanartId is { } fanartId
                        ? new("fanart", fanartId.ToString(CultureInfo.InvariantCulture), ComputeSha256Hex(bytes))
                        : material.GameArtworkOwner is { } parentId ? new("igdb", parentId, ComputeSha256Hex(bytes)) : null,
                    v3: new(snapshot, identity, ComputeSha256Hex(bytes), ct, decision.Donor, RepairArtwork: decision.Donor is not null));
                committed = true;
            }
            finally
            {
                if (!committed)
                {
                    try { _releases.DeleteHistoryPosterIfUnreferenced(file, () => File.Delete(full)); }
                    catch { /* An uncertain commit must keep any possibly referenced bytes. */ }
                }
            }

            _logger.LogInformation("Matching V3 publication releaseId={ReleaseId} identity={Identity} reason={Reason} poster={PosterFile}",
                snapshot.Id, identity, rssArtworkOnly ? "rss-artwork-unconfirmed" : decision.Reason, file);
            return new(rssArtworkOnly ? "rss-fallback" : "committed", file);
        }
        catch (ReleaseRepository.StaleMatchException)
        {
            ct.ThrowIfCancellationRequested();
            // Match the publisher's acquisition order. Hold both leases across
            // digest verification and the final SQLite observation.
            using var flatCache = await _releases.PosterLifecycle.EnterFlatCacheAsync(ct).ConfigureAwait(false);
            using var publication = await _releases.PosterLifecycle.EnterPublicationAsync(ct).ConfigureAwait(false);
            var current = _releases.GetForV3Publication(snapshot.Id);
            if (!rssArtworkOnly && IsV3Receipt(snapshot, current, decision) && current!.PosterFile is { } file &&
                await VerifyV3ReceiptPosterAsync(file, current.PosterHash, ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var latest = _releases.GetForV3Publication(snapshot.Id);
                // This statement is the acknowledgement's linearization point
                // against manual corrections and reference rewrites in SQLite.
                if (IsV3Receipt(snapshot, latest, decision) && latest!.PosterFile == file &&
                    latest.PosterHash == current.PosterHash && latest.PosterPath == current.PosterPath)
                    return new("already-committed", file);
            }
            return new("stale");
        }
    }

    private static bool IsV3Receipt(ReleaseForPoster expected, ReleaseForPoster? current, QualifiedV3Publication decision) =>
        current is not null && MatchesV3Receipt(expected, current) && current.PublicationOwnsFlatReference && current.PublicationSourceEnabled &&
        current.ExtSnapshotVersion == 1 && current.ExtProvider == decision.Identity.Provider && current.ExtProviderId == decision.Identity.Id &&
        current.PosterProvider == decision.Identity.Provider && current.PosterProviderId == decision.Identity.Id &&
        current.TmdbMediaType == decision.Type && current.TmdbId == decision.TmdbId &&
        current.PosterFile is { } file && file.StartsWith(decision.Attempt.FilePrefix, StringComparison.Ordinal);

    private async Task<bool> VerifyV3ReceiptPosterAsync(string file, string? hash, CancellationToken ct)
    {
        if (hash is null || !new PosterPathResolver(PostersDirAbs).TryResolvePosterFile(file, out var full)) return false;
        try
        {
            return _fileStore.Exists(full) && PosterPathResolver.IsUnlinkedPath(full, PostersDirAbs) &&
                ComputeSha256Hex(await File.ReadAllBytesAsync(full, ct).ConfigureAwait(false)) == hash;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool MatchesV3Receipt(ReleaseForPoster expected, ReleaseForPoster current) =>
        expected.ReleaseGuid == current.ReleaseGuid && expected.SourceId == current.SourceId &&
        expected.IsDirectRss == current.IsDirectRss && expected.PublicationRawJson == current.PublicationRawJson &&
        expected.EntityId == current.EntityId && expected.MatchRevision == current.MatchRevision &&
        expected.Title == current.Title && expected.TitleClean == current.TitleClean && expected.Year == current.Year &&
        expected.UnifiedCategory == current.UnifiedCategory && expected.Season == current.Season && expected.Episode == current.Episode &&
        expected.CategoryId == current.CategoryId && expected.StdCategoryId == current.StdCategoryId &&
        expected.SpecCategoryId == current.SpecCategoryId && expected.CategoryIds == current.CategoryIds &&
        !current.ManualTitleOverride && current.ManualMatchProvider is null && current.ManualMatchId is null;

    private static bool TryV3Identity(SearchIdentity identity, FamilyMediaScope scope, out string? type, out int? tmdbId)
    {
        type = null;
        tmdbId = null;
        if (string.IsNullOrWhiteSpace(identity.Id) || identity.Id != identity.Id.Trim()) return false;
        switch (identity.Provider, identity.MediaType, scope)
        {
            case ("tmdb", SearchMediaType.Movie, FamilyMediaScope.Film or FamilyMediaScope.UnitaryShow):
            case ("tmdb" or "tvmaze", SearchMediaType.Series, FamilyMediaScope.Series or FamilyMediaScope.Programme or FamilyMediaScope.RecurringShow):
                if (!int.TryParse(identity.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
                    id <= 0 || identity.Id != id.ToString(CultureInfo.InvariantCulture)) return false;
                type = identity.MediaType == SearchMediaType.Movie ? "movie" : "tv";
                if (identity.Provider == "tmdb") tmdbId = id;
                return true;
            case ("igdb" or "rawg", SearchMediaType.Game, FamilyMediaScope.Game):
            case ("jikan", SearchMediaType.Anime, FamilyMediaScope.Anime):
            case ("theaudiodb" or "musicbrainz", SearchMediaType.Audio, FamilyMediaScope.Audio):
            case ("googlebooks" or "openlibrary", SearchMediaType.Book, FamilyMediaScope.Print):
            case ("comicvine", SearchMediaType.Comic, FamilyMediaScope.Comic):
                return true;
            default:
                return false;
        }
    }
}
