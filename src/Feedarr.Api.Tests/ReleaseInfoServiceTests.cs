using System.Net;
using Feedarr.Api.Options;
using Feedarr.Api.Controllers;
using Feedarr.Api.Dtos.Updates;
using Microsoft.AspNetCore.Mvc;
using Feedarr.Api.Services.Updates;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Feedarr.Api.Tests;

[CollectionDefinition("Release version environment", DisableParallelization = true)]
public sealed class ReleaseVersionEnvironmentCollection { }

[Collection("Release version environment")]
public sealed class ReleaseInfoServiceTests
{
    private const string Releases = """
        [{"tag_name":"v2.5.17","name":"Release","body":"Changelog","published_at":"2026-10-27T18:12:38Z","html_url":"https://github.com/Guizmos/Feedarr/releases/tag/v2.5.17","prerelease":false}]
        """;

    private const string BetaVersion = "2.5.18-beta.100.sha.aaaaaaa";
    private static readonly string OldRevision = new('a', 40);
    private static readonly string NewRevision = new('b', 40);
    private static readonly string OldConfig = "sha256:" + new string('1', 64);
    private static readonly string NewConfig = "sha256:" + new string('2', 64);
    private static readonly string ImageManifest = "sha256:" + new string('3', 64);
    private const string ReleasesWithPrereleases = """
        [
          {"tag_name":"v9.0.0-beta.2","body":"Beta changelog","prerelease":true},
          {"tag_name":"v9.0.0-dev.2","body":"Dev changelog","prerelease":true},
          {"tag_name":"v2.5.17","body":"Changelog","published_at":"2026-10-27T18:12:38Z"}
        ]
        """;

    [Fact]
    public async Task StableChecksStableGitHubReleasesOnlyAndPreservesCustomInterval()
    {
        using var installation = new Installation("2.5.16");
        var options = new UpdatesOptions { CheckIntervalHours = 9 };
        var service = Create((request, _) =>
        {
            Assert.Equal("api.github.com", request.RequestUri!.Host);
            return Task.FromResult(Response(HttpStatusCode.OK, ReleasesWithPrereleases));
        }, options);

        var result = await service.GetLatestAsync(false, default);

        Assert.Equal("stable", result.Channel);
        Assert.Equal("v2.5.17", result.LatestVersion);
        Assert.Equal("v2.5.17", result.UpdateId);
        Assert.True(result.IsUpdateAvailable);
        Assert.NotNull(result.CheckedAt);
        Assert.Equal("Changelog", Assert.Single(result.Releases).Body);
        Assert.Equal(9, result.CheckIntervalHours);
    }

    [Fact]
    public async Task BetaUsesPublishedDockerImageAndKeepsStableChangelogSeparate()
    {
        using var installation = new Installation("2.5.18-beta-sha.aaaaaaa");
        var registry = new Registry { Revision = NewRevision };

        var result = await Create(registry.Send).GetLatestAsync(false, default);

        Assert.Equal("beta", result.Channel);
        Assert.Null(result.Error);
        Assert.Equal(BetaVersion, result.LatestVersion);
        Assert.Equal("beta:" + OldConfig, result.UpdateId);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("stable", result.ChangelogChannel);
        Assert.Equal("Changelog", Assert.Single(result.Releases).Body);
        Assert.NotNull(result.LatestPublishedAt);
        Assert.Equal(1, result.CheckIntervalHours);
    }

