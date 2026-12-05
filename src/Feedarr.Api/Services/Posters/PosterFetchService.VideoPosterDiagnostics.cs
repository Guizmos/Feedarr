using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;

namespace Feedarr.Api.Services.Posters;

public sealed partial class PosterFetchService
{
    private PosterFetchResult FinishVideoWithoutPoster(PosterFetchRoutingContext context, string provider,
        int providerId, string mediaType, VideoPosterOutcome primary, VideoPosterOutcome fallback,
        VideoPosterOutcome? download, bool refreshExisting)
    {
        _releases.ValidateMatching(context.ReleaseId);
        var known = _releases.GetForPoster(context.ReleaseId);
        var locallyAvailable = known is not null && HasLocalVideoPoster(known);

        var outcome = locallyAvailable ? VideoPosterOutcome.LocalAvailable :
            download ?? (primary != VideoPosterOutcome.Absent ? primary : fallback == VideoPosterOutcome.NotApplicable ? primary : fallback);
        var reason = outcome switch
        {
            VideoPosterOutcome.Absent => "selected_identity_poster_unavailable",
            VideoPosterOutcome.LocalAvailable => "local_poster_available",
            _ => "selected_identity_poster_evidence_unavailable"
        };
        var evidence = $"provider={provider};mediaType={mediaType};providerId={providerId};primary={primary.Code()};fallback={fallback.Code()};download={download?.Code() ?? "not_applicable"};outcome={outcome.Code()}";
        MatchingAttemptDiagnostics.Current?.SetOutcome("preparation", reason);
        MatchingAttemptDiagnostics.Current?.Collection("poster_availability", evidence);
        _logger.LogInformation("Matching V2 poster availability releaseId={ReleaseId} reason={Reason} evidence={Evidence}",
            context.ReleaseId, reason, evidence);

        if (locallyAvailable && !refreshExisting && !context.ForceRefresh)
            return new(true, 200, new { ok = true, preserved = true, posterUrl = $"/api/posters/release/{context.ReleaseId}" }, context.SourceId);

        PosterAudit.UpdateAttemptFailure(_releases, context.ReleaseId, null, null, null, null,
            $"v2:preparation:business_abstention:{reason};{evidence}");
        return new(false, 422, new { error = "matching_v2_abstained", reason, outcome = outcome.Code() }, context.SourceId);
    }

    private bool HasLocalVideoPoster(ReleaseForPoster known) =>
        (known.PosterFile is { Length: > 0 } file &&
            new PosterPathResolver(PostersDirAbs).TryResolvePosterFile(file, out var path) && IsUsablePoster(path))
        || (known.PosterStoreDir is { Length: > 0 } store &&
            TryResolveStoreOriginalPath(store, out var original) && IsUsablePoster(original));

    private static bool IsUsablePoster(string path) =>
        System.IO.File.Exists(path) && PosterPathResolver.IsUnlinkedPath(path) && new FileInfo(path).Length > 0;

    private void LogCorroboratedVideoIds(long releaseId, string provider, int providerId, CorroboratedVideoIds ids)
    {
        if (!ids.HasProof) return;
        _logger.LogInformation("Matching V2 corroborated IDs releaseId={ReleaseId} provider={Provider} providerId={ProviderId} imdbId={ImdbId} tvdbId={TvdbId}",
            releaseId, provider, providerId, ids.Imdb, ids.Tvdb);
    }
}
