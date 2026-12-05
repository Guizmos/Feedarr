using System.Globalization;
using System.Net;
using System.Text.Json;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Services.ExternalProviders;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Omdb;
using Feedarr.Api.Services.TheTvdb;
using SkiaSharp;

namespace Feedarr.Api.Services.Posters;

internal sealed record SupplementalVideoImage(string Provider, string ProviderId, Uri Url, byte[] Bytes,
    string Extension, CorroboratedVideoIds Ids);

public sealed class AutomaticVideoArtworkState : IDisposable
{
    internal ProviderResponseCache Flights { get; } = new();
    public void Dispose() => Flights.Dispose();
}

public sealed class AutomaticVideoArtwork(ManualVideoPosterService access, TheTvdbClient tvdb, OmdbClient omdb,
    VideoArtworkCooldownRepository cooldown, AutomaticVideoArtworkState state)
{
    internal bool Enabled(string provider) => access.Enabled(provider);

    internal sealed record Attempt(string Outcome, SupplementalVideoImage? Image = null,
        CorroboratedVideoIds? Ids = null, bool Deferred = false, bool CredentialsRejected = false);

    internal async Task<Attempt> LookupAsync(string identity, string type, CorroboratedVideoIds proof,
        Action<string, Attempt> observe, CancellationToken ct, Action? verifyIdentity = null,
        Func<CorroboratedVideoIds, CancellationToken, Task<Attempt>>? legacyFanart = null)
    {
        if (proof.Conflict) return new("identity_conflict");
        var canUseTvdb = access.Enabled(ExternalProviderKeys.TheTvdb);
        if (!proof.HasProof && (!canUseTvdb || !identity.StartsWith($"tmdb:{type}:", StringComparison.Ordinal)))
            return new("missing_corroboration");
        if (canUseTvdb)
        {
            verifyIdentity?.Invoke();
            var tmdbReverseId = proof.HasProof ? null : identity[(identity.LastIndexOf(':') + 1)..];
            var lookup = proof.Tvdb?.ToString(CultureInfo.InvariantCulture) ?? proof.Imdb ?? $"tmdb:{tmdbReverseId}";
            var result = await TryAsync(identity, ExternalProviderKeys.TheTvdb, lookup,
                token => LookupTvdbAsync(type, proof, token, tmdbReverseId, legacyFanart, verifyIdentity, observe), ct).ConfigureAwait(false);
            observe(ExternalProviderKeys.TheTvdb, result);
            if (result.Outcome is not ("absent" or "not_applicable") && !(result.CredentialsRejected && proof.HasProof))
                return result;
            proof = proof.Merge(result.Ids);
        }
        else observe(ExternalProviderKeys.TheTvdb, new("not_applicable"));

        if (proof.Conflict) return new("identity_conflict");
        if (proof.Imdb is null || !access.Enabled(ExternalProviderKeys.Omdb))
            return new("not_applicable");
        verifyIdentity?.Invoke();
        var last = await TryAsync(identity, ExternalProviderKeys.Omdb, proof.Imdb,
            token => LookupOmdbAsync(type, proof, token), ct).ConfigureAwait(false);
        observe(ExternalProviderKeys.Omdb, last);
        return last;
    }

    private async Task<Attempt> TryAsync(string identity, string provider, string lookup,
        Func<CancellationToken, Task<Attempt>> fetch, CancellationToken ct)
    {
        return await state.Flights.GetAsync<Attempt>($"{identity}:{provider}:{lookup}", async token =>
        {
            if (cooldown.Read(identity, provider, lookup) is { } previous)
                return previous == "credentials_rejected"
                    ? new("authentication", Deferred: true, CredentialsRejected: true)
                    : new(previous, Deferred: true);
            Attempt result;
            try { result = await fetch(token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                cooldown.RememberFailure(identity, provider, lookup, "timeout");
                throw;
            }
            catch (TheTvdbClient.CredentialsRejectedException)
            {
                result = new("authentication", CredentialsRejected: true);
            }
            catch (Exception error) when (error is HttpRequestException or JsonException or IOException
                or InvalidDataException or OperationCanceledException or TimeoutException or ArgumentException)
            {
                result = new(error switch
                {
                    HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => "quota",
                    HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } => "authentication",
                    HttpRequestException { StatusCode: HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout }
                        or OperationCanceledException or TimeoutException => "timeout",
                    HttpRequestException { StatusCode: null } or IOException when error is not InvalidDataException => "network_error",
                    HttpRequestException httpError when (int?)httpError.StatusCode >= 500 => "network_error",
                    HttpRequestException => "http_error",
                    _ => "invalid_response"
                });
            }

            // Only a controlled outcome and the retry deadline reach SQLite. The
            // provider response and image bytes are released with the shared flight.
            if (result.Image is null)
                cooldown.RememberFailure(identity, provider, lookup,
                    result.CredentialsRejected ? "credentials_rejected" : result.Outcome);
            return result;
        }, _ => false, ct).ConfigureAwait(false) ?? new("invalid_response");
    }

    private async Task<Attempt> LookupTvdbAsync(string type, CorroboratedVideoIds proof, CancellationToken ct,
        string? tmdbReverseId, Func<CorroboratedVideoIds, CancellationToken, Task<Attempt>>? legacyFanart,
        Action? verifyIdentity, Action<string, Attempt> observe)
    {
        var series = type == "tv";
        var kind = series ? "series" : "movie";
        var tvdbId = proof.Tvdb;
        if (tvdbId is null)
        {
            var remote = await tvdb.SearchByRemoteIdAsync(proof.Imdb ?? tmdbReverseId!, ct).ConfigureAwait(false);
            if (remote is null) return new("invalid_response");
            var ids = new HashSet<int>();
            foreach (var row in remote.Value.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object) return new("invalid_response");
                if (!row.TryGetProperty(kind, out var item) || item.ValueKind == JsonValueKind.Null) continue;
                var found = TelevisionCandidates.Number(item, "id");
                if (found is not > 0) return new("invalid_response");
                ids.Add(found.Value);
            }
            if (ids.Count == 0) return new("not_applicable");
            if (ids.Count != 1) return new("identity_conflict");
            tvdbId = ids.Single();
        }

        var source = await tvdb.GetDetailsAsync(series ? TheTvdbVideoType.Series : TheTvdbVideoType.Movie, tvdbId.Value, ct).ConfigureAwait(false);
        if (source is not { } record) return new("invalid_response");
        var idsFromTvdb = CorroboratedVideoIds.From(null, tvdbId);
        var tmdbIds = new HashSet<string>(StringComparer.Ordinal);
        if (record.TryGetProperty("remoteIds", out var remoteIds) && remoteIds.ValueKind == JsonValueKind.Array)
            foreach (var row in remoteIds.EnumerateArray())
            {
                var name = TelevisionCandidates.Text(row, "sourceName");
                if (name is not null && name.Equals("TheMovieDB.com", StringComparison.OrdinalIgnoreCase) &&
                    TelevisionCandidates.Text(row, "id") is { } mappedTmdb)
                    tmdbIds.Add(mappedTmdb);
                if (name is null || name.Equals("IMDb", StringComparison.OrdinalIgnoreCase))
                    idsFromTvdb = idsFromTvdb.Merge(CorroboratedVideoIds.From(TelevisionCandidates.Text(row, "id"), null));
            }
        // Numeric remote IDs also match other namespaces. Only a typed
        // record linking back to the accepted TMDB ID corroborates the match.
        if (tmdbReverseId is not null && (tmdbIds.Count != 1 || !tmdbIds.Contains(tmdbReverseId)))
            return new(tmdbIds.Count == 0 ? "not_applicable" : "identity_conflict");

        var merged = proof.Merge(idsFromTvdb);
        if (merged.Conflict) return new("identity_conflict");

        if (series && tmdbReverseId is not null && legacyFanart is not null)
        {
            verifyIdentity?.Invoke();
            var legacy = await legacyFanart(merged, ct).ConfigureAwait(false);
            observe(ExternalProviderKeys.Fanart, legacy);
            if (legacy.Outcome is not ("absent" or "not_applicable") && !legacy.CredentialsRejected) return legacy;
        }

        if (!record.TryGetProperty("image", out var image) || image.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
            return new("invalid_response");
        var path = image.ValueKind == JsonValueKind.String ? image.GetString() : null;
        if (string.IsNullOrWhiteSpace(path) && record.TryGetProperty("artworks", out var artworks))
        {
            if (artworks.ValueKind != JsonValueKind.Array) return new("invalid_response");
            // v4 poster types for series and movies, respectively.
            foreach (var item in artworks.EnumerateArray())
            {
                if (TelevisionCandidates.Number(item, "type") is not { } artworkType) return new("invalid_response");
                if (artworkType != (series ? 2 : 14)) continue;
                path = TelevisionCandidates.Text(item, "image");
                if (string.IsNullOrWhiteSpace(path)) return new("invalid_response");
                break;
            }
        }
        if (string.IsNullOrWhiteSpace(path)) return new("absent", Ids: merged);
        if (!Uri.TryCreate(new Uri("https://artworks.thetvdb.com/"), path, out var url))
            return new("invalid_response");
        var bytes = await tvdb.DownloadArtworkAsync(url, ct).ConfigureAwait(false);
        return ValidateImage(ExternalProviderKeys.TheTvdb, tvdbId.Value.ToString(CultureInfo.InvariantCulture), url, bytes, merged, ct);
    }

    private async Task<Attempt> LookupOmdbAsync(string type, CorroboratedVideoIds proof, CancellationToken ct)
    {
        var response = await omdb.GetByImdbIdAsync(proof.Imdb!, ct, manual: false).ConfigureAwait(false);
        if (response.Status != OmdbStatus.Found) return new(response.Status switch
        {
            OmdbStatus.Absent => "absent",
            OmdbStatus.ProviderQuota or OmdbStatus.LocalBudget => "quota",
            OmdbStatus.InvalidAuthentication => "authentication",
            OmdbStatus.Timeout => "timeout",
            OmdbStatus.NetworkError or OmdbStatus.UpstreamError => "network_error",
            OmdbStatus.NotConfigured => "not_applicable",
            _ => "invalid_response"
        });
        if (response.Metadata is not { } metadata || metadata.Type != (type == "tv" ? OmdbMediaType.Series : OmdbMediaType.Movie))
            return new("identity_conflict");
        if (metadata.PosterUrl is not { } url) return new(metadata.PosterConfirmedAbsent ? "absent" : "invalid_response");
        var bytes = await access.DownloadOmdbArtworkAsync(url, ct).ConfigureAwait(false);
        return ValidateImage(ExternalProviderKeys.Omdb, proof.Imdb!, url, bytes, proof, ct);
    }

    internal static Attempt ValidateImage(string provider, string id, Uri url, byte[]? bytes, CorroboratedVideoIds proof, CancellationToken ct)
    {
        if (bytes is not { Length: > 0 }) return new("download_error");
        var ext = PosterImageWriter.Validate(bytes, ct) switch
        {
            SKEncodedImageFormat.Jpeg => ".jpg",
            SKEncodedImageFormat.Png => ".png",
            SKEncodedImageFormat.Webp => ".webp",
            _ => null
        };
        return ext is null ? new("invalid_response") : new("available", new(provider, id, url, bytes, ext, proof), proof);
    }
}
