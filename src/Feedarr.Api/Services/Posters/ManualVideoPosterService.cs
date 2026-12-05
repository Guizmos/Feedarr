using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models;
using Feedarr.Api.Services.ExternalProviders;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Omdb;
using Feedarr.Api.Services.TheTvdb;
using Feedarr.Api.Services.Titles;
using Feedarr.Api.Services.Tmdb;
using Feedarr.Api.Services.TvMaze;
using Microsoft.Extensions.Caching.Memory;
using SkiaSharp;

namespace Feedarr.Api.Services.Posters;

internal sealed record ManualVideoIdentity(string Provider, string Type, string Id);
internal sealed record ManualVideoPosterCandidate(
    ReleaseForPoster Release, ManualVideoIdentity? Canonical, string Provider, string ProviderId, string Type,
    string Title, int? Year, Uri Image, byte[] Bytes, string Extension);
internal sealed record ManualVideoPosterChoice(string Token, ManualVideoPosterCandidate Candidate);

public sealed class ManualVideoPosterCache : IDisposable
{
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 48 * 1024 * 1024 });

    internal string? Add(ManualVideoPosterCandidate candidate)
    {
        var key = Guid.NewGuid().ToString("N");
        _cache.Set(key, candidate, new MemoryCacheEntryOptions().SetSize(candidate.Bytes.Length)
            .SetAbsoluteExpiration(TimeSpan.FromMinutes(10)));
        return Get(key) is null ? null : key;
    }

    internal ManualVideoPosterCandidate? Get(string token) => _cache.Get<ManualVideoPosterCandidate>(token);
    public void Dispose() => _cache.Dispose();
}

