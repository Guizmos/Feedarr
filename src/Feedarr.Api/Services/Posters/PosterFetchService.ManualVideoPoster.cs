namespace Feedarr.Api.Services.Posters;

public sealed partial class PosterFetchService
{
    internal async Task SaveManualVideoPosterAsync(ManualVideoPosterCandidate candidate, CancellationToken ct)
    {
        using var publication = await _releases.PosterLifecycle.EnterPublicationAsync(ct).ConfigureAwait(false);
        using var matching = _releases.BeginMatching(candidate.Release.CopyMatchingSnapshot());
        _releases.ValidateMatching(candidate.Release.Id);
        Directory.CreateDirectory(PostersDirAbs);
        var file = $"{candidate.Provider}-manual-{Guid.NewGuid():N}{candidate.Extension}";
        var full = Path.Combine(PostersDirAbs, file);
        var committed = false;
        try
        {
            await WriteAtomicAsync(full, candidate.Bytes, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            _releases.PublishManualVideoPoster(candidate, file, ComputeSha256Hex(candidate.Bytes));
            committed = true;
        }
        finally
        {
            if (!committed)
                try { if (_releases.GetReferencedPosterFiles(new[] { file }).Count == 0) System.IO.File.Delete(full); }
                catch { /* A possibly committed file is safe to retain. */ }
        }
    }
}
