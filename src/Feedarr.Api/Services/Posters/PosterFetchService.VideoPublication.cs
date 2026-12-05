using System.Globalization;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Tmdb;

namespace Feedarr.Api.Services.Posters;

public sealed partial class PosterFetchService
{
    private async Task<PosterFetchResult> PublishVideoV2Async(PosterFetchRoutingContext context,
        TmdbClient.SearchResult selected, CancellationToken ct, bool refreshExisting = false, TmdbClient.DetailsResult? preservedDetails = null, Action<string, string?>? diagnosticStage = null, Action<Exception>? diagnosticFailure = null, CorroboratedVideoIds? acceptedIds = null)
    {
        var id = context.ReleaseId;
        var type = selected.MediaType == "tv" ? "tv" : "movie";
        // No business mutation before all mandatory network work completes. Response IDs must agree,
        // not merely the requested URL; missing fields stay null, never inherited from another work.
        var details = preservedDetails ?? await RunTmdbAsync(token => type == "tv" ? _tmdb.GetTvPublicationDetailsAsync(selected.TmdbId, token, refreshExisting || context.ForceRefresh) : _tmdb.GetMoviePublicationDetailsAsync(selected.TmdbId, token, refreshExisting || context.ForceRefresh), ct).ConfigureAwait(false);
        if (details is null) throw new InvalidDataException("tmdb_details_unavailable");
        var proof = (acceptedIds ?? CorroboratedVideoIds.Empty).Merge(details.ExternalIds)
            .Merge(_releases.ReadVerifiedVideoIds("tmdb", selected.TmdbId.ToString(CultureInfo.InvariantCulture), type));
        if (!refreshExisting && await TryPublishSharedVideoPosterAsync(context, "tmdb", selected.TmdbId.ToString(CultureInfo.InvariantCulture),
            selected.TmdbId, type, details, ct, diagnosticStage, externalIds: proof).ConfigureAwait(false) is { } reused) return reused;
        var preferredImage = await RunTmdbAsync(token => _tmdb.GetPreferredPosterAsync(selected.TmdbId, type == "tv" ? "series" : "movie", token,
            verifyIdentity: true, forceRefresh: context.ForceRefresh), ct).ConfigureAwait(false);
        var posterPath = preferredImage.Path;
        var posterLanguage = preferredImage.Language;
        if (!refreshExisting && posterPath is not null && await TryPublishSharedVideoPosterAsync(context, "tmdb", selected.TmdbId.ToString(CultureInfo.InvariantCulture),
            selected.TmdbId, type, details, ct, diagnosticStage, posterPath, proof).ConfigureAwait(false) is { } fallbackShared) return fallbackShared;
        if (string.IsNullOrWhiteSpace(posterPath)) posterPath = details.PosterPath;
        if (string.IsNullOrWhiteSpace(posterPath)) posterPath = selected.PosterPath;
        var posterProvider = "tmdb";
        byte[]? bytes = null;
        VideoPosterOutcome? download = null;
        var fallback = VideoPosterOutcome.NotApplicable;
        var fanartCredentialsRejected = false;
        var legacyImageEvidenceValid = true;
        if (!string.IsNullOrWhiteSpace(posterPath))
        {
            diagnosticStage?.Invoke("image_download", "tmdb");
            try { bytes = await RunTmdbAsync(token => _tmdb.DownloadPosterW500Async(posterPath, token), ct).ConfigureAwait(false); }
            catch (HttpRequestException error) when (type == "tv" || context.UnifiedCategory is (UnifiedCategory.Animation or UnifiedCategory.Spectacle))
            {
                download = VideoPosterOutcomes.FromHttpStatus(error.StatusCode);
                MatchingAttemptDiagnostics.Current?.Collection("tmdb_poster_download", download.Value.Code());
                // Only the image download failed. Metadata/identity errors and cancellation
                // still propagate; the fallback below cannot choose a different movie.
            }
        }
        if (!string.IsNullOrWhiteSpace(posterPath) && bytes is not { Length: > 0 })
            download ??= VideoPosterOutcome.DownloadError;
        // Preserve the historical image fallback for the migrated categories only.
        // Fanart enriches the one accepted movie ID; it never selects another work.
        if (bytes is not { Length: > 0 } && (type == "tv" || context.UnifiedCategory is (UnifiedCategory.Animation or UnifiedCategory.Spectacle)))
        {
            Fanart.FanartClient.PosterLookup fanart;
            if (type == "tv")
            {
                diagnosticStage?.Invoke("preparation", "tmdb");
                var raw = await RunTmdbAsync(token => _tmdb.GetTelevisionEvidenceAsync($"tv/{selected.TmdbId}?append_to_response=external_ids", token), ct).ConfigureAwait(false);
                if (raw is not { } show || Feedarr.Api.Services.Matching.TelevisionCandidates.Number(show, "id") != selected.TmdbId)
                    throw new InvalidDataException("tmdb_tv_external_identity_unavailable");
                show.TryGetProperty("external_ids", out var external);
                proof = proof.Merge(CorroboratedVideoIds.FromExternal(external, tmdb: true));
                var tvdbId = Feedarr.Api.Services.Matching.TelevisionCandidates.Number(external, "tvdb_id");
                if (tvdbId is not > 0 && _fanart.PosterLookupConfigured)
                {
                    legacyImageEvidenceValid = !proof.Tvdb.HasValue &&
                        external.ValueKind == System.Text.Json.JsonValueKind.Object &&
                        external.TryGetProperty("tvdb_id", out var field) &&
                        field.ValueKind == System.Text.Json.JsonValueKind.Null;
                }
                diagnosticStage?.Invoke("preparation", "fanart");
                fanart = tvdbId is > 0
                    ? await RunFanartAsync(token => _fanart.LookupPosterAsync(tvdbId.Value, television: true, token, selected.OriginalLanguage), ct).ConfigureAwait(false)
                    : new(null, VideoPosterOutcome.NotApplicable);
            }
            else
            {
                diagnosticStage?.Invoke("preparation", "fanart");
                fanart = await RunFanartAsync(token => _fanart.LookupPosterAsync(selected.TmdbId, television: false, token, selected.OriginalLanguage), ct).ConfigureAwait(false);
            }

            fallback = fanart.Outcome;
            fanartCredentialsRejected = fanart.CredentialsRejected;
            if (fanartCredentialsRejected) LogRejectedFanartCredentials(id);
            MatchingAttemptDiagnostics.Current?.Collection("fanart_poster_lookup", fallback.Code());
            if (!string.IsNullOrWhiteSpace(fanart.Path))
            {
                diagnosticStage?.Invoke("image_download", "fanart");
                bytes = await RunFanartAsync(token => _fanart.DownloadAsync(fanart.Path, token), ct).ConfigureAwait(false);
                if (bytes is { Length: > 0 })
                {
                    posterPath = fanart.Path;
                    posterProvider = "fanart";
                    posterLanguage = null;
                }
                else
                {
                    download = VideoPosterOutcome.DownloadError;
                    MatchingAttemptDiagnostics.Current?.Collection("fanart_poster_download", download.Value.Code());
                }
            }
        }
        LogCorroboratedVideoIds(id, "tmdb", selected.TmdbId, proof);
        if (bytes is not { Length: > 0 } || string.IsNullOrWhiteSpace(posterPath))
        {
            if (string.IsNullOrWhiteSpace(posterPath))
            {
                if (legacyImageEvidenceValid && download is null && preferredImage.Outcome == VideoPosterOutcome.Absent &&
                    (fallback is VideoPosterOutcome.Absent or VideoPosterOutcome.NotApplicable ||
                     fanartCredentialsRejected && proof.HasProof) &&
                    await TryPublishSupplementalVideoAsync(context, "tmdb", selected.TmdbId, type, details, proof,
                        refreshExisting, diagnosticStage, ct, selected.OriginalLanguage).ConfigureAwait(false) is { } supplemental)
                    return supplemental;
                var supplementalConfigured = !legacyImageEvidenceValid && _automaticVideoArtwork is { } artwork &&
                    (artwork.Enabled("thetvdb") || artwork.Enabled("omdb"));
                return FinishVideoWithoutPoster(context, "tmdb", selected.TmdbId, type, preferredImage.Outcome,
                    supplementalConfigured ? VideoPosterOutcome.InvalidResponse : fallback, download, refreshExisting);
            }
            MatchingAttemptDiagnostics.Current?.Collection("poster_download", (download ?? VideoPosterOutcome.DownloadError).Code());
            throw new InvalidDataException("tmdb_poster_unavailable");
        }
        _releases.ValidateMatching(id);
        // Never replace a shared live file. A crash before commit can only leave an unreferenced file.
        var file = $"{posterProvider}-{type}-{selected.TmdbId}-v2-{Guid.NewGuid():N}.jpg";
        var full = Path.Combine(PostersDirAbs, file);
        var committed = false;
        try
        {
            diagnosticStage?.Invoke("publication", null);
            await WriteAtomicAsync(full, bytes, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            _releases.PublishAcceptedVideo(id, "tmdb", selected.TmdbId.ToString(CultureInfo.InvariantCulture), selected.TmdbId, type, posterPath, file, details, refreshExisting: refreshExisting, externalIds: proof);
            committed = true;
        }
        finally
        {
            if (!committed)
            {
                // Never delete a possibly committed image after an uncertain commit outcome.
                try { if (_releases.GetReferencedPosterFiles(new[] { file }).Count == 0) System.IO.File.Delete(full); }
                catch { /* Keep an orphan rather than risk removing a referenced image. */ }
            }
        }
        // Store/thumbnails/cache are derived optimizations. Their failure must leave the fully usable
        // legacy image + committed metadata intact, and must never trigger another identity choice.
        diagnosticStage?.Invoke("materialization", null);
        var storePending = true;
        try
        {
            var materialized = await TryMaterializeStoreForReleaseAsync(id, posterProvider, $"{type}:{selected.TmdbId}", file,
                bytes, full, true, selected.TmdbId, posterPath, ".jpg", null, ct).ConfigureAwait(false);
            storePending = materialized.Status == StoreMaterializationStatus.Fail;
            _releases.ValidateMatching(id);
            PosterAudit.UpdateAttemptSuccess(_releases, id, posterProvider,
                posterProvider == "tmdb" ? selected.TmdbId.ToString(CultureInfo.InvariantCulture) : $"{type}:{selected.TmdbId}",
                posterLanguage, posterProvider == "tmdb" ? "w500" : null, ComputeSha256Hex(bytes));
        }
        catch (ReleaseRepository.StaleMatchException) { throw; }
        catch (OperationCanceledException error) { storePending = true; diagnosticFailure?.Invoke(error); }
        catch (Exception error)
        {
            diagnosticFailure?.Invoke(error);
            _logger.LogWarning("Matching V2 materialization pending releaseId={ReleaseId} exceptionType={ExceptionType}", id, error.GetType().Name);
        }
        if (storePending) diagnosticFailure?.Invoke(new IOException());
        return new(true, 200, new { ok = true, tmdbId = selected.TmdbId, posterFile = file,
            posterUrl = $"/api/posters/release/{id}", storePending }, context.SourceId) { PublicationCommitted = true };
    }
}
