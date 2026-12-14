using System.Net;
using System.Text;
using System.Text.Json;
using Dapper;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Tmdb;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.WebUtilities;

namespace Feedarr.Api.Tests;

public sealed class MatchingV3IntegrationTests
{
    private const string Movie = "The.Matrix.(1999).1080p.BluRay";
    private static long Film(PosterMatchingContractTestRig rig) => rig.CreateRelease(Movie, "The Matrix", 1999, UnifiedCategory.Film, "movie");
    private static Task<PosterFetchService.IsolatedMatchingResult> Run(PosterMatchingContractTestRig rig, long id, CancellationToken ct = default)
        => rig.Posters.FetchIsolatedMatchingAsync(id, ct, IsolatedMatchingEngine.V3);

    private static void AssertNoPublication(PosterMatchingContractTestRig rig, long id)
    {
        var row = rig.GetReleaseForPoster(id)!;
        Assert.Null(row.PosterFile);
        Assert.Null(row.ExtProviderId);
        using var conn = rig.Database.Open();
        Assert.Null(conn.ExecuteScalar<string?>("SELECT matching_v3_proof FROM releases WHERE id=@id", new { id }));
        Assert.Empty(Directory.Exists(rig.PostersDirectory) ? Directory.GetFiles(rig.PostersDirectory) : []);
    }

    [Theory]
    [InlineData("MovieTmdbHit", UnifiedCategory.Film, Movie, "tmdb")]
    [InlineData("SeriesTvmazeHit", UnifiedCategory.Serie, "Show.Tvmaze.Hit.S01E02.1080p.WEB.x264-GRP", "tvmaze")]
    [InlineData("SeriesTvmazeHit", UnifiedCategory.Emission, "Show.Tvmaze.Hit.S01E02.1080p.WEB.x264-GRP", "tvmaze")]
    [InlineData("SeriesTvmazeHit", UnifiedCategory.Spectacle, "Show.Tvmaze.Hit.S01E02.1080p.WEB.x264-GRP", "tvmaze")]
    [InlineData("MovieTmdbHit", UnifiedCategory.Spectacle, Movie, "tmdb")]
    [InlineData("GameIgdbHit", UnifiedCategory.JeuWindows, "Game Hit", "igdb")]
    [InlineData("AnimeJikanHit", UnifiedCategory.Anime, "Naruto.(2002).1080p.BluRay.x264-GRP", "jikan")]
    [InlineData("AudioAudioDbHit", UnifiedCategory.Audio, "Daft Punk - Around the World [Track]", "theaudiodb")]
    [InlineData("BookGoogleBooksHit", UnifiedCategory.Book, "Clean Architecture 9780134494166", "googlebooks")]
    [InlineData("ComicComicVineHit", UnifiedCategory.Comic, "Batman #1", "comicvine")]
    public async Task IsolatedCollectsQualifiesAndPublishesOneIdentity(string scenarioName, UnifiedCategory category, string raw,
        string provider)
    {
        var scenario = Enum.Parse<PosterContractScenario>(scenarioName);
        using var rig = new PosterMatchingContractTestRig(scenario, completeTmdbMetadata: true, isolatedV3: true);
        var id = category switch
        {
            UnifiedCategory.Film => Film(rig),
            UnifiedCategory.Spectacle => rig.CreateRelease(raw, raw, null, category, provider == "tmdb" ? "movie" : "series"),
            _ => rig.IngestRelease(raw, category)
        };
        if (category == UnifiedCategory.Spectacle)
        {
            using var setup = rig.Database.Open();
            setup.Execute("UPDATE releases SET category_ids=@ids WHERE id=@id",
                new { ids = provider == "tmdb" ? "2020" : "5040", id });
        }
        var result = await Run(rig, id);
        Assert.True(result.Status == "committed", JsonSerializer.Serialize(result));
        Assert.Equal(provider, result.Identity!.Provider);
        Assert.InRange(result.ArtworkReads, 1, 3);
        Assert.True(result.DecisionRequests > 0);
        var row = rig.GetReleaseForPoster(id)!;
        Assert.Equal(result.Identity.Id, row.ExtProviderId);
        Assert.Equal(result.PosterFile, row.PosterFile);
        Assert.True(File.Exists(Path.Combine(rig.PostersDirectory, result.PosterFile!)));
        using var conn = rig.Database.Open();
        Assert.NotNull(conn.ExecuteScalar<string?>("SELECT matching_v3_proof FROM releases WHERE id=@id", new { id }));
    }