    [Fact]
    public async Task NewGitHubPrereleaseWithoutDockerPublicationDoesNotTriggerUpdate()
    {
        using var installation = new Installation(BetaVersion);
        var registry = new Registry { GitHubReleases = ReleasesWithPrereleases };

        var result = await Create(registry.Send).GetLatestAsync(true, default);

        Assert.Equal(BetaVersion, result.LatestVersion);
        Assert.Null(result.Error);
        Assert.False(result.IsUpdateAvailable);
        Assert.Equal("Beta changelog", Assert.Single(result.Releases).Body);
        Assert.Equal("beta", result.ChangelogChannel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CacheAndForcedEndpointDistinguishSuccessiveBuildsOfSameVersion(bool sameCommit)
    {
        using var installation = new Installation(BetaVersion, "beta", OldRevision, "100.1");
        var registry = new Registry { BuildId = "100.1" };
        var service = Create(registry.Send);
        var first = await service.GetLatestAsync(false, default);
        Assert.False(first.IsUpdateAvailable);
        registry.Revision = sameCommit ? OldRevision : NewRevision;
        registry.BuildId = "100.2";
        registry.ConfigDigest = NewConfig;

        var cached = await service.GetLatestAsync(false, default);
        Assert.Equal(first.CheckedAt, cached.CheckedAt);
        Assert.Equal(first.UpdateId, cached.UpdateId);
        Assert.Equal(1, registry.TagRequests);

        var response = Assert.IsType<OkObjectResult>(await new UpdatesController(service).Latest(force: true));
        var refreshed = Assert.IsType<UpdateCheckDto>(response.Value);
        Assert.Equal(2, registry.TagRequests);
        Assert.Equal("beta", refreshed.Channel);
        Assert.Equal(first.LatestVersion, refreshed.LatestVersion);
        Assert.Equal("beta:" + NewConfig, refreshed.UpdateId);
        Assert.True(refreshed.IsUpdateAvailable);
        Assert.True(refreshed.CheckedAt >= first.CheckedAt);
    }

    [Fact]
    public async Task DockerNetworkErrorRetainsConfirmedVersionAndBackoffButForceRecovers()
    {
        using var installation = new Installation(BetaVersion);
        var registry = new Registry();
        var service = Create(registry.Send);
        var first = await service.GetLatestAsync(false, default);
        registry.Offline = true;

        var failure = await service.GetLatestAsync(true, default);
        Assert.Contains("Docker Hub", failure.Error);
        Assert.Equal(first.LatestVersion, failure.LatestVersion);
        Assert.Equal(first.Releases, failure.Releases);
        Assert.True(failure.CheckedAt >= first.CheckedAt);

        registry.Offline = false;
        var cachedFailure = await service.GetLatestAsync(false, default);
        Assert.Equal(failure.CheckedAt, cachedFailure.CheckedAt);
        Assert.Equal(failure.Error, cachedFailure.Error);
        Assert.Equal(2, registry.TagRequests);

        var recovered = await service.GetLatestAsync(true, default);
        Assert.Null(recovered.Error);
        Assert.Equal(3, registry.TagRequests);
    }

    [Fact]
    public async Task DockerResultDoesNotDependOnGitHubChangelogAvailability()
    {
        using var installation = new Installation(BetaVersion);
        var registry = new Registry { GitHubStatus = HttpStatusCode.ServiceUnavailable, Revision = NewRevision };

        var result = await Create(registry.Send).GetLatestAsync(false, default);

        Assert.Null(result.Error);
        Assert.True(result.IsUpdateAvailable);
        Assert.Empty(result.Releases);
    }

    [Fact]
    public async Task DevUsesItsOwnTagAndDoesNotReuseBetaCacheIfTagIsMissing()
    {
        using var installation = new Installation(BetaVersion);
        var registry = new Registry { Revision = NewRevision };
        var service = Create(registry.Send);
        Assert.True((await service.GetLatestAsync(false, default)).IsUpdateAvailable);

        using var dev = new Installation("2.5.18-dev.100.sha.aaaaaaa", "dev");
        registry.Tag = "dev";
        registry.TagStatus = HttpStatusCode.NotFound;
        var absent = await service.GetLatestAsync(false, default);
        Assert.Equal("dev", absent.Channel);
        Assert.Null(absent.LatestVersion);
        Assert.NotNull(absent.Error);
        Assert.False(absent.IsUpdateAvailable);

        registry.TagStatus = HttpStatusCode.OK;
        var wrongChannel = await service.GetLatestAsync(true, default);
        Assert.NotNull(wrongChannel.Error);
        Assert.False(wrongChannel.IsUpdateAvailable);

        registry.Version = "2.5.18-dev.101.sha.bbbbbbb";
        var published = await service.GetLatestAsync(true, default);
        Assert.Null(published.Error);
        Assert.True(published.IsUpdateAvailable);
        Assert.Equal("dev:" + OldConfig, published.UpdateId);
    }

    [Fact]
    public async Task BetaWithoutInstalledBuildIdentityReportsThatItCannotCompare()
    {
        using var installation = new Installation("2.5.18-beta");
        var result = await Create(new Registry().Send).GetLatestAsync(false, default);

        Assert.Equal("beta", result.Channel);
        Assert.Equal(BetaVersion, result.LatestVersion);
        Assert.NotNull(result.Error);
        Assert.False(result.IsUpdateAvailable);
    }

    [Theory]
    [InlineData("[]", false)]
    [InlineData("null", true)]
    [InlineData("", true)]
    [InlineData("{}", true)]
    public async Task EmptyList_IsDistinctFromInvalidResponse(string json, bool error)
    {
        using var installation = new Installation("2.5.16");
        var result = await Create((_, _) => Task.FromResult(Response(HttpStatusCode.OK, json)))
            .GetLatestAsync(false, default);
        Assert.Empty(result.Releases);
        Assert.Equal(error, result.Error is not null);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(429)]
    [InlineData(500)]
    public async Task HttpFailures_AreNotAnEmptySuccessfulCheck(int status)
    {
        using var installation = new Installation("2.5.16");
        var service = Create((_, _) => Task.FromResult(Response((HttpStatusCode)status, "[]")));
        var response = Assert.IsType<OkObjectResult>(await new UpdatesController(service).Latest());
        var dto = Assert.IsType<UpdateCheckDto>(response.Value);
        Assert.NotNull(dto.Error);
        Assert.Null(dto.LatestRelease);
    }

    [Fact]
    public async Task NetworkFailure_IsReported()
    {
        using var installation = new Installation("2.5.16");
        var result = await Create((_, _) => throw new HttpRequestException("DNS unavailable"))
            .GetLatestAsync(false, default);
        Assert.Contains("connexion", result.Error);
    }

    [Fact]
    public async Task Timeout_IsReported()
    {
        using var installation = new Installation("2.5.16");
        var result = await Create((_, _) => throw new TaskCanceledException("timeout"))
            .GetLatestAsync(false, default);
        Assert.Contains("Délai", result.Error);
    }

    [Fact]
    public async Task FailedRefresh_PreservesCachedChangelogAndReportsFailure()
    {
        using var installation = new Installation("2.5.16");
        var calls = 0;
        var service = Create((_, _) => ++calls == 1
            ? Task.FromResult(Response(HttpStatusCode.OK, Releases))
            : throw new HttpRequestException("offline"));
        await service.GetLatestAsync(false, default);
        var result = await service.GetLatestAsync(true, default);
        Assert.NotNull(result.Error);
        Assert.Equal("Changelog", Assert.Single(result.Releases).Body);
        var cachedFailure = await service.GetLatestAsync(false, default);
        Assert.Equal(result.Error, cachedFailure.Error);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task CallerCancellation_IsNotSwallowed()
    {
        using var installation = new Installation("2.5.16");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Create((_, ct) => Task.FromCanceled<HttpResponseMessage>(ct)).GetLatestAsync(false, cts.Token));
    }

    private static HttpResponseMessage Response(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json) };
    private static ReleaseInfoService Create(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send, UpdatesOptions? options = null) =>
        new(new MemoryCache(new MemoryCacheOptions()), new Factory(send), new Monitor(options), NullLogger<ReleaseInfoService>.Instance);

    private sealed class Installation : IDisposable
    {
        private readonly Dictionary<string, string?> _previous = new();

        public Installation(string version, string? channel = null, string? revision = null, string? buildId = null)
        {
            Set("FEEDARR_VERSION", version);
            Set("FEEDARR_CHANNEL", channel);
            Set("FEEDARR_REVISION", revision);
            Set("FEEDARR_BUILD_ID", buildId);
        }

        private void Set(string key, string? value)
        {
            _previous[key] = Environment.GetEnvironmentVariable(key);
            Environment.SetEnvironmentVariable(key, value);
        }

        public void Dispose()
        {
            foreach (var (key, value) in _previous)
                Environment.SetEnvironmentVariable(key, value);
        }
    }

    private sealed class Registry
    {
        public string Tag { get; set; } = "beta";
        public string Version { get; set; } = BetaVersion;
        public string Revision { get; set; } = OldRevision;
        public string ConfigDigest { get; set; } = OldConfig;
        public string? BuildId { get; set; }
        public string GitHubReleases { get; set; } = Releases;
        public HttpStatusCode GitHubStatus { get; set; } = HttpStatusCode.OK;
        public HttpStatusCode TagStatus { get; set; } = HttpStatusCode.OK;
        public int TagRequests { get; private set; }
        public bool Offline { get; set; }

        public Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken _)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "api.github.com")
                return Task.FromResult(Response(GitHubStatus, GitHubReleases));
            if (uri.Host == "auth.docker.io")
            {
                Assert.Null(request.Headers.Authorization);
                return Task.FromResult(Response(HttpStatusCode.OK, """{"token":"anonymous-pull-token"}"""));
            }

