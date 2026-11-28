using System.Security.Cryptography;
using System.Text.RegularExpressions;
using SkiaSharp;
using Feedarr.Api.Data.Repositories;

namespace Feedarr.Api.Services.Posters;

public sealed partial class PosterFetchService
{
    private const long DerivedSourceMaxBytes = 16 * 1024 * 1024;
    private static bool IsTypedV2Source(string file, string type, int id)
        => Regex.IsMatch(file, $"^tmdb-{type}-{id}-v2-[a-f0-9]{{32}}\\.jpg$", RegexOptions.CultureInvariant);

    private sealed class DerivedStoreLease(SemaphoreSlim semaphore) : IDisposable
    {
        public void Dispose() => semaphore.Release();
    }

    internal IDisposable? TryEnterDerivedStore(string store)
    {
        var gate = GetStoreLock(store);
        return gate.Wait(0) ? new DerivedStoreLease(gate) : null;
    }

    // Called while holding the publication-collection lease, the store lock and
    // (for a real detach) the SQLite transaction which revalidates all protections.
    internal string? ValidateDerivedStoreSource(string file, string store, long cutoff, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!new PosterPathResolver(PostersDirPath).TryResolvePosterFile(file, out var source)
            || !GetStoreResolver().TryResolveStoreDir(store, out var directory)) return "unsafe_path";
        if (!File.Exists(source) || !Directory.Exists(directory)) return "missing_source_or_store";
        if (!PosterPathResolver.IsUnlinkedPath(source, PostersDirPath) || !PosterPathResolver.IsUnlinkedPath(directory, PostersDirPath)) return "symlink";
        var info = new FileInfo(source);
        if (info.Length <= 0 || info.Length > DerivedSourceMaxBytes) return "unsupported_source_size";
        if (new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeSeconds() > cutoff) return "source_grace_period";
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            ct.ThrowIfCancellationRequested();
            if (!IsKnownDerivedFile(entry)) return "unknown_store_content";
            if (new DateTimeOffset(File.GetLastWriteTimeUtc(entry)).ToUnixTimeSeconds() > cutoff) return "store_grace_period";
        }
        var original = Path.Combine(directory, "original.jpg");
        if (!File.Exists(original) || new FileInfo(original).Length != info.Length) return "original_not_corroborated";
        var bytes = File.ReadAllBytes(source);
        ct.ThrowIfCancellationRequested();
        if (!IsDecodableDerivedSource(bytes)) return "invalid_source_image";
        var originalBytes = File.ReadAllBytes(original);
        ct.ThrowIfCancellationRequested();
        var sameImage = SHA256.HashData(bytes).SequenceEqual(SHA256.HashData(originalBytes));
        ct.ThrowIfCancellationRequested();
        return sameImage ? null : "original_not_corroborated";
    }

    private static bool IsDecodableDerivedSource(byte[] bytes)
    {
        using var stream = new SKMemoryStream(bytes);
        using var codec = SKCodec.Create(stream);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0 || (long)codec.Info.Width * codec.Info.Height > 16_000_000)
            return false;
        using var decoded = SKBitmap.Decode(bytes);
        return decoded is not null;
    }

    private static bool IsKnownDerivedFile(string path)
    {
        var attrs = File.GetAttributes(path);
        if ((attrs & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0) return false;
        var name = Path.GetFileName(path);
        return name == "original.jpg" || PosterThumbService.SupportedWidths.Any(width => name == $"w{width}.webp");
    }

    // Resource recovery only: no search, provider request, identity selection or
    // metadata write. The existing materializer publishes the preserved image.
    internal async Task<string?> RestoreDerivedStoreAsync(long releaseId, CancellationToken ct)
    {
        var observed = _releases.GetForPoster(releaseId);
        if (observed?.PosterFile is not { } observedFile || observed.TmdbId is not > 0 || observed.TmdbMediaType is not ("movie" or "tv")
            || !IsTypedV2Source(observedFile, observed.TmdbMediaType, observed.TmdbId.Value)) return null;
        using var publication = await _releases.PosterLifecycle.EnterPublicationAsync(ct).ConfigureAwait(false);
        var known = _releases.GetForPoster(releaseId);
        if (known?.PosterFile is not { } file || known.TmdbId is not > 0 || known.TmdbMediaType is not ("movie" or "tv")
            || !IsTypedV2Source(file, known.TmdbMediaType, known.TmdbId.Value)) return null;
        var store = $"tmdb-{known.TmdbMediaType}-{known.TmdbId}";
        if (!_releases.CanRestoreDerivedStore(releaseId, file, store)) return null;
        if (!new PosterPathResolver(PostersDirPath).TryResolvePosterFile(file, out var source) || !File.Exists(source)
            || !PosterPathResolver.IsUnlinkedPath(source, PostersDirPath) || new FileInfo(source).Length > DerivedSourceMaxBytes) return null;
        try
        {
            var bytes = await File.ReadAllBytesAsync(source, ct).ConfigureAwait(false);
            if (!IsDecodableDerivedSource(bytes)) return null;
            var hash = ComputeSha256Hex(bytes);
            using var matching = _releases.BeginMatching(known);
            bool Guard(string directory)
            {
                if (!_releases.CanRestoreDerivedStore(releaseId, file, store) || !PosterPathResolver.IsUnlinkedPath(PostersDirPath)) return false;
                var root = PosterStoreDirPath;
                if (Directory.Exists(root) && !PosterPathResolver.IsUnlinkedPath(root, PostersDirPath)) return false;
                if (!Directory.Exists(directory)) return true;
                if (!PosterPathResolver.IsUnlinkedPath(directory, PostersDirPath)) return false;
                var entries = 0;
                foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!IsKnownDerivedFile(entry)) return false;
                    entries++;
                }
                if (entries == 0) return true;
                var original = Path.Combine(directory, "original.jpg");
                return File.Exists(original) && new FileInfo(original).Length == bytes.Length &&
                    ComputeSha256Hex(File.ReadAllBytes(original)) == hash;
            }
            var result = await TryMaterializeStoreForReleaseAsync(releaseId, "tmdb", $"{known.TmdbMediaType}:{known.TmdbId}",
                file, bytes, source, false, known.TmdbId, known.PosterPath, ".jpg", null, ct,
                validateExistingStore: Guard).ConfigureAwait(false);
            return result.Status == StoreMaterializationStatus.Fail ? null : result.StoreDir;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ReleaseRepository.StaleMatchException) { return null; }
    }
}
