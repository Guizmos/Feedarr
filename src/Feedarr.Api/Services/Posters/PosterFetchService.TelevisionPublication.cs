using System.Globalization;
using System.Text.RegularExpressions;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Tmdb;

namespace Feedarr.Api.Services.Posters;

public sealed partial class PosterFetchService
{
    private async Task<PosterFetchResult> PublishTvMazeV2Async(PosterFetchRoutingContext context, int showId, CancellationToken ct, bool refreshExisting = false, TmdbClient.DetailsResult? preservedDetails = null, Action<string, string?>? diagnosticStage = null, Action<Exception>? diagnosticFailure = null, CorroboratedVideoIds? acceptedIds = null)
    {
        var raw = await RunTvMazeAsync(token => _tvmaze.GetMatchingEvidenceAsync($"shows/{showId}", token, refreshExisting || context.ForceRefresh), ct).ConfigureAwait(false);
        if (raw is not { } show || TelevisionCandidates.Number(show, "id") != showId)
            throw new InvalidDataException("tvmaze_publication_identity_unavailable");
        var name = TelevisionCandidates.Text(show, "name");
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("tvmaze_publication_title_unavailable");
        show.TryGetProperty("image", out var images);
        var image = TelevisionCandidates.Text(images, "original") ?? TelevisionCandidates.Text(images, "medium");
        show.TryGetProperty("externals", out var external);
        var proof = (acceptedIds ?? CorroboratedVideoIds.Empty).Merge(CorroboratedVideoIds.FromExternal(external, tmdb: false))
            .Merge(_releases.ReadVerifiedVideoIds("tvmaze", showId.ToString(CultureInfo.InvariantCulture), "tv"));
        LogCorroboratedVideoIds(context.ReleaseId, "tvmaze", showId, proof);
        var details = preservedDetails ?? ReadTvMazePublicationDetails(show, name);
        if (!refreshExisting && await TryPublishSharedVideoPosterAsync(context, "tvmaze", showId.ToString(CultureInfo.InvariantCulture),
            null, "tv", details, ct, diagnosticStage, externalIds: proof).ConfigureAwait(false) is { } reused) return reused;
        if (string.IsNullOrWhiteSpace(image))
        {
            if (images.ValueKind == System.Text.Json.JsonValueKind.Null &&
                await TryPublishSupplementalVideoAsync(context, "tvmaze", showId, "tv", details, proof,
                    refreshExisting, diagnosticStage, ct).ConfigureAwait(false) is { } supplemental)
                return supplemental;
            return FinishVideoWithoutPoster(context, "tvmaze", showId, "tv",
                images.ValueKind == System.Text.Json.JsonValueKind.Null ? VideoPosterOutcome.Absent : VideoPosterOutcome.InvalidResponse,
                VideoPosterOutcome.NotApplicable, null, refreshExisting);
        }

        diagnosticStage?.Invoke("image_download", "tvmaze");
        var bytes = await RunTvMazeAsync(token => _tvmaze.DownloadImageAsync(image, token), ct).ConfigureAwait(false);
        if (bytes is not { Length: > 0 }) throw new InvalidDataException("tvmaze_poster_unavailable");
        var file = $"tvmaze-tv-{showId}-v2-{Guid.NewGuid():N}.jpg";
        var full = Path.Combine(PostersDirAbs, file);
        var committed = false;
        try
        {
            diagnosticStage?.Invoke("publication", null);
            await WriteAtomicAsync(full, bytes, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            _releases.PublishAcceptedVideo(context.ReleaseId, "tvmaze", showId.ToString(CultureInfo.InvariantCulture), null, "tv", image, file, details, refreshExisting: refreshExisting, externalIds: proof);
            committed = true;
        }
        finally
        {
            if (!committed)
                try { if (_releases.GetReferencedPosterFiles(new[] { file }).Count == 0) System.IO.File.Delete(full); }
                catch { /* An orphan is safer than removing a committed image. */ }
        }
        diagnosticStage?.Invoke("materialization", null);
        var pending = true;
        try
        {
            var materialized = await TryMaterializeStoreForReleaseAsync(context.ReleaseId, "tvmaze", showId.ToString(CultureInfo.InvariantCulture), file,
                bytes, full, false, null, null, ".jpg", null, ct).ConfigureAwait(false);
            pending = materialized.Status == StoreMaterializationStatus.Fail;
            _releases.ValidateMatching(context.ReleaseId);
            PosterAudit.UpdateAttemptSuccess(_releases, context.ReleaseId, "tvmaze", showId.ToString(CultureInfo.InvariantCulture), null, "original", ComputeSha256Hex(bytes));
        }
        catch (Feedarr.Api.Data.Repositories.ReleaseRepository.StaleMatchException) { throw; }
        catch (OperationCanceledException error) { pending = true; diagnosticFailure?.Invoke(error); }
        catch (Exception error) { diagnosticFailure?.Invoke(error); _logger.LogWarning("Matching V2 materialization pending releaseId={ReleaseId} exceptionType={ExceptionType}", context.ReleaseId, error.GetType().Name); }
        if (pending) diagnosticFailure?.Invoke(new IOException());
        return new(true, 200, new { ok = true, tvmazeId = showId, storePending = pending, posterFile = file, posterUrl = $"/api/posters/release/{context.ReleaseId}" }, context.SourceId) { PublicationCommitted = true };
    }
    private static TmdbClient.DetailsResult ReadTvMazePublicationDetails(System.Text.Json.JsonElement show, string name)
    {
        var summary = TelevisionCandidates.Text(show, "summary");
        return new TmdbClient.DetailsResult(name, summary is null ? null : System.Net.WebUtility.HtmlDecode(Regex.Replace(summary, "<[^>]+>", "")),
            null, show.TryGetProperty("genres", out var genres) && genres.ValueKind == System.Text.Json.JsonValueKind.Array ?
                string.Join(", ", genres.EnumerateArray().Where(g => g.ValueKind == System.Text.Json.JsonValueKind.String).Select(g => g.GetString())) : null,
            TelevisionCandidates.Text(show, "premiered"), TelevisionCandidates.Number(show, "runtime"), null, null, null, null, null);
    }
}
