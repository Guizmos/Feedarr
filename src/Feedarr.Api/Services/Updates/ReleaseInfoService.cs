using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Feedarr.Api.Options;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Feedarr.Api.Services.Updates;

public sealed record LatestReleaseInfo(
    string TagName,
    string Name,
    string Body,
    DateTimeOffset? PublishedAt,
    string HtmlUrl,
    bool IsPrerelease);

public sealed record UpdateCheckResult(
    bool Enabled,
    string CurrentVersion,
    bool IsUpdateAvailable,
    int CheckIntervalHours,
    LatestReleaseInfo? LatestRelease,
    IReadOnlyList<LatestReleaseInfo> Releases,
    string? Error = null)
{
    public string Channel { get; init; } = "stable";
    public string? LatestVersion { get; init; }
    public string? UpdateId { get; init; }
    public DateTimeOffset? LatestPublishedAt { get; init; }
    public DateTimeOffset? CheckedAt { get; init; }
    public string ChangelogChannel { get; init; } = "stable";
}

public sealed class ReleaseInfoService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IMemoryCache _cache;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptionsMonitor<UpdatesOptions> _options;
    private readonly ILogger<ReleaseInfoService> _log;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public ReleaseInfoService(
        IMemoryCache cache,
        IHttpClientFactory httpClientFactory,
        IOptionsMonitor<UpdatesOptions> options,
        ILogger<ReleaseInfoService> log)
    {
        _cache = cache;
        _httpClientFactory = httpClientFactory;
        _options = options;
        _log = log;
    }

    public async Task<UpdateCheckResult> GetLatestAsync(bool forceRefresh, CancellationToken ct)
    {
        var cfg = Normalize(_options.CurrentValue);
        var currentVersion = ResolveCurrentVersion();
        var channel = NormalizeChannel(Environment.GetEnvironmentVariable("FEEDARR_CHANNEL"))
            ?? DetectChannel(currentVersion) ?? "stable";
        var usesDocker = channel != "stable";

        if (!cfg.Enabled || (!usesDocker && (cfg.RepoOwner.Length == 0 || cfg.RepoName.Length == 0)))
        {
            return new UpdateCheckResult(false, currentVersion, false, cfg.CheckIntervalHours,
                null, Array.Empty<LatestReleaseInfo>()) { Channel = channel };
        }

        var cacheKey = ("updates:channel-release", channel, cfg);
        var cached = _cache.Get<CachedReleaseState>(cacheKey);
        if (!forceRefresh && cached is not null && DateTimeOffset.UtcNow < cached.ExpiresAtUtc)
            return BuildResult(cfg, channel, currentVersion, cached);

        await _refreshLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            cached = _cache.Get<CachedReleaseState>(cacheKey);
            if (!forceRefresh && cached is not null && DateTimeOffset.UtcNow < cached.ExpiresAtUtc)
                return BuildResult(cfg, channel, currentVersion, cached);

            var releases = cached?.Releases ?? Array.Empty<LatestReleaseInfo>();
            var docker = cached?.Docker;
            var changelogTask = usesDocker ? FetchChangelogAsync(cfg, channel, releases, ct) : null;
            var failureCount = 0;
            string? error = null;
            try
            {
                if (usesDocker)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(cfg.TimeoutSeconds));
                    using var client = _httpClientFactory.CreateClient("github-updates");
                    docker = await DockerChannelRelease.FetchAsync(client, channel, timeout.Token);
                }
                else
                {
                    releases = await FetchReleasesAsync(cfg, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                failureCount = (cached?.FailureCount ?? 0) + 1;
                error = FetchError(ex, usesDocker);
                _log.LogWarning(ex, "Update check failed for {Channel} (failureCount={FailureCount})",
                    channel, failureCount);
            }

            var checkedAt = DateTimeOffset.UtcNow;
            if (changelogTask is not null)
                releases = await changelogTask.ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            var ttl = failureCount == 0 ? TimeSpan.FromHours(cfg.CheckIntervalHours)
                : TimeSpan.FromMinutes(Math.Min(30, failureCount * 2));
            var state = new CachedReleaseState(releases, docker, checkedAt, checkedAt.Add(ttl), failureCount, error);
            // Keep the last confirmed publication available after expiry in case the next request fails.
            _cache.Set(cacheKey, state, ttl + TimeSpan.FromDays(7));
            return BuildResult(cfg, channel, currentVersion, state);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task<IReadOnlyList<LatestReleaseInfo>> FetchChangelogAsync(
        NormalizedOptions cfg, string channel, IReadOnlyList<LatestReleaseInfo> cached, CancellationToken ct)
    {
        if (cfg.RepoOwner.Length == 0 || cfg.RepoName.Length == 0)
            return cached;

        try
        {
            return await FetchReleasesAsync(cfg, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The caller observes cancellation after completing the publication check.
            return cached;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Changelog fetch failed for {Channel}", channel);
            return cached;
        }
    }

    private static string FetchError(Exception ex, bool usesDocker)
    {
        var source = usesDocker ? "Docker Hub" : "GitHub";
        return ex switch
        {
            HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden }
                => $"{source} refuse la vérification (quota ou accès limité). Réessayez plus tard.",
            HttpRequestException { StatusCode: HttpStatusCode.NotFound } when usesDocker
                => "Aucune image publiée n’a pu être trouvée sur ce canal Docker Hub.",
            OperationCanceledException => $"Délai dépassé lors de la vérification sur {source}.",
            JsonException => $"Métadonnées de mise à jour invalides sur {source}.",
            _ => $"Impossible de vérifier les mises à jour sur {source}. Vérifiez la connexion et les journaux du serveur."
        };
    }

    private static UpdateCheckResult BuildResult(
        NormalizedOptions cfg, string channel, string currentVersion, CachedReleaseState state)
    {
        var changelogChannel = channel;
        var releases = state.Releases.Where(release => ReleaseChannel(release) == channel).ToList();
        if (channel != "stable" && releases.Count == 0)
        {
            changelogChannel = "stable";
            releases = state.Releases.Where(release => ReleaseChannel(release) == "stable").ToList();
        }

        var latest = SelectLatestBySemVer(releases);
        var latestVersion = channel == "stable" ? latest?.TagName : state.Docker?.Version;
        var error = state.Error;
        var available = false;
        if (channel == "stable")
        {
            available = ReleaseVersionComparer.IsUpdateAvailable(currentVersion, latestVersion, allowPrerelease: false);
        }
        else if (state.Docker is { } docker)
        {
            var matchesInstalled = MatchesInstalledDockerBuild(currentVersion, docker);
            available = matchesInstalled == false;
            if (matchesInstalled is null)
                error ??= "Impossible d’identifier la build Docker installée.";
        }

        return new UpdateCheckResult(true, currentVersion, available, cfg.CheckIntervalHours, latest, releases, error)
        {
            Channel = channel,
            LatestVersion = latestVersion,
            LatestPublishedAt = channel == "stable" ? latest?.PublishedAt : state.Docker?.PublishedAt,
            UpdateId = state.Docker is { } image ? $"{channel}:{image.ConfigDigest}" : latestVersion,
            CheckedAt = state.CheckedAt,
            ChangelogChannel = changelogChannel
        };
    }

    private static bool? MatchesInstalledDockerBuild(string currentVersion, DockerChannelRelease image)
    {
        var currentBuildId = Environment.GetEnvironmentVariable("FEEDARR_BUILD_ID");
        if (!string.IsNullOrWhiteSpace(currentBuildId) && !string.IsNullOrWhiteSpace(image.BuildId))
            return string.Equals(currentBuildId, image.BuildId, StringComparison.Ordinal);

        var revision = Environment.GetEnvironmentVariable("FEEDARR_REVISION");
        if (!DockerChannelRelease.IsRevision(revision))
        {
            // Previous beta images embedded the short commit SHA in FEEDARR_VERSION.
            var match = Regex.Match(currentVersion, @"(?:[-.]sha[.-]|\A(?:beta|dev)-)([0-9a-f]{7,40})\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            revision = match.Success ? match.Groups[1].Value : null;
        }

        if (revision is null)
            return null;

        var sharedLength = Math.Min(revision.Length, image.Revision.Length);
        return revision.AsSpan(0, sharedLength).Equals(image.Revision.AsSpan(0, sharedLength),
            StringComparison.OrdinalIgnoreCase);
    }

    private static string? NormalizeChannel(string? channel) => channel?.Trim().ToLowerInvariant() switch
    {
        "stable" => "stable",
        "beta" => "beta",
        "dev" => "dev",
        _ => null
    };

    internal static string? DetectChannel(string version)
    {
        var suffix = ReleaseVersionComparer.TryParse(version, out var parsed)
            ? parsed.PreReleaseSegments.FirstOrDefault()
            : version.Split('-', 2)[0];
        return NormalizeChannel(suffix?.Split('-', 2)[0]);
    }

    private static string? ReleaseChannel(LatestReleaseInfo release)
    {
        if (!ReleaseVersionComparer.TryParse(release.TagName, out var version))
            return null;
        if (!release.IsPrerelease && !version.IsPrerelease)
            return "stable";

        var channel = DetectChannel(release.TagName);
        return channel is "beta" or "dev" ? channel : null;
    }

    private async Task<IReadOnlyList<LatestReleaseInfo>> FetchReleasesAsync(NormalizedOptions cfg, CancellationToken ct)
    {
        using var client = _httpClientFactory.CreateClient("github-updates");
        var baseUrl = cfg.GitHubApiBaseUrl.TrimEnd('/');

        var uri = $"{baseUrl}/repos/{Uri.EscapeDataString(cfg.RepoOwner)}/{Uri.EscapeDataString(cfg.RepoName)}/releases?per_page=10";
        var list = await SendAndReadAsync<List<GitHubReleasePayload>>(client, uri, cfg, ct).ConfigureAwait(false) ?? throw new JsonException("GitHub returned null instead of a release list");
        if (list.Count == 0)
        {
            return Array.Empty<LatestReleaseInfo>();
        }

        var items = new List<LatestReleaseInfo>();
        foreach (var item in list)
        {
            if (item is null || item.Draft)
                continue;
            if (!ReleaseVersionComparer.TryParse(item.TagName, out _))
                continue;

            items.Add(ToLatestReleaseInfo(item));
        }

        return items
            .OrderByDescending(x => x.PublishedAt ?? DateTimeOffset.MinValue)
            .ToList();
    }

    private static LatestReleaseInfo? SelectLatestBySemVer(IReadOnlyList<LatestReleaseInfo> releases)
    {
        if (releases is null || releases.Count == 0)
            return null;

        LatestReleaseInfo? winner = null;
        ReleaseSemVersion winnerVer = default!;
        var hasWinner = false;

        foreach (var release in releases)
        {
            if (!ReleaseVersionComparer.TryParse(release.TagName, out var currentVer))
                continue;

            if (!hasWinner)
            {
                winner = release;
                winnerVer = currentVer;
                hasWinner = true;
                continue;
            }

            if (ReleaseVersionComparer.Compare(currentVer, winnerVer) > 0)
            {
                winner = release;
                winnerVer = currentVer;
            }
        }

        return winner;
    }

    private static LatestReleaseInfo ToLatestReleaseInfo(GitHubReleasePayload payload)
    {
        var tagName = (payload.TagName ?? "").Trim();
        var name = string.IsNullOrWhiteSpace(payload.Name) ? tagName : payload.Name.Trim();
        var body = payload.Body ?? "";
        var htmlUrl = payload.HtmlUrl ?? "";

        return new LatestReleaseInfo(
            TagName: tagName,
            Name: name,
            Body: body,
            PublishedAt: payload.PublishedAt,
            HtmlUrl: htmlUrl,
            IsPrerelease: payload.Prerelease);
    }

    private async Task<T?> SendAndReadAsync<T>(
        HttpClient client,
        string uri,
        NormalizedOptions cfg,
        CancellationToken ct) where T : class
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        req.Headers.UserAgent.ParseAdd("Feedarr-Updates");
        req.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
        if (!string.IsNullOrWhiteSpace(cfg.GitHubToken))
        {
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", cfg.GitHubToken);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(cfg.TimeoutSeconds));

        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync(timeoutCts.Token);
        return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, timeoutCts.Token).ConfigureAwait(false);
    }

    private static NormalizedOptions Normalize(UpdatesOptions? options)
    {
        var source = options ?? new UpdatesOptions();
        return new NormalizedOptions(
            Enabled: source.Enabled,
            RepoOwner: (source.RepoOwner ?? "").Trim(),
            RepoName: (source.RepoName ?? "").Trim(),
            CheckIntervalHours: Math.Clamp(source.CheckIntervalHours <= 0 ? 1 : source.CheckIntervalHours, 1, 168),
            TimeoutSeconds: Math.Clamp(source.TimeoutSeconds <= 0 ? 10 : source.TimeoutSeconds, 2, 120),
            GitHubApiBaseUrl: string.IsNullOrWhiteSpace(source.GitHubApiBaseUrl) ? "https://api.github.com" : source.GitHubApiBaseUrl.Trim(),
            GitHubToken: string.IsNullOrWhiteSpace(source.GitHubToken) ? null : source.GitHubToken.Trim());
    }

    private static string ResolveCurrentVersion()
    {
        var envVersion = Environment.GetEnvironmentVariable("FEEDARR_VERSION");
        if (TryResolveVersion(envVersion, out var resolvedEnv))
            return resolvedEnv;

        var asm = typeof(Program).Assembly;
        var infoVersion = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (TryResolveVersion(infoVersion, out var resolvedInfo))
            return resolvedInfo;

        var asmVersion = asm.GetName().Version?.ToString();
        if (TryResolveVersion(asmVersion, out var resolvedAsm))
            return resolvedAsm;

        return "0.0.0";
    }

    private static bool TryResolveVersion(string? rawValue, out string version)
    {
        version = "";
        if (string.IsNullOrWhiteSpace(rawValue))
            return false;

        var trimmed = rawValue.Trim();
        if (ReleaseVersionComparer.TryParse(trimmed, out var semVer))
        {
            version = ReleaseVersionComparer.ToCanonicalString(semVer);
            return true;
        }

        if (DetectChannel(trimmed) is "beta" or "dev")
        {
            version = trimmed;
            return true;
        }

        return false;
    }

    private sealed record CachedReleaseState(
        IReadOnlyList<LatestReleaseInfo> Releases,
        DockerChannelRelease? Docker,
        DateTimeOffset CheckedAt,
        DateTimeOffset ExpiresAtUtc,
        int FailureCount,
        string? Error);

    private sealed record NormalizedOptions(
        bool Enabled,
        string RepoOwner,
        string RepoName,
        int CheckIntervalHours,
        int TimeoutSeconds,
        string GitHubApiBaseUrl,
        string? GitHubToken);

    private sealed class GitHubReleasePayload
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("body")]
        public string? Body { get; set; }

        [JsonPropertyName("published_at")]
        public DateTimeOffset? PublishedAt { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("prerelease")]
        public bool Prerelease { get; set; }

        [JsonPropertyName("draft")]
        public bool Draft { get; set; }
    }
}
