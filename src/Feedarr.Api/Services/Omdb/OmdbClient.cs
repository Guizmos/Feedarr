using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Feedarr.Api.Services.ExternalProviders;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Security;

namespace Feedarr.Api.Services.Omdb;

public enum OmdbMediaType { Movie, Series, Episode }

public enum OmdbStatus
{
    Found, Absent, NotConfigured, LocalBudget, ProviderQuota, InvalidAuthentication,
    Timeout, NetworkError, InvalidResponse, UpstreamError
}

public sealed record OmdbMetadata(
    string ImdbId, string Title, OmdbMediaType Type, int? StartYear, int? EndYear, bool Ongoing,
    Uri? PosterUrl, string? Plot, string? Genre, string? Runtime, string? Released, string? ImdbRating)
{
    internal bool PosterConfirmedAbsent { get; init; }
}

public sealed record OmdbResult(OmdbStatus Status, OmdbMetadata? Metadata = null);

public sealed class OmdbState : IDisposable
{
    internal ProviderResponseCache Responses { get; } = new();
    public void Dispose() => Responses.Dispose();
}

public sealed class OmdbClient(
    HttpClient http, ActiveExternalProviderConfigResolver config, IExternalProviderLimiter limiter,
    ProviderStatsService stats, OmdbQuota quota, OmdbState state, TimeProvider time)
{
    public const string ApiBase = "https://www.omdbapi.com/";
    private const string ProbeId = "tt1285016";

    public Task<OmdbResult> GetByImdbIdAsync(string imdbId, CancellationToken ct, bool manual = false)
    {
        if (!IsImdbId(imdbId)) throw new ArgumentException("Invalid IMDb ID.", nameof(imdbId));
        return LookupAsync($"i={imdbId}", imdbId, manual, ct);
    }

    public Task<OmdbResult> SearchByTitleAsync(string title, int? year, OmdbMediaType? type, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (title.Length > 250) throw new ArgumentOutOfRangeException(nameof(title));
        if (year is < 1000 or > 9999) throw new ArgumentOutOfRangeException(nameof(year));
        if (type.HasValue && !Enum.IsDefined(type.Value)) throw new ArgumentOutOfRangeException(nameof(type));

        var query = $"t={Uri.EscapeDataString(title.Trim())}";
        if (year.HasValue) query += FormattableString.Invariant($"&y={year.Value}");
        if (type.HasValue) query += $"&type={type.Value.ToString().ToLowerInvariant()}";
        return LookupAsync(query, null, manual: true, ct);
    }

    internal Task<OmdbResult> TestConnectionAsync(IReadOnlyDictionary<string, string?> auth, CancellationToken ct)
    {
        var key = auth.GetValueOrDefault("apiKey")?.Trim();
        return string.IsNullOrEmpty(key)
            ? Task.FromResult(new OmdbResult(OmdbStatus.NotConfigured))
            : SendAsync(key, $"i={ProbeId}", ProbeId, manual: true, retry: false, ct);
    }

    private async Task<OmdbResult> LookupAsync(string query, string? imdbId, bool manual, CancellationToken ct)
    {
        var active = config.Resolve(ExternalProviderKeys.Omdb);
        var key = active.Auth.GetValueOrDefault("apiKey")?.Trim();
        if (!active.Enabled || string.IsNullOrEmpty(key)) return new(OmdbStatus.NotConfigured);
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        var cacheKey = $"{fingerprint}:{query}";
        var answer = await state.Responses.GetAsync<OmdbResult>(cacheKey,
            async token => await SendAsync(key, query, imdbId, manual, retry: true, token).ConfigureAwait(false), Cacheable, ct).ConfigureAwait(false);
        if (manual && answer?.Status == OmdbStatus.LocalBudget)
        {
            // A manual caller may have joined an automatic request at its budget limit.
            answer = await state.Responses.GetAsync<OmdbResult>(cacheKey + ":manual",
                async token => await SendAsync(key, query, imdbId, manual: true, retry: true, token).ConfigureAwait(false), Cacheable, ct).ConfigureAwait(false);
            if (answer is not null) state.Responses.Remember(cacheKey, answer, Cacheable);
        }
        return answer ?? new(OmdbStatus.InvalidResponse);
    }

    private static bool Cacheable(OmdbResult result) => result.Status is OmdbStatus.Found or OmdbStatus.Absent;

    private Task<OmdbResult> SendAsync(string key, string query, string? imdbId, bool manual, bool retry, CancellationToken ct) =>
        limiter.RunAsync(ProviderKind.Omdb, async token =>
        {
            var result = await SendOnceAsync(key, query, imdbId, manual, token).ConfigureAwait(false);
            if (!retry || result.Status is not (OmdbStatus.NetworkError or OmdbStatus.Timeout or OmdbStatus.UpstreamError))
                return result;

            await Task.Delay(TimeSpan.FromMilliseconds(250), time, token).ConfigureAwait(false);
            var retried = await SendOnceAsync(key, query, imdbId, manual, token).ConfigureAwait(false);
            return retried.Status == OmdbStatus.LocalBudget ? result : retried;
        }, ct);

    private async Task<OmdbResult> SendOnceAsync(string key, string query, string? imdbId, bool manual, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            new Uri($"{ApiBase}?{query}&r=json&apikey={Uri.EscapeDataString(key)}"));
        request.Options.Set(OmdbQuotaHandler.Manual, manual);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var watch = Stopwatch.StartNew();
        var success = false;
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retryAfter = response.Headers.RetryAfter;
                quota.Suspend(retryAfter?.Date ?? time.GetUtcNow() + retryAfter?.Delta);
                return new(OmdbStatus.ProviderQuota);
            }
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return new(OmdbStatus.InvalidAuthentication);
            if (response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout) return new(OmdbStatus.Timeout);
            if ((int)response.StatusCode >= 500) return new(OmdbStatus.UpstreamError);
            if (!response.IsSuccessStatusCode) return new(OmdbStatus.InvalidResponse);

            var data = await TelevisionCandidates.ReadAsync(response, deadline.Token).ConfigureAwait(false);
            var result = data.HasValue ? Parse(data.Value, imdbId) : new(OmdbStatus.InvalidResponse);
            if (result.Status == OmdbStatus.ProviderQuota) quota.Suspend();
            success = Cacheable(result);
            return result;
        }
        catch (OmdbQuotaException blocked) { return new(blocked.Status); }
        catch (SsrfBlockedException) { return new(OmdbStatus.InvalidResponse); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(OmdbStatus.Timeout); }
        catch (TimeoutException) { return new(OmdbStatus.Timeout); }
        catch (HttpRequestException) { return new(OmdbStatus.NetworkError); }
        catch (Exception error) when (error is JsonException or InvalidDataException) { return new(OmdbStatus.InvalidResponse); }
        catch (IOException) { return new(OmdbStatus.NetworkError); }
        finally
        {
            if (request.Options.TryGetValue(OmdbQuotaHandler.Reserved, out var reserved) && reserved)
                stats.RecordExternal(ExternalProviderKeys.Omdb, success, watch.ElapsedMilliseconds);
        }
    }

    private static OmdbResult Parse(JsonElement data, string? expectedId)
    {
        var status = Text(data, "Response");
        if (string.Equals(status, "False", StringComparison.OrdinalIgnoreCase))
        {
            var error = Text(data, "Error")?.TrimEnd('.', '!').ToLowerInvariant();
            return new(error switch
            {
                "movie not found" or "series not found" or "episode not found" => OmdbStatus.Absent,
                "request limit reached" or "daily request limit reached" => OmdbStatus.ProviderQuota,
                "invalid api key" or "no api key provided" or "api key is not activated" => OmdbStatus.InvalidAuthentication,
                _ => OmdbStatus.InvalidResponse
            });
        }

        var imdbId = Text(data, "imdbID");
        var title = Text(data, "Title");
        var type = Text(data, "Type") switch
        {
            "movie" => OmdbMediaType.Movie,
            "series" => OmdbMediaType.Series,
            "episode" => OmdbMediaType.Episode,
            _ => (OmdbMediaType?)null
        };
        if (!string.Equals(status, "True", StringComparison.OrdinalIgnoreCase) || imdbId is null || !IsImdbId(imdbId)
            || (expectedId is not null && expectedId != imdbId) || title is null || !type.HasValue)
            return new(OmdbStatus.InvalidResponse);

        var year = Text(data, "Year");
        var years = year?.Split(new[] { '-', '–', '—' }, StringSplitOptions.TrimEntries);
        var start = ReadYear(years?.FirstOrDefault());
        var end = years?.Length == 2 ? ReadYear(years[1]) : null;
        var ongoing = start.HasValue && years?.Length == 2 && years[1].Length == 0;
        return new(OmdbStatus.Found, new(imdbId, title, type.Value, start, end, ongoing, ReadPoster(data),
            Text(data, "Plot"), Text(data, "Genre"), Text(data, "Runtime"), Text(data, "Released"), Text(data, "imdbRating"))
        {
            PosterConfirmedAbsent = string.Equals(TelevisionCandidates.Text(data, "Poster")?.Trim(), "N/A", StringComparison.OrdinalIgnoreCase)
        });
    }

    private static Uri? ReadPoster(JsonElement data) =>
        Uri.TryCreate(Text(data, "Poster"), UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0
        && uri.HostNameType == UriHostNameType.Dns && !OutboundDestinationPolicy.IsForbiddenHost(uri.IdnHost)
        ? uri : null;

    private static bool IsImdbId(string id) => Regex.IsMatch(id, @"\Att[0-9]{7,10}\z") && id[2..].Any(c => c != '0');
    private static int? ReadYear(string? year) =>
        year is { Length: 4 } && int.TryParse(year, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= 1000
            ? value : null;

    private static string? Text(JsonElement data, string name)
    {
        var value = TelevisionCandidates.Text(data, name)?.Trim();
        return string.IsNullOrEmpty(value) || string.Equals(value, "N/A", StringComparison.OrdinalIgnoreCase) ? null : value;
    }
}