public sealed class ManualVideoPosterService(
    ReleaseRepository releases, TmdbClient tmdb, TvMazeClient tvMaze, TheTvdbClient theTvdb, OmdbClient omdb,
    ActiveExternalProviderConfigResolver config, IExternalProviderLimiter limiter, IHttpClientFactory http,
    ManualVideoPosterCache cache, ILogger<ManualVideoPosterService> logger)
{
    internal const string ArtworkClient = "manual-video-artwork";
    private const int MaxImageBytes = 10 * 1024 * 1024;

    internal static bool HasRelevantTmdbPoster(string query, string? title, string? path)
    {
        if (path is not { Length: > 1 } || path[0] != '/' || path[1] == '/' ||
            path.Contains('\\') || path.Contains('?') || path.Contains('#') || path.Any(char.IsWhiteSpace)) return false;
        var normalizedQuery = TitleNormalizer.NormalizeTitleStrict(query);
        var normalizedTitle = TitleNormalizer.NormalizeTitleStrict(title);
        return normalizedQuery.Length > 0 &&
            $" {normalizedTitle} ".Contains($" {normalizedQuery} ", StringComparison.Ordinal);
    }

    internal bool Enabled(string provider)
    {
        var source = config.Resolve(provider);
        return source.Enabled && !string.IsNullOrWhiteSpace(source.Auth.GetValueOrDefault("apiKey"));
    }

    internal ManualVideoPosterCandidate? GetChoice(string token, long releaseId, string? provider = null)
    {
        if (!Guid.TryParseExact(token, "N", out _) || cache.Get(token) is not { } choice ||
            choice.Release.Id != releaseId || (provider is not null && choice.Provider != provider) || !Enabled(choice.Provider))
            return null;
        return choice;
    }

    internal async Task<ManualVideoPosterChoice?> SearchAsync(long id, string query, string type, Action onError, CancellationToken ct)
    {
        if (query.Length > 250 || TmdbIdentity.NormalizeType(type) is not { } videoType) return null;
        var useTvdb = Enabled(ExternalProviderKeys.TheTvdb);
        var useOmdb = Enabled(ExternalProviderKeys.Omdb);
        if (!useTvdb && !useOmdb) return null;
        var release = releases.GetForPoster(id);
        if (release is null || TmdbIdentity.NormalizeType(release.TmdbMediaType ?? release.MediaType) != videoType) return null;

        var canonical = ReadCanonical(release, videoType);
        var titleMatchesRelease = SameTitle(query, release.TitleClean ?? release.Title) || SameTitle(query, release.ExtTitle);
        if (canonical is not null && !titleMatchesRelease) return null;
        var year = titleMatchesRelease ? release.Year : null;
        var imdb = canonical?.Provider == ExternalProviderKeys.Omdb && IsImdb(canonical.Id) ? canonical.Id : null;
        var tvdb = canonical?.Provider == ExternalProviderKeys.TheTvdb && int.TryParse(canonical.Id, out var number) && number > 0
            ? number : (int?)null;
        if (canonical?.Provider is "tmdb" or "tvmaze" && int.TryParse(canonical.Id, out var canonicalId))
        {
            var ids = await TryAsync(canonical.Provider, async () =>
            {
                if (canonical.Provider == "tmdb")
                    return await limiter.RunAsync(ProviderKind.Tmdb,
                        token => tmdb.GetManualExternalIdsAsync(canonicalId, videoType, token), ct).ConfigureAwait(false);
                var value = await limiter.RunAsync(ProviderKind.TvMaze,
                    token => tvMaze.GetMatchingEvidenceAsync($"shows/{canonicalId}", token), ct).ConfigureAwait(false);
                return value is { } show && TelevisionCandidates.Number(show, "id") == canonicalId &&
                    show.TryGetProperty("externals", out var external) ? external : default;
            }, onError, ct).ConfigureAwait(false);
            var candidateId = TelevisionCandidates.Text(ids, canonical.Provider == "tmdb" ? "imdb_id" : "imdb");
            imdb = IsImdb(candidateId) ? candidateId : null;
            tvdb = TelevisionCandidates.Number(ids, canonical.Provider == "tmdb" ? "tvdb_id" : "thetvdb");
        }

        // A provider with an established identity must corroborate it before it can modify only the image.
        var established = canonical is not null;
        if (useTvdb && (!established || tvdb is > 0 || imdb is not null))
        {
            var tvdbType = videoType == "tv" ? TheTvdbVideoType.Series : TheTvdbVideoType.Movie;
            var attempts = await TryAsync(ExternalProviderKeys.TheTvdb,
                () => SearchTvdbIdsAsync(tvdbType, query, year, tvdb, imdb, ct), onError, ct).ConfigureAwait(false);
            foreach (var tvdbId in attempts ?? [])
            {
                var details = await TryAsync(ExternalProviderKeys.TheTvdb,
                    () => theTvdb.GetDetailsAsync(tvdbType, tvdbId, ct), onError, ct).ConfigureAwait(false);
                if (details is not { } record) continue;
                var remoteImdb = ReadRemoteImdb(record);
                if (established && (tvdb is > 0 ? tvdbId != tvdb : imdb != remoteImdb)) continue;
                if (established && imdb is not null && remoteImdb is not null && imdb != remoteImdb) continue;
                if (established || (attempts?.Length == 1 &&
                    SameTitle(query, TelevisionCandidates.Text(record, "name")) && (!year.HasValue || ReadYear(record) == year)))
                    imdb ??= remoteImdb;

                var image = SafeImage(TelevisionCandidates.Text(record, "image"));
                var title = TelevisionCandidates.Text(record, "name");
                if (image is null || string.IsNullOrWhiteSpace(title)) continue;
                var choice = await TryAsync(ExternalProviderKeys.TheTvdb, () => PrepareAsync(release, canonical, videoType,
                    ExternalProviderKeys.TheTvdb, tvdbId.ToString(CultureInfo.InvariantCulture), title, ReadYear(record), image, ct),
                    onError, ct).ConfigureAwait(false);
                if (choice is not null) return choice;
            }
        }

        if (!useOmdb || (established && imdb is null)) return null;
        var omdbType = videoType == "tv" ? OmdbMediaType.Series : OmdbMediaType.Movie;
        var result = await TryAsync(ExternalProviderKeys.Omdb, () => imdb is not null
            ? omdb.GetByImdbIdAsync(imdb, ct, manual: true)
            : omdb.SearchByTitleAsync(query, year, omdbType, ct), onError, ct).ConfigureAwait(false);
        if (result is null) return null;
        if (result.Status is not (OmdbStatus.Found or OmdbStatus.Absent or OmdbStatus.NotConfigured))
        {
            onError();
            return null;
        }
        if (result.Metadata is not { PosterUrl: { } url } metadata || metadata.Type != omdbType ||
            (!established && (!SameTitle(query, metadata.Title) || (year.HasValue && metadata.StartYear != year))))
            return null;

        return await TryAsync(ExternalProviderKeys.Omdb, () => PrepareAsync(release, canonical, videoType,
            ExternalProviderKeys.Omdb, metadata.ImdbId, metadata.Title, metadata.StartYear, url, ct),
            onError, ct).ConfigureAwait(false);
    }

    private async Task<int[]> SearchTvdbIdsAsync(TheTvdbVideoType type, string query, int? year, int? tvdbId, string? imdb, CancellationToken ct)
    {
        if (tvdbId is > 0) return [tvdbId.Value];
        if (imdb is not null)
        {
            var found = await theTvdb.SearchByRemoteIdAsync(imdb, ct).ConfigureAwait(false);
            var kind = type == TheTvdbVideoType.Series ? "series" : "movie";
            return found is { } remote ? remote.EnumerateArray()
                .Where(row => row.ValueKind == JsonValueKind.Object)
                .Select(row => row.TryGetProperty(kind, out var record) ? TelevisionCandidates.Number(record, "id") : null)
                .OfType<int>().Where(id => id > 0).Distinct().Take(3).ToArray() : [];
        }
        var results = await theTvdb.SearchAsync(type, query, ct).ConfigureAwait(false);
        return results is { } rows ? rows.EnumerateArray()
            .Where(row => SameTitle(query, TelevisionCandidates.Text(row, "name") ?? TelevisionCandidates.Text(row, "title")) &&
                (!year.HasValue || ReadYear(row) == year))
            .Select(row => int.TryParse(TelevisionCandidates.Text(row, "tvdb_id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                ? id : TelevisionCandidates.Number(row, "tvdb_id") ?? 0)
            .Where(id => id > 0).Distinct().Take(3).ToArray() : [];
    }

    private async Task<ManualVideoPosterChoice?> PrepareAsync(ReleaseForPoster release, ManualVideoIdentity? canonical,
        string type, string provider, string providerId, string title, int? year, Uri image, CancellationToken ct)
    {
        var bytes = provider == ExternalProviderKeys.TheTvdb
            ? await theTvdb.DownloadArtworkAsync(image, ct).ConfigureAwait(false)
            : await DownloadOmdbArtworkAsync(image, ct).ConfigureAwait(false);
        if (bytes is null) return null;
        var extension = PosterImageWriter.Validate(bytes, ct) switch
        {
            SKEncodedImageFormat.Jpeg => ".jpg",
            SKEncodedImageFormat.Png => ".png",
            SKEncodedImageFormat.Webp => ".webp",
            _ => throw new InvalidDataException("manual_artwork_format")
        };
        var candidate = new ManualVideoPosterCandidate(release, canonical, provider, providerId, type, title, year, image, bytes, extension);
        return cache.Add(candidate) is { } token
            ? new(token, candidate) : throw new InvalidDataException("manual_artwork_preview_capacity");
    }

    internal async Task<byte[]?> DownloadOmdbArtworkAsync(Uri image, CancellationToken ct)
    {
        if (SafeImage(image.AbsoluteUri) is null) return null;
        using var client = http.CreateClient(ArtworkClient);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        return await limiter.RunAsync(ProviderKind.Omdb, async token =>
        {
            using var response = await client.GetAsync(image, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return null;
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxImageBytes ||
                response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true)
                throw new InvalidDataException("manual_artwork_response");
            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, token).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > MaxImageBytes) throw new InvalidDataException("manual_artwork_size");
                buffer.Write(chunk, 0, read);
            }
            return buffer.ToArray();
        }, deadline.Token).ConfigureAwait(false);
    }

    private async Task<T?> TryAsync<T>(string provider, Func<Task<T>> action, Action onError, CancellationToken ct)
    {
        try { return await action().ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is HttpRequestException or JsonException or IOException or InvalidDataException
            or OperationCanceledException or TimeoutException or ArgumentException)
        {
            onError();
            logger.LogInformation("Manual video poster provider={Provider} failure={FailureType}", provider, error.GetType().Name);
            return default;
        }
    }

    private static ManualVideoIdentity? ReadCanonical(ReleaseForPoster release, string type)
    {
        if (release.ManualMatchProvider is { Length: > 0 } manual && release.ManualMatchId is { Length: > 0 } manualId)
            return new(manual, release.ManualMatchType ?? type, manualId);
        if (release.ExtProvider is { Length: > 0 } provider && release.ExtProviderId is { Length: > 0 } providerId)
            return new(provider, type, providerId);
        if (release.TmdbId is > 0) return new("tmdb", type, release.TmdbId.Value.ToString(CultureInfo.InvariantCulture));
        if (type == "tv" && release.TvdbId is > 0) return new(ExternalProviderKeys.TheTvdb, type, release.TvdbId.Value.ToString(CultureInfo.InvariantCulture));
        return null;
    }

    private static string? ReadRemoteImdb(JsonElement record)
    {
        if (!record.TryGetProperty("remoteIds", out var rows) || rows.ValueKind != JsonValueKind.Array) return null;
        var ids = rows.EnumerateArray().Select(row => TelevisionCandidates.Text(row, "id")).Where(IsImdb).Distinct().Take(2).ToArray();
        return ids.Length == 1 ? ids[0] : null;
    }

    private static bool IsImdb(string? id) => id is not null && Regex.IsMatch(id, @"\Att[0-9]{7,10}\z") && id[2..].Any(c => c != '0');
    private static bool SameTitle(string query, string? title)
    {
        var normalizedTitle = TitleNormalizer.NormalizeTitleStrict(title);
        return normalizedTitle.Length > 0 && TitleNormalizer.NormalizeTitleStrict(query) == normalizedTitle;
    }

    private static int? ReadYear(JsonElement data)
    {
        var date = TelevisionCandidates.Text(data, "year") ?? TelevisionCandidates.Text(data, "first_air_time")
            ?? TelevisionCandidates.Text(data, "firstAired");
        return date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), out var year) ? year : TelevisionCandidates.Number(data, "year");
    }

    private static Uri? SafeImage(string? value) => Uri.TryCreate(value, UriKind.Absolute, out var url) &&
        url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && url.UserInfo.Length == 0 &&
        url.HostNameType == UriHostNameType.Dns && !Feedarr.Api.Services.Security.OutboundDestinationPolicy.IsForbiddenHost(url.IdnHost)
        ? url : null;
}
