using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Dapper;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Titles;
using Feedarr.Api.Tests;
using Microsoft.AspNetCore.WebUtilities;

internal static class RealReplay
{
    internal sealed record Entry(string Id, string Raw, UnifiedCategory Category, string? RssEvidence,
        int? CategoryId, int? StdCategoryId, int? SpecCategoryId, string? CategoryIds, bool IsDirectRss);
    internal sealed record Capture(string Key, int Status, string ContentType, string BodyBase64, string Origin);
    private sealed record Input(string Engine, Entry[] Entries, Capture[] Captures);

    internal static async Task RunAsync(JsonElement document, JsonSerializerOptions options)
    {
        var input = document.Deserialize<Input>(options)!;
        if (input.Engine is not ("V2" or "V3")) throw new InvalidDataException("engine");
        var captures = input.Captures.ToDictionary(c => c.Key, StringComparer.Ordinal);
        using var process = Process.GetCurrentProcess();
        foreach (var row in input.Entries)
        {
            var missing = new HashSet<string>();
            var calls = new List<string>();
            var origins = new HashSet<string>();
            async Task<HttpResponseMessage?> Replay(HttpRequestMessage req, CancellationToken ct)
            {
                var uri = req.RequestUri!;
                // Authentication is test plumbing only. All data endpoints fail closed.
                if (uri.Host == "id.twitch.tv" && uri.AbsolutePath == "/oauth2/token")
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StringContent("""{"access_token":"offline-fixture","expires_in":3600,"token_type":"bearer"}""") };
                var query = QueryHelpers.ParseQuery(uri.Query)
                    .Where(x => x.Key is not ("api_key" or "key" or "access_token" or "client_secret"))
                    .OrderBy(x => x.Key, StringComparer.Ordinal)
                    .SelectMany(x => x.Value.Select(v => $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(v ?? "")}"));
                var body = req.Method == HttpMethod.Post && req.Content is not null
                    ? ":" + Convert.ToHexString(SHA256.HashData(await req.Content.ReadAsByteArrayAsync(ct))).ToLowerInvariant() : "";
                // Some legacy clients carry a test credential in their API route.
                var path = uri.AbsolutePath.Replace("/theaudiodb-key/", "/{key}/", StringComparison.Ordinal)
                    .Replace("/comicvine-test-key/", "/{key}/", StringComparison.Ordinal);
                var key = $"{req.Method} {uri.Host}{path}?{string.Join('&', query)}{body}";
                calls.Add(key);
                if (!captures.TryGetValue(key, out var capture))
                {
                    missing.Add(key);
                    throw new InvalidDataException("archive-response-missing");
                }
                origins.Add(capture.Origin);
                var response = new HttpResponseMessage((HttpStatusCode)capture.Status)
                { Content = new ByteArrayContent(Convert.FromBase64String(capture.BodyBase64)) };
                response.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(capture.ContentType);
                return response;
            }

            var logger = new DecisionLogger();
            using var rig = new PosterMatchingContractTestRig(PosterContractScenario.GameRawgHit, isolatedV3: true,
                tmdbResponse: Replay, jikanResponse: Replay, igdbResponse: Replay, rawgResponse: Replay, audioResponse: Replay,
                musicBrainzResponse: Replay, booksResponse: Replay, openLibraryResponse: Replay, comicResponse: Replay,
                tvmazeResponse: Replay, fanartResponse: Replay, posterLogger: logger);
            var parsed = new TitleInterpretation(row.Raw).Read(row.Category).Parsed;
            var id = rig.CreateRelease(row.Raw, parsed.TitleClean, parsed.Year, row.Category, parsed.MediaType ?? "unknown");
            using (var db = rig.Database.Open())
            {
                db.Execute("""
                    UPDATE releases SET category_id=@CategoryId,std_category_id=@StdCategoryId,
                     spec_category_id=@SpecCategoryId,category_ids=@CategoryIds,season=@Season,episode=@Episode,raw_json=@RssEvidence WHERE id=@id;
                    UPDATE sources SET source_kind=CASE WHEN @IsDirectRss THEN 'rss' ELSE 'torznab' END WHERE id=1;
                    """, new { id, row.CategoryId, row.StdCategoryId, row.SpecCategoryId, row.CategoryIds, row.IsDirectRss, row.RssEvidence, parsed.Season, parsed.Episode });
            }
            var started = Stopwatch.GetTimestamp();
            var cpu = process.TotalProcessorTime;
            var allocated = GC.GetTotalAllocatedBytes(true);
            string status;
            int? decisionReads = null;
            int? artworkReads = null;
            string? selectedProvider = null;
            string? selectedProviderId = null;
            try
            {
                if (input.Engine == "V2")
                {
                    var result = await rig.Posters.FetchPosterWithEngineAsync(id, default, skipIfExists: true, engine: IsolatedMatchingEngine.V2, logSingle: false);
                    status = result.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    decisionReads = logger.DecisionRequests;
                }
                else
                {
                    var result = await rig.Posters.FetchIsolatedMatchingAsync(id, default, IsolatedMatchingEngine.V3);
                    status = result.Status;
                    decisionReads = result.DecisionRequests;
                    artworkReads = result.ArtworkReads;
                    selectedProvider = result.Identity?.Provider;
                    selectedProviderId = result.Identity?.Id;
                }
            }
            catch (Exception error) when (error is InvalidDataException or HttpRequestException)
            {
                status = error.GetType().Name;
            }
            var wallMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
            var allocatedBytes = GC.GetTotalAllocatedBytes(true) - allocated;
            var published = rig.GetReleaseForPoster(id)!;
            var hasFile = published.PosterFile is { } file && File.Exists(Path.Combine(rig.PostersDirectory, file));
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                row.Id, status, missing, origins, calls, decisionReads, artworkReads, wallMs, cpuMs, allocatedBytes,
                selectedProvider, selectedProviderId,
                provider = published.ExtProvider ?? published.PosterProvider,
                providerId = published.ExtProviderId ?? published.PosterProviderId,
                published = hasFile, posterFileSha256 = hasFile ? Convert.ToHexString(SHA256.HashData(
                    File.ReadAllBytes(Path.Combine(rig.PostersDirectory, published.PosterFile!)))).ToLowerInvariant() : null, failedReason = published.PosterLastError?.Split(';', 2)[0],
                networkTransports = 0
            }, options));
        }
    }
    private sealed class DecisionLogger : ILogger<PosterFetchService>
    {
        internal int? DecisionRequests { get; private set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (state is IEnumerable<KeyValuePair<string, object?>> fields)
                foreach (var field in fields)
                    if (field.Key == "DecisionRequests" && field.Value is int count)
                        DecisionRequests = count;
        }
    }

}
