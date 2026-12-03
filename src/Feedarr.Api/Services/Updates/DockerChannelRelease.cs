using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Feedarr.Api.Services.Updates;

internal sealed record DockerChannelRelease(
    string Version, string Revision, string? BuildId, DateTimeOffset? PublishedAt, string ConfigDigest)
{
    internal static async Task<DockerChannelRelease> FetchAsync(
        HttpClient client, string channel, CancellationToken ct)
    {
        const string repository = "guizmos/feedarr";
        const string registry = "https://registry-1.docker.io/v2/" + repository;
        using var authorization = await GetJsonAsync(
            client, "https://auth.docker.io/token?service=registry.docker.io&scope=repository:" + repository + ":pull",
            null, false, ct);
        var token = ReadString(authorization.RootElement, "token");
        if (string.IsNullOrWhiteSpace(token))
            throw new JsonException("Docker Hub returned no pull token.");

        using var tagged = await GetJsonAsync(client, $"{registry}/manifests/{channel}", token, true, ct);
        var manifest = tagged.RootElement;
        string configDigest;
        if (manifest.TryGetProperty("manifests", out var platforms))
        {
            // Skip attestations and select the image for this installation.
            var architecture = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "amd64";
            var target = platforms.EnumerateArray().FirstOrDefault(candidate =>
                candidate.TryGetProperty("platform", out var platform)
                && ReadString(platform, "os") == "linux"
                && ReadString(platform, "architecture") == architecture);
            var imageDigest = RequireDigest(target);
            using var image = await GetJsonAsync(client, $"{registry}/manifests/{imageDigest}", token, true, ct);
            configDigest = RequireDigest(image.RootElement.GetProperty("config"));
        }
        else
        {
            configDigest = RequireDigest(manifest.GetProperty("config"));
        }

        using var config = await GetJsonAsync(client, $"{registry}/blobs/{configDigest}", token, false, ct);
        var imageConfig = config.RootElement.GetProperty("config");
        var labels = imageConfig.GetProperty("Labels");
        var version = ReadString(labels, "org.opencontainers.image.version");
        var revision = ReadString(labels, "org.opencontainers.image.revision");
        if (string.IsNullOrWhiteSpace(version) || !IsRevision(revision))
            throw new JsonException("The published image has no valid version and revision.");

        var environment = imageConfig.TryGetProperty("Env", out var variables)
            ? variables.EnumerateArray().Select(value => value.GetString()).ToArray()
            : Array.Empty<string?>();
        var publishedChannel = ReadEnvironment(environment, "FEEDARR_CHANNEL");
        if ((string.IsNullOrEmpty(publishedChannel) ? ReleaseInfoService.DetectChannel(version) : publishedChannel) != channel)
            throw new JsonException("The published image belongs to a different release channel.");

        var buildId = ReadEnvironment(environment, "FEEDARR_BUILD_ID");
        var created = ReadString(labels, "org.opencontainers.image.created") ?? ReadString(config.RootElement, "created");
        return new DockerChannelRelease(version, revision!, buildId,
            DateTimeOffset.TryParse(created, out var date) ? date : null, configDigest);
    }

    internal static bool IsRevision(string? revision) =>
        revision is not null && Regex.IsMatch(revision, @"\A[0-9a-fA-F]{7,40}\z");

    private static string? ReadEnvironment(IEnumerable<string?> environment, string key)
    {
        var prefix = key + "=";
        return environment.FirstOrDefault(value => value?.StartsWith(prefix, StringComparison.Ordinal) == true)?[prefix.Length..];
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string RequireDigest(JsonElement element)
    {
        var digest = ReadString(element, "digest");
        if (digest is null || !Regex.IsMatch(digest, @"\Asha256:[0-9a-f]{64}\z"))
            throw new JsonException("Docker Hub returned an invalid image descriptor.");
        return digest;
    }

    private static async Task<JsonDocument> GetJsonAsync(
        HttpClient client, string uri, string? token, bool manifest, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (manifest)
        {
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
            request.Headers.Accept.ParseAdd("application/vnd.oci.image.index.v1+json");
            request.Headers.Accept.ParseAdd("application/vnd.oci.image.manifest.v1+json");
            request.Headers.Accept.ParseAdd("application/vnd.docker.distribution.manifest.list.v2+json");
            request.Headers.Accept.ParseAdd("application/vnd.docker.distribution.manifest.v2+json");
        }

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }
}
