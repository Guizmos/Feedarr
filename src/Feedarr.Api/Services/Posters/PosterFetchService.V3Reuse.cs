using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Services.Matching;

namespace Feedarr.Api.Services.Posters;

public sealed partial class PosterFetchService
{
    internal sealed record V3ReuseResult(string Status, SearchIdentity? Identity = null, long? DonorId = null, string? PosterFile = null)
    {
        internal QualifiedV3Publication? Repair { get; init; }
    }

    // Offline reuse precedes collection. A reusable identity with missing
    // artwork is a separate outcome, not a licence to choose another identity.
    internal async Task<V3ReuseResult> TryReuseV3Async(V3PublicationAttempt attempt, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!ReferenceEquals(attempt.Owner, this) || attempt.Context is not { } context)
            return new("inadmissible");

        var snapshot = attempt.CopySnapshot();
        try
        {
            var donor = _releases.FindV3Reuse(snapshot, context.ExpectedMediaType);
            if (donor is null || !TryV3Identity(donor.Identity,
                MatchingFamilyPolicy.Scope(context.Category, context.ExpectedMediaType), out var type, out var tmdbId))
                return new("no-qualified-donor");

            using var flatCache = await _releases.PosterLifecycle.EnterFlatCacheAsync(ct).ConfigureAwait(false);
            using var publication = await _releases.PosterLifecycle.EnterPublicationAsync(ct).ConfigureAwait(false);
            var proof = donor.Proof;
            if (string.IsNullOrWhiteSpace(donor.PosterPath) ||
                !await VerifyV3ReceiptPosterAsync(proof.PosterFile, proof.PosterHash, ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                return _releases.FindV3Reuse(snapshot, context.ExpectedMediaType) == donor
                    ? new V3ReuseResult("qualified-identity-poster-unavailable", donor.Identity, donor.Id)
                      { Repair = QualifiedV3Publication.FromReuse(attempt, donor, type, tmdbId) }
                    : new("no-qualified-donor");
            }

            ct.ThrowIfCancellationRequested();
            // The original Jikan admission proves ownership. The inherited
            // writer requires this owner even when no sibling is eligible.
            var anime = donor.Identity.Provider == "jikan" ? new AnimeEvidence(donor.Identity, null, null, null, null, false, []) : null;
            _releases.PublishAcceptedVideo(snapshot.Id, donor.Identity.Provider, donor.Identity.Id, tmdbId, type,
                donor.PosterPath, proof.PosterFile, donor.Details, anime, v3: new(snapshot, donor.Identity, proof.PosterHash, ct, donor));
            _logger.LogInformation("Matching V3 publication releaseId={ReleaseId} identity={Identity} reason={Reason} donor={DonorId}",
                snapshot.Id, donor.Identity, donor.Historical ? "corroborated-historical-identity-reuse" : "versioned-local-identity-reuse", donor.Id);
            return new("reused", donor.Identity, donor.Id, proof.PosterFile);
        }
        catch (ReleaseRepository.StaleMatchException)
        {
            ct.ThrowIfCancellationRequested();
            // The donor can change while validating its file even when the target is untouched.
            try { _releases.ValidateV3Publication(attempt.CopySnapshot()); }
            catch (ReleaseRepository.StaleMatchException) { return new("stale"); }
            return new("no-qualified-donor");
        }
    }
}