    [Theory]
    [InlineData("available")]
    [InlineData("missing")]
    [InlineData("corrupt")]
    public async Task ReuseAndArtworkRepairNeverSearchAndCanReturnToV2AfterRecomposition(string artwork)
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit, completeTmdbMetadata: true, isolatedV3: true);
        var root = Film(rig);
        using (var conn = rig.Database.Open())
        {
            conn.Execute("""
                INSERT INTO media_entities(unified_category,title_clean,year,created_at_ts,updated_at_ts,retention_origin)
                VALUES('Film','Matrix root',1999,unixepoch(),unixepoch(),'automatic');
                UPDATE releases SET entity_id=last_insert_rowid() WHERE id=@root;
                """, new { root });
        }
        var original = await Run(rig, root);
        Assert.Equal("committed", original.Status);
        var searches = rig.TmdbSearchRequests.Count;
        var requiresRepair = artwork != "available";
        var originalPath = Path.Combine(rig.PostersDirectory, original.PosterFile!);
        if (artwork == "missing") File.Delete(originalPath);
        if (artwork == "corrupt") File.WriteAllBytes(originalPath, [1]);
        rig.RestartPosters(_ => { }, reopenRepository: true);
        var target = Film(rig);
        var reuse = await Run(rig, target);
        Assert.Equal(requiresRepair ? "reused-identity-repaired-poster" : "reused", reuse.Status);
        Assert.Equal(original.Identity, reuse.Identity);
        Assert.Equal(searches, rig.TmdbSearchRequests.Count);
        Assert.Equal(0, reuse.DecisionRequests);
        Assert.Equal(requiresRepair ? 3 : 0, reuse.ArtworkReads);
        if (requiresRepair) Assert.NotEqual(original.PosterFile, reuse.PosterFile);
        else Assert.Equal(original.PosterFile, reuse.PosterFile);
        Assert.Equal(original.PosterFile, rig.GetReleaseForPoster(root)!.PosterFile);

        rig.RestartPosters(_ => { }, reopenRepository: true);
        var reverted = await rig.Posters.FetchIsolatedMatchingAsync(target, default);
        Assert.Equal("v2-success", reverted.Status);
        Assert.Equal(searches, rig.TmdbSearchRequests.Count);
        Assert.Equal(reuse.PosterFile, rig.GetReleaseForPoster(target)!.PosterFile);
        var freshV2 = rig.CreateRelease("The.Matrix.1999.1080p.BluRay-V2", "The Matrix", 1999, UnifiedCategory.Film, "movie");
        Assert.Equal("v2-success", (await rig.Posters.FetchIsolatedMatchingAsync(freshV2, default)).Status);
        using var read = rig.Database.Open();
        Assert.Null(read.ExecuteScalar<string?>("SELECT matching_v3_proof FROM releases WHERE id=@freshV2", new { freshV2 }));
        Assert.NotNull(read.ExecuteScalar<string?>("SELECT matching_v3_proof FROM releases WHERE id=@target", new { target }));
    }

    [Theory]
    [InlineData("tmdb", true)]
    [InlineData("tvmaze", true)]
    [InlineData("tmdb", false)]
    public async Task RepairUsesReleaseOnlyTvdbAsAConstraintWithoutCopyingIt(string provider, bool contradicts)
    {
        const string title = "Show Tvmaze Hit";
        const string raw = "Show.Tvmaze.Hit.S01E02.1080p.WEB.x264-GRP";
        const int knownTvdb = 3001;
        var artworkTvdb = contradicts ? "9999" : "null";
        var identity = new SearchIdentity(provider, SearchMediaType.Series, provider == "tmdb" ? "501" : "3001");
        static HttpResponseMessage Reply(string value) =>
            new(HttpStatusCode.OK) { Content = new StringContent(value, Encoding.UTF8, "application/json") };

        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.SeriesTvmazeHit, completeTmdbMetadata: true,
            isolatedV3: true, tmdbResponse: (req, _) => Task.FromResult<HttpResponseMessage?>(
                req.RequestUri!.AbsolutePath.EndsWith("/tv/501", StringComparison.Ordinal)
                    ? Reply($$$"""{"id":501,"name":"{{{title}}}","poster_path":"/repair.jpg","external_ids":{"tvdb_id":{{{artworkTvdb}}}}}""") : null),
            tvmazeResponse: (req, _) => Task.FromResult<HttpResponseMessage?>(
                req.RequestUri!.AbsolutePath == "/shows/3001"
                    ? Reply($$$"""{"id":3001,"name":"{{{title}}}","image":{"original":"https://static.tvmaze.com/repair.jpg"},"externals":{"thetvdb":{{{artworkTvdb}}}}}""") : null));
        long Release() => rig.CreateRelease(raw, title, null, UnifiedCategory.Serie, "series");
        var root = Release();
        using var conn = rig.Database.Open();
        conn.Execute($$"""
            INSERT INTO media_entities(unified_category,title_clean,created_at_ts,updated_at_ts,retention_origin)
            VALUES('Serie','TV root',unixepoch(),unixepoch(),'automatic');
            UPDATE releases SET entity_id=last_insert_rowid() WHERE id=@root;
            CREATE TRIGGER release_only_tvdb AFTER UPDATE OF tvdb_id ON releases
            WHEN NEW.id={{root}} AND NEW.tvdb_id IS NOT NULL
            BEGIN UPDATE media_entities SET tvdb_id=NULL WHERE id=NEW.entity_id; END;
            """, new { root });
        var attempt = rig.Posters.CaptureV3Publication(root)!;
        ProviderSearchCandidate[] rows = [new(identity, title, 2015, Season: 1, Episode: 2,
            OfficialTitles: [new(title, identity, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)],
            Television: new(identity, true, true, EpisodeIdentity: new(identity, 23, 1, 2)))];
        var decision = await PosterFetchService.QualifiedV3Publication.EvaluateAsync(attempt, rows, true, default);
        Assert.NotNull(decision);
        var rootPublication = await rig.Posters.PublishV3Async(attempt, decision, (_, _) =>
            Task.FromResult<PosterFetchService.V3PosterMaterial?>(new(identity,
                new TmdbClient.DetailsResult(title, null, null, null, "2015-01-01", null, null, null, null, null, null)
                    { ExternalIds = new(Tvdb: knownTvdb) }, "/root.jpg", PosterTestImage.Create())), default);
        Assert.Equal("committed", rootPublication.Status);
        Assert.Equal(knownTvdb, conn.ExecuteScalar<int>("SELECT tvdb_id FROM releases WHERE id=@root", new { root }));
        Assert.Null(rig.Repository.ReadVerifiedVideoIds(provider, identity.Id, "tv").Tvdb);
        File.Delete(Path.Combine(rig.PostersDirectory, rootPublication.PosterFile!));

        var target = Release();
        var result = await Run(rig, target);
        Assert.Equal(0, result.DecisionRequests);
        if (contradicts)
        {
            Assert.Equal("conflicting-provider-records", result.Status);
            AssertNoPublication(rig, target);
        }
        else
        {
            Assert.Equal("reused-identity-repaired-poster", result.Status);
            Assert.NotNull(rig.GetReleaseForPoster(target)!.PosterFile);
            Assert.Null(rig.GetReleaseForPoster(target)!.TvdbId);
        }
    }

    [Fact]
    public async Task OpenLibraryIsCollectedWhenGooglePassesLegacyRankingButLacksRequiredAuthorEvidence()
    {
        const string raw = "Robert Martin - Clean Architecture 9780134494166";
        const string google = """
            {"totalItems":1,"items":[{"id":"book-900","volumeInfo":{"title":"Clean Architecture","publishedDate":"2017-09-20",
              "industryIdentifiers":[{"type":"ISBN_13","identifier":"9780134494166"}]}}]}
            """;
        const string library = """
            {"key":"/books/OL1M","title":"Clean Architecture","publish_date":"2017",
             "author_name":["Robert Martin"],"isbn_13":["9780134494166"],"covers":[77]}
            """;
        static HttpResponseMessage Reply(string value) =>
            new(HttpStatusCode.OK) { Content = new StringContent(value, Encoding.UTF8, "application/json") };
        var libraryReads = 0;
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.BookGoogleBooksHit, isolatedV3: true,
            booksResponse: (_, _) => Task.FromResult<HttpResponseMessage?>(Reply(google)),
            openLibraryResponse: (req, _) =>
            {
                if (req.RequestUri!.Host == "covers.openlibrary.org")
                    return Task.FromResult<HttpResponseMessage?>(new(HttpStatusCode.OK) { Content = new ByteArrayContent(PosterTestImage.Create()) });
                libraryReads++;
                return Task.FromResult<HttpResponseMessage?>(Reply(library));
            });
        var id = rig.CreateRelease(raw, "Clean Architecture", 2017, UnifiedCategory.Book, "book");
        var attempt = rig.Posters.CaptureV3Publication(id)!;
        using var googleJson = JsonDocument.Parse(google);
        var rows = PrintCandidateAdapter.Google(googleJson.RootElement).Select(row => row.Candidate).ToArray();
        Assert.Equal(CandidateDecision.Accept, SearchCandidateRanker.Rank(attempt.Context!, rows).Decision);
        Assert.Null(await PosterFetchService.QualifiedV3Publication.EvaluateAsync(attempt, rows, true, default));
        using var libraryJson = JsonDocument.Parse(library);
        var alternative = PrintCandidateAdapter.OpenLibrary(libraryJson.RootElement, edition: true).Select(row => row.Candidate).ToArray();
        Assert.NotNull(await PosterFetchService.QualifiedV3Publication.EvaluateAsync(attempt, alternative, true, default));

        var result = await Run(rig, id);
        Assert.Equal(1, libraryReads);
        Assert.Equal(2, result.DecisionRequests);
        var combined = await PosterFetchService.QualifiedV3Publication.EvaluateAsync(attempt, [.. rows, .. alternative], true, default);
        Assert.Null(combined);
        Assert.Null(result.Identity);
        AssertNoPublication(rig, id);
    }

    [Fact]
    public async Task V3RequiresExplicitIsolatedComposition()
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit);
        var id = Film(rig);
        Assert.Equal("isolated-v3-required", (await Run(rig, id)).Status);
        Assert.Empty(rig.TmdbSearchRequests);
        AssertNoPublication(rig, id);
    }

    [Fact]
    public async Task InsufficientCoverageDoesNotStartArtworkOrResetTheBudget()
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit, tmdbTotalPages: 40,
            isolatedV3: true, tmdbResponse: (req, _) =>
            {
                if (!req.RequestUri!.AbsolutePath.EndsWith("/search/movie", StringComparison.Ordinal))
                    throw new InvalidOperationException("Only collection expected");
                return Task.FromResult<HttpResponseMessage?>(null);
            });
        var id = Film(rig);
        var result = await Run(rig, id);
        Assert.StartsWith("not_evaluable_", result.Status);
        Assert.InRange(result.DecisionRequests, 1, 12);
        Assert.Equal(0, result.ArtworkReads);
        AssertNoPublication(rig, id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdaptiveHistoryUsesOnlyTheRemainingMovieBudget(bool saturated)
    {
        var calls = new List<string>();
        static HttpResponseMessage Reply(object value) =>
            new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };

        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit, completeTmdbMetadata: true,
            isolatedV3: true, tmdbResponse: (req, _) =>
            {
                var uri = req.RequestUri!;
                var path = uri.AbsolutePath;
                var query = QueryHelpers.ParseQuery(uri.Query);
                if (path.EndsWith("/search/movie", StringComparison.Ordinal))
                {
                    calls.Add("search");
                    var page = int.Parse(query["page"].ToString());
                    var year = query["primary_release_year"].ToString();
                    var results = new List<object>();
                    if (page == 1 && (year == "1999" || saturated))
                    {
                        results.Add(new { id = 100, title = "The Matrix", original_title = "The Matrix", release_date = "1999-12-01" });
                        results.Add(new { id = 101, title = "The Matrix", original_title = "The Matrix", release_date = "1999-12-01" });
                        results.Add(new { id = 102, title = "Unrelated", original_title = "Unrelated", release_date = "1999-12-01" });
                    }
                    if (saturated)
                        for (var item = 0; item < (page == 1 ? 17 : 1); item++)
                            results.Add(new { id = page * 1000 + item, title = "Filler", original_title = "Filler", release_date = "1970-01-01" });
                    return Task.FromResult<HttpResponseMessage?>(Reply(new
                    {
                        page, total_pages = saturated ? 2 : 1, total_results = saturated ? 21 : results.Count, results
                    }));
                }
                if (path.EndsWith("/alternative_titles", StringComparison.Ordinal))
                {
                    var id = int.Parse(path.Split('/')[^2]);
                    calls.Add($"alias-{id}");
                    return Task.FromResult<HttpResponseMessage?>(Reply(new { id, titles = new[] { new { title = "The Matrix" } } }));
                }
                if (query.ContainsKey("append_to_response") && path.Contains("/movie/", StringComparison.Ordinal))
                {
                    var id = int.Parse(path.Split('/')[^1]);
                    calls.Add($"history-{id}");
                    return Task.FromResult<HttpResponseMessage?>(Reply(new
                    {
                        id, status = "Released", release_date = "1999-12-01", original_title = id == 102 ? "Unrelated" : "The Matrix",
                        alternative_titles = new { id, titles = new[] { new { title = "The Matrix" } } },
                        release_dates = new { results = new[]
                        {
                            new { iso_3166_1 = "US", release_dates = new[] { new { type = 3, release_date = $"{(id == 100 ? 1999 : 1998)}-01-01T00:00:00Z" } } },
                            new { iso_3166_1 = "FR", release_dates = new[] { new { type = 3, release_date = "1999-12-01T00:00:00Z" } } }
                        } }
                    }));
                }
                return Task.FromResult<HttpResponseMessage?>(null);
            });
        var release = Film(rig);
        var result = await Run(rig, release);
        Assert.Equal(calls.Count, result.DecisionRequests);
        if (saturated)
        {
            Assert.Equal(12, result.DecisionRequests);
            Assert.All(calls, call => Assert.Equal("search", call));
            Assert.Equal(0, result.ArtworkReads);
            AssertNoPublication(rig, release);
        }
        else
        {
            Assert.Equal("committed", result.Status);
            Assert.Equal("100", result.Identity!.Id);
            Assert.Equal(10, result.DecisionRequests);
            Assert.Equal(["history-100", "history-101", "alias-102", "history-102"], calls.Skip(6));
        }
    }

    [Fact]
    public async Task AForeignDetailsResponseCannotPublishTheSelectedPoster()
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit, completeTmdbMetadata: true,
            isolatedV3: true, tmdbResponse: (req, _) => Task.FromResult<HttpResponseMessage?>(
                req.RequestUri!.AbsolutePath.EndsWith("/movie/100", StringComparison.Ordinal)
                    ? new(HttpStatusCode.OK) { Content = new StringContent("""{"id":999,"title":"Other","poster_path":"/other.jpg"}""", Encoding.UTF8, "application/json") } : null));
        var id = Film(rig);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Run(rig, id));
        Assert.Equal("tmdb_details_identity_mismatch", error.Message);
        AssertNoPublication(rig, id);
    }

    [Fact]
    public async Task ContradictoryIgdbWindowsNeverReachPublication()
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.GameIgdbHit, isolatedV3: true,
            igdbResponse: async (req, ct) =>
            {
                if (req.RequestUri!.Host != "api.igdb.com") return null;
                var body = await req.Content!.ReadAsStringAsync(ct);
                var value = body.Contains("offset 0;") ?
                    body.StartsWith("where", StringComparison.Ordinal) ? """[{"id":901,"name":"Game Hit","platforms":[6]}]""" :
                    """[{"id":901,"name":"Game Hit","platforms":[48]}]""" : "[]";
                return new(HttpStatusCode.OK) { Content = new StringContent(value, Encoding.UTF8, "application/json") };
            });
        var id = rig.CreateRelease("Game Hit", "Game Hit", 2024, UnifiedCategory.JeuWindows, "game");
        var result = await Run(rig, id);
        Assert.Equal("conflicting-provider-records", result.Status);
        Assert.Equal(6, result.DecisionRequests);
        Assert.Equal(0, result.ArtworkReads);
        AssertNoPublication(rig, id);
    }

    [Theory]
    [InlineData("manual")]
    [InlineData("cancel")]
    [InlineData("sqlite")]
    public async Task LateChangesOrErrorsNeverLeaveTheV3FileOrProof(string failure)
    {
        PosterMatchingContractTestRig? fixture = null;
        long id = 0;
        using var canceled = new CancellationTokenSource();
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit, completeTmdbMetadata: true,
            isolatedV3: true, tmdbResponse: (req, _) =>
            {
                if (req.RequestUri!.Host == "image.tmdb.org")
                {
                    if (failure == "manual") fixture!.Repository.SetManualMatch(id, "tmdb", "movie", "999");
                    if (failure == "cancel") canceled.Cancel();
                }
                return Task.FromResult<HttpResponseMessage?>(null);
            });
        fixture = rig;
        id = Film(rig);
        if (failure == "sqlite")
        {
            using var db = rig.Database.Open();
            db.Execute("""
                CREATE TRIGGER reject_v3 BEFORE UPDATE OF matching_v3_proof ON releases
                WHEN NEW.matching_v3_proof IS NOT NULL BEGIN SELECT RAISE(ABORT,'test rollback'); END;
                """);
            await Assert.ThrowsAsync<SqliteException>(() => Run(rig, id));
            AssertNoPublication(rig, id);
        }
        else if (failure == "cancel")
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(rig, id, canceled.Token));
            AssertNoPublication(rig, id);
        }
        else
        {
            Assert.Equal("stale", (await Run(rig, id)).Status);
            Assert.Equal(999, rig.GetReleaseForPoster(id)!.TmdbId);
            AssertNoPublication(rig, id);
        }
    }
}