            Assert.Equal("registry-1.docker.io", uri.Host);
            Assert.Equal("anonymous-pull-token", request.Headers.Authorization?.Parameter);
            var path = uri.AbsolutePath;
            Assert.StartsWith("/v2/guizmos/feedarr/", path);
            if (path.EndsWith($"/manifests/{Tag}", StringComparison.Ordinal))
            {
                TagRequests++;
                Assert.True(request.Headers.CacheControl?.NoCache);
                if (Offline)
                    throw new HttpRequestException("offline");
                return Task.FromResult(Response(TagStatus, $$"""
                    {"manifests":[
                      {"platform":{"os":"unknown","architecture":"unknown"},"digest":"attestation"},
                      {"platform":{"os":"linux","architecture":"amd64"},"digest":"{{ImageManifest}}"},
                      {"platform":{"os":"linux","architecture":"arm64"},"digest":"{{ImageManifest}}"}
                    ]}
                    """));
            }

            var json = path.EndsWith($"/manifests/{ImageManifest}", StringComparison.Ordinal)
                ? $$"""{"config":{"digest":"{{ConfigDigest}}"} }"""
                : path.EndsWith($"/blobs/{ConfigDigest}", StringComparison.Ordinal)
                    ? $$"""
                        {"config":{"Labels":{
                          "org.opencontainers.image.version":"{{Version}}",
                          "org.opencontainers.image.revision":"{{Revision}}",
                          "org.opencontainers.image.created":"2026-10-28T18:12:38Z"
                        },"Env":["FEEDARR_BUILD_ID={{BuildId}}"]} }
                        """
                    : throw new InvalidOperationException($"Unexpected request {uri}");
            return Task.FromResult(Response(HttpStatusCode.OK, json));
        }
    }

    private sealed class Factory(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(send));
    }
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request, ct);
    }
    private sealed class Monitor(UpdatesOptions? options) : IOptionsMonitor<UpdatesOptions>
    {
        public UpdatesOptions CurrentValue { get; } = options ?? new();
        public UpdatesOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<UpdatesOptions, string?> listener) => null;
    }
}
