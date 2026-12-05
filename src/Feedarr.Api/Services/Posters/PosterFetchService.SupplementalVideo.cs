using System.Globalization;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Tmdb;

namespace Feedarr.Api.Services.Posters;

public sealed partial class PosterFetchService
{
    private async Task<PosterFetchResult?> TryPublishSupplementalVideoAsync(PosterFetchRoutingContext context,
        string provider, int providerId, string type, TmdbClient.DetailsResult details, CorroboratedVideoIds proof,
        bool refreshExisting, Action<string, string?>? diagnosticStage, CancellationToken ct,
        string? originalLanguage = null)
    {
        if (_automaticVideoArtwork is null || context.ForceRefresh) return null;
        var id = context.ReleaseId;
        _releases.ValidateMatching(id);
        var known = _releases.GetForPoster(id);
        if (known is null || known.ManualMatchProvider is not null || HasLocalVideoPoster(known))
            return null;

        var externalId = providerId.ToString(CultureInfo.InvariantCulture);
        var identity = $"{provider}:{type}:{externalId}";
        void Observe(string source, AutomaticVideoArtwork.Attempt attempt)
        {
            MatchingAttemptDiagnostics.Current?.Collection("supplemental_video_artwork",
                $"provider={source};outcome={attempt.Outcome};deferred={attempt.Deferred}");
            if (source == "thetvdb" && attempt.CredentialsRejected && !attempt.Deferred)
                _logger.LogWarning("Matching V2 TheTVDB login rejected the configured credentials (HTTP 401) for releaseId={ReleaseId}", id);
            _logger.LogInformation("Matching V2 supplemental poster releaseId={ReleaseId} identity={Identity} provider={Provider} outcome={Outcome} deferred={Deferred}",
                id, identity, source, attempt.Outcome, attempt.Deferred);
        }

        if (proof.Conflict)
        {
            Observe(provider, new("identity_conflict"));
            return null;
        }

        // Reuse a verified, already published complementary image for this exact
        // typed canonical identity before consulting either supplemental source.
        if (!refreshExisting)
        {
            var resolver = new PosterPathResolver(PostersDirAbs);
            foreach (var donorId in _releases.GetSupplementalVideoPosterDonors(id, provider, externalId, type))
            {
                var donor = _releases.GetForPoster(donorId);
                if (donor is null || donor.ManualMatchProvider is not null || donor.ExtSnapshotVersion != 1 ||
                    donor.ExtProvider != provider || donor.ExtProviderId != externalId || donor.TmdbMediaType != type ||
                    donor.PosterProvider is not ("thetvdb" or "omdb") || donor.PosterProviderId is null ||
                    !_automaticVideoArtwork.Enabled(donor.PosterProvider) ||
                    donor.PosterProviderId != (donor.PosterProvider == "omdb" ? proof.Imdb : proof.Tvdb?.ToString(CultureInfo.InvariantCulture)) ||
                    donor.PosterFile is null || donor.PosterHash is null || string.IsNullOrWhiteSpace(donor.PosterPath) ||
                    !resolver.TryResolvePosterFile(donor.PosterFile, out var path) || !IsUsablePoster(path) ||
                    !PosterPathResolver.IsUnlinkedPath(path, PostersDirAbs) || new FileInfo(path).Length > 10 * 1024 * 1024)
                    continue;

                var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
                if (ComputeSha256Hex(bytes) != donor.PosterHash) continue;
                _releases.ValidateMatching(id);
                ct.ThrowIfCancellationRequested();
                diagnosticStage?.Invoke("publication", donor.PosterProvider);
                _releases.PublishAcceptedVideo(id, provider, externalId, provider == "tmdb" ? providerId : null,
                    type, donor.PosterPath, donor.PosterFile, details, externalIds: proof,
                    artwork: new(donor.PosterProvider, donor.PosterProviderId, donor.PosterHash));
                Observe(donor.PosterProvider, new("local_available"));
                return Result(donor.PosterFile, reused: true);
            }
        }

        async Task<AutomaticVideoArtwork.Attempt> LookupLegacyFanart(CorroboratedVideoIds confirmed, CancellationToken token)
        {
            if (confirmed.Tvdb is not { } tvdbId) return new("identity_conflict");
            var lookup = await RunFanartAsync(inner => _fanart.LookupPosterAsync(tvdbId, television: true,
                inner, originalLanguage), token).ConfigureAwait(false);
            if (lookup.CredentialsRejected) LogRejectedFanartCredentials(id);
            if (lookup.Path is not { Length: > 0 } path)
                return new(lookup.Outcome.Code(), CredentialsRejected: lookup.CredentialsRejected);
            if (!Uri.TryCreate(path, UriKind.Absolute, out var url)) return new("invalid_response");
            var bytes = await RunFanartAsync(inner => _fanart.DownloadAsync(path, inner), token).ConfigureAwait(false);
            return AutomaticVideoArtwork.ValidateImage("fanart", tvdbId.ToString(CultureInfo.InvariantCulture),
                url, bytes, confirmed, token);
        }

        var attempt = await _automaticVideoArtwork.LookupAsync(identity, type, proof, Observe, ct, () => _releases.ValidateMatching(id),
            provider == "tmdb" && type == "tv" && _fanart.PosterLookupConfigured ? LookupLegacyFanart : null).ConfigureAwait(false);
        if (attempt.Image is not { } image)
        {
            if (attempt.Outcome is "absent" or "not_applicable" or "missing_corroboration")
            {
                if (attempt.Outcome == "missing_corroboration") Observe(provider, attempt);
                return null;
            }
            var reason = $"v2:preparation:supplemental_artwork:{attempt.Outcome};identity={identity}";
            MatchingAttemptDiagnostics.Current?.SetOutcome("preparation", attempt.Outcome);
            PosterAudit.UpdateAttemptFailure(_releases, id, null, null, null, null, reason);
            return new(false, 422, new { error = "matching_v2_abstained", reason = "supplemental_poster_unavailable", outcome = attempt.Outcome }, context.SourceId);
        }

        var acceptedProof = proof.Merge(image.Ids);
        if (acceptedProof.Conflict)
        {
            Observe(image.Provider, new("identity_conflict"));
            return null;
        }
        if (image.Provider == "fanart" ? !_fanart.PosterLookupConfigured : !_automaticVideoArtwork.Enabled(image.Provider)) return null;
        _releases.ValidateMatching(id);
        var file = $"{image.Provider}-{type}-{providerId}-v2-{Guid.NewGuid():N}{image.Extension}";
        var full = Path.Combine(PostersDirAbs, file);
        var committed = false;
        try
        {
            diagnosticStage?.Invoke("publication", image.Provider);
            await WriteAtomicAsync(full, image.Bytes, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            _releases.PublishAcceptedVideo(id, provider, externalId, provider == "tmdb" ? providerId : null,
                type, image.Url.AbsoluteUri, file, details, refreshExisting: refreshExisting, externalIds: acceptedProof,
                artwork: new(image.Provider, image.ProviderId, ComputeSha256Hex(image.Bytes)));
            committed = true;
        }
        finally
        {
            if (!committed)
                try { if (_releases.GetReferencedPosterFiles(new[] { file }).Count == 0) File.Delete(full); }
                catch { /* Leave a potentially referenced file for normal collection. */ }
        }
        return Result(file, reused: false);

        PosterFetchResult Result(string fileName, bool reused) => provider == "tmdb"
            ? new PosterFetchResult(true, 200, new { ok = true, tmdbId = providerId, posterFile = fileName, reused,
                posterUrl = $"/api/posters/release/{id}", storePending = false }, context.SourceId) { PublicationCommitted = true }
            : new PosterFetchResult(true, 200, new { ok = true, tvmazeId = providerId, posterFile = fileName, reused,
                posterUrl = $"/api/posters/release/{id}", storePending = false }, context.SourceId) { PublicationCommitted = true };
    }

    private void LogRejectedFanartCredentials(long releaseId) =>
        _logger.LogWarning("Matching V2 Fanart poster lookup rejected the configured credentials (HTTP 401) for releaseId={ReleaseId}",
            releaseId);
}
