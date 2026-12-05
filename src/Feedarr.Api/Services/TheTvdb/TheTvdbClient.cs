using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Feedarr.Api.Services.ExternalProviders;
using Feedarr.Api.Services.Matching;

namespace Feedarr.Api.Services.TheTvdb;

public enum TheTvdbVideoType { Series, Movie }

public sealed class TheTvdbState : IDisposable
{
    internal ProviderResponseCache Tokens { get; } = new(TimeSpan.FromDays(27));
    internal ProviderResponseCache Metadata { get; } = new();

    public void Dispose()
    {
        Tokens.Dispose();
        Metadata.Dispose();
    }
}

public sealed class TheTvdbClient(
    HttpClient http,
    ActiveExternalProviderConfigResolver config,
    IExternalProviderLimiter limiter,
    ProviderStatsService stats,
    TheTvdbState state)
{
    public const string ApiBase = "https://api4.thetvdb.com/v4/";
    private const int MaxArtworkBytes = 10 * 1024 * 1024;

    // Extended records include remoteIds and image/artwork metadata.
    public Task<JsonElement?> GetDetailsAsync(TheTvdbVideoType type, int id, CancellationToken ct)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        var resource = type switch
        {
            TheTvdbVideoType.Series => "series",
            TheTvdbVideoType.Movie => "movies",
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
        return GetAsync(FormattableString.Invariant($"{resource}/{id}/extended"),
            value => value.ValueKind == JsonValueKind.Object && value.TryGetProperty("id", out var returned)
                && returned.ValueKind == JsonValueKind.Number && returned.TryGetInt32(out var number) && number == id, ct);
    }

    public Task<JsonElement?> SearchAsync(TheTvdbVideoType type, string title, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (title.Length > 250) throw new ArgumentOutOfRangeException(nameof(title));
        var kind = type switch
        {
            TheTvdbVideoType.Series => "series",
            TheTvdbVideoType.Movie => "movie",
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
        return GetAsync($"search?type={kind}&limit=10&query={Uri.EscapeDataString(title.Trim())}",
            value => value.ValueKind == JsonValueKind.Array, ct);
    }

    public Task<JsonElement?> SearchByRemoteIdAsync(string remoteId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remoteId);
        if (remoteId.Length > 100 ||
            remoteId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new ArgumentException("Invalid remote ID.", nameof(remoteId));
        return GetAsync($"search/remoteid/{remoteId}", value => value.ValueKind == JsonValueKind.Array, ct,
            emptyRemoteResult: true);
    }

    public async Task<byte[]?> DownloadArtworkAsync(Uri artwork, CancellationToken ct)
    {
        if (!artwork.IsAbsoluteUri || artwork.Scheme != Uri.UriSchemeHttps || !artwork.IsDefaultPort ||
            !string.Equals(artwork.Host, "artworks.thetvdb.com", StringComparison.OrdinalIgnoreCase) ||
            artwork.UserInfo.Length != 0 || !artwork.AbsolutePath.StartsWith("/banners/", StringComparison.Ordinal))
            throw new ArgumentException("Invalid TheTVDB artwork URL.", nameof(artwork));

        if (ActiveCredentials() is null) return null;
        using var request = new HttpRequestMessage(HttpMethod.Get, artwork);
        return await SendAsync(request, async (response, token) =>
        {
            if (response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true ||
                response.Content.Headers.ContentLength > MaxArtworkBytes)
                throw new InvalidDataException("thetvdb_invalid_artwork");

            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, token).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > MaxArtworkBytes) throw new InvalidDataException("thetvdb_invalid_artwork");
                buffer.Write(chunk, 0, read);
            }
            if (buffer.Length == 0) throw new InvalidDataException("thetvdb_invalid_artwork");
            return buffer.ToArray();
        }, ct).ConfigureAwait(false);
    }

    internal async Task<bool> TestConnectionAsync(IReadOnlyDictionary<string, string?> auth, CancellationToken ct)
    {
        var credentials = ReadCredentials(auth);
        if (credentials is null) return false;
        await LoginAsync(credentials, ct).ConfigureAwait(false);
        return true;
    }

    private async Task<JsonElement?> GetAsync(string path, Func<JsonElement, bool> valid, CancellationToken ct, bool emptyRemoteResult = false)
    {
        var credentials = ActiveCredentials();
        if (credentials is null) return null;
        var response = await state.Metadata.GetAsync<VideoEvidenceResponse>($"{credentials.Fingerprint}:{path}", async token =>
        {
            var bearer = await GetTokenAsync(credentials, token).ConfigureAwait(false);
            try { return await ReadRecordAsync(path, bearer, valid, emptyRemoteResult, token).ConfigureAwait(false); }
            catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.Unauthorized)
            {
                state.Tokens.RemoveIfCurrent(credentials.Fingerprint, bearer);
                bearer = await GetTokenAsync(credentials, token).ConfigureAwait(false);
                try { return await ReadRecordAsync(path, bearer, valid, emptyRemoteResult, token).ConfigureAwait(false); }
                catch (HttpRequestException retry) when (retry.StatusCode == HttpStatusCode.Unauthorized)
                {
                    state.Tokens.RemoveIfCurrent(credentials.Fingerprint, bearer);
                    throw;
                }
            }
        }, _ => true, ct).ConfigureAwait(false);
        return response?.Value;
    }

    private async Task<VideoEvidenceResponse?> ReadRecordAsync(
        string path, string bearer, Func<JsonElement, bool> valid, bool emptyRemoteResult, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(ApiBase + path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        try
        {
            return await SendAsync(request, async (response, token) =>
            {
                var value = await ReadDataAsync(response, token).ConfigureAwait(false);
                if (emptyRemoteResult && value.ValueKind == JsonValueKind.Null)
                    return new VideoEvidenceResponse(JsonSerializer.SerializeToElement(Array.Empty<object>()));
                if (!valid(value)) throw new InvalidDataException("thetvdb_invalid_record");
                return new VideoEvidenceResponse(value);
            }, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound) { return null; }
    }

    private async Task<string> GetTokenAsync(Credentials credentials, CancellationToken ct) =>
        await state.Tokens.GetAsync<string>(credentials.Fingerprint, token => LoginAsync(credentials, token),
            _ => true, ct).ConfigureAwait(false) ?? throw new InvalidDataException("thetvdb_invalid_token");

    internal sealed class CredentialsRejectedException() :
        HttpRequestException("thetvdb_credentials_rejected", null, HttpStatusCode.Unauthorized);

    private async Task<string?> LoginAsync(Credentials credentials, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(ApiBase + "login"));
        var payload = new Dictionary<string, string> { ["apikey"] = credentials.ApiKey };
        if (credentials.Pin is { } pin) payload["pin"] = pin;
        request.Content = JsonContent.Create(payload);
        try
        {
            return await SendAsync(request, async (response, token) =>
            {
                var value = await ReadDataAsync(response, token).ConfigureAwait(false);
                if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("token", out var bearer) ||
                    bearer.ValueKind != JsonValueKind.String || bearer.GetString() is not { Length: > 0 and <= 4096 } result ||
                    result.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_' or '~' or '+' or '/' or '=')))
                    throw new InvalidDataException("thetvdb_invalid_token");
                return result;
            }, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new CredentialsRejectedException();
        }
    }

    private Task<T> SendAsync<T>(HttpRequestMessage request,
        Func<HttpResponseMessage, CancellationToken, Task<T>> read, CancellationToken ct) =>
        limiter.RunAsync(ProviderKind.TheTvdb, async token =>
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(20));
            var watch = Stopwatch.StartNew();
            var success = false;
            try
            {
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var result = await read(response, deadline.Token).ConfigureAwait(false);
                success = true;
                return result;
            }
            finally { stats.RecordExternal(ExternalProviderKeys.TheTvdb, success, watch.ElapsedMilliseconds); }
        }, ct);

    private static async Task<JsonElement> ReadDataAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var body = await TelevisionCandidates.ReadAsync(response, ct).ConfigureAwait(false) ?? default;
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("status", out var status) ||
            status.ValueKind != JsonValueKind.String || status.GetString() != "success" ||
            !body.TryGetProperty("data", out var data))
            throw new InvalidDataException("thetvdb_invalid_response");
        return data;
    }

    private Credentials? ActiveCredentials()
    {
        var active = config.Resolve(ExternalProviderKeys.TheTvdb);
        return active.Enabled ? ReadCredentials(active.Auth) : null;
    }

    private static Credentials? ReadCredentials(IReadOnlyDictionary<string, string?> auth)
    {
        var key = auth.GetValueOrDefault("apiKey")?.Trim();
        if (string.IsNullOrEmpty(key)) return null;
        var pin = auth.GetValueOrDefault("pin")?.Trim();
        if (pin == "") pin = null;
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[] { key, pin }))));
        return new(key, pin, fingerprint);
    }

    private sealed class Credentials(string apiKey, string? pin, string fingerprint)
    {
        internal string ApiKey { get; } = apiKey;
        internal string? Pin { get; } = pin;
        internal string Fingerprint { get; } = fingerprint;
    }
}
