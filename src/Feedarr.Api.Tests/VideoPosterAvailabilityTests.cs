using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;

namespace Feedarr.Api.Tests;

public sealed class VideoPosterAvailabilityTests
{
    [Theory]
    [InlineData(200, """{"tvposter":[]}""", "absent", 422)]
    [InlineData(200, """{"thetvdb_id":3001}""", "absent", 422)]
    [InlineData(200, "{}", "invalid_response", 422)]
    [InlineData(401, "{}", "authentication", 422)]
    [InlineData(429, "{}", "quota", 422)]
    [InlineData(408, "{}", "timeout", 422)]
    [InlineData(503, "{}", "http_error", 422)]
    [InlineData(0, "", "provider_network", 503)]
    [InlineData(-1, "", "provider_timeout", 503)]
    public async Task TmdbAndFanartSeparateAbsenceFromFailedEvidence(int httpStatus, string body, string outcome, int resultStatus)
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.SeriesTvmazeMissTmdb, completeTmdbMetadata: true,
            tmdbResponse: (request, _) =>
            {
                var uri = request.RequestUri!;
                return Task.FromResult<HttpResponseMessage?>(uri.AbsolutePath switch
                {
                    "/3/tv/600/images" => Json(new { id = 600, posters = Array.Empty<object>() }),
                    "/3/tv/600" when uri.Query.Contains("append_to_response=external_ids") =>
                        Json(new { id = 600, external_ids = new { tvdb_id = 3001, imdb_id = "tt1234567" } }),
                    "/3/tv/600" => Json(new { id = 600, name = "Show", poster_path = (string?)null }),
                    _ => null
                });
            },
            fanartResponse: (request, _) =>
            {
                Assert.Equal("/v3/tv/3001", request.RequestUri!.AbsolutePath);
                if (httpStatus == 0) throw new HttpRequestException("private URL");
                if (httpStatus == -1) throw new TimeoutException("private URL");
                return Task.FromResult<HttpResponseMessage?>(new((HttpStatusCode)httpStatus)
                {
                    Content = new StringContent(body)
                });
            });
        var id = rig.IngestRelease("Show.S01E02.1080p.WEB.H264-TEAM", UnifiedCategory.Serie);
        using (var db = rig.Database.Open())
            db.Execute("UPDATE releases SET raw_json=@json WHERE id=@id",
                new { id, json = JsonSerializer.Serialize(new RssMatchingEvidence(1, 600, null, null, null)) });

        var result = await rig.FetchAsync(id);
        var release = rig.GetReleaseForPoster(id)!;
        Assert.False(result.Ok);
        Assert.Equal(resultStatus, result.StatusCode);
        Assert.Null(release.TmdbId);
        Assert.Null(release.PosterFile);
        Assert.Contains(outcome.StartsWith("provider_", StringComparison.Ordinal) ? outcome : $"outcome={outcome}", release.PosterLastError);
        Assert.Equal(outcome == "absent", release.PosterLastError!.Contains(":selected_identity_poster_unavailable", StringComparison.Ordinal));
        Assert.DoesNotContain("private URL", release.PosterLastError);
    }

    [Fact]
    public async Task TvmazeRecordsAbsenceAndPreservesAnExistingPosterDuringRefresh()
    {
        var noImage = false;
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.SeriesTvmazeHit, completeTmdbMetadata: true,
            tvmazeResponse: (request, _) =>
            {
                if (!noImage || request.RequestUri!.AbsolutePath != "/shows/3001") return Task.FromResult<HttpResponseMessage?>(null);
                return Task.FromResult<HttpResponseMessage?>(Json(new
                {
                    id = 3001, name = "Show Tvmaze Hit", premiered = "2015-01-01",
                    externals = new { thetvdb = 3001, imdb = "tt1234567" },
                    image = (object?)null
                }));
            });
        var id = rig.CreateRelease("Show Tvmaze Hit (2015)", "Show Tvmaze Hit", 2015, UnifiedCategory.Serie, "series");
        Assert.True((await rig.FetchAsync(id)).Ok);
        var before = rig.GetReleaseForPoster(id)!;
        Assert.Equal("tvmaze", before.ExtProvider);
        noImage = true;

        var result = await rig.Posters.FetchPosterAsync(id, default, false, skipIfExists: false);
        Assert.False(result.Ok);
        Assert.Equal("local_poster_available", JsonSerializer.SerializeToElement(result.Body).GetProperty("reason").GetString());
        var after = rig.GetReleaseForPoster(id)!;
        Assert.Equal(before.PosterFile, after.PosterFile);
        Assert.Equal(before.ExtProviderId, after.ExtProviderId);
        Assert.Contains("primary=absent", after.PosterLastError);
        Assert.Equal(1, rig.TvmazeImageRequests);
    }

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
}
