using System.Text.Json;
using Dapper;
using Feedarr.Api.Data;
using Feedarr.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

namespace Feedarr.Api.Tests;

public sealed class StatsDashboardTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PosterCoverageUsesOnlyActiveIndexers(bool active)
    {
        using var workspace = new StatsTestWorkspace();
        var db = SystemStatsTestFactory.CreateDb(workspace);
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        using (var conn = db.Open())
        {
            conn.Execute(
                """
                INSERT INTO sources(id,name,enabled,torznab_url,api_key,auth_mode,created_at_ts,updated_at_ts)
                VALUES (1,'Active',@active,'http://test/active','k','query',1,1),
                       (2,'Disabled',0,'http://test/disabled','k','query',1,1);
                INSERT INTO media_entities(id,unified_category,title_clean,created_at_ts,updated_at_ts,poster_file)
                VALUES (1,'Film','Entity',1,1,'shared.jpg');
                INSERT INTO releases(source_id,guid,title,created_at_ts,unified_category,entity_id,poster_file,grabs)
                VALUES (1,'a','Entity poster',unixepoch(),'Film',1,NULL,0),
                       (1,'b','Shared file',unixepoch(),'Film',NULL,'shared.jpg',0),
                       (1,'c','Empty override',unixepoch(),'Film',1,'',0),
                       (2,'d','Disabled poster',unixepoch(),'Serie',NULL,'disabled.jpg',10),
                       (2,'e','Disabled missing',unixepoch(),'Serie',NULL,NULL,0);
                """, new { active });
        }

        var controller = SystemStatsTestFactory.CreateController(db, workspace);
        var summary = Read(await controller.StatsSummary(CancellationToken.None));
        var overview = Read(await controller.StatsFeedarr(7));
        var releases = Read(controller.StatsReleases());

        foreach (var payload in new[] { summary, overview, releases })
            Assert.Equal(active ? 3 : 0, payload.GetProperty("releasesCount").GetInt32());
        foreach (var payload in new[] { summary, overview })
            Assert.Equal(active ? 67 : 0, payload.GetProperty("matchingPercent").GetInt32());
        Assert.Equal(active ? 1 : 0, overview.GetProperty("missingPosters").GetInt32());
        Assert.Equal(active ? 1 : 0, releases.GetProperty("missingPoster").GetInt32());
        Assert.Equal(active ? 2 : 0, releases.GetProperty("withPoster").GetInt32());
        Assert.Equal(active ? 1 : 0, overview.GetProperty("distinctPosterFiles").GetInt32());
        Assert.Equal(active ? 2 : 0, overview.GetProperty("posterReuseRatio").GetDouble());

        var coverage = overview.GetProperty("coverageByCategory");
        var categories = releases.GetProperty("releasesByCategory");
        Assert.Equal(active ? 1 : 0, coverage.GetArrayLength());
        Assert.Equal(active ? 1 : 0, categories.GetArrayLength());
        if (active)
        {
            Assert.Equal("Film", coverage[0].GetProperty("CategoryKey").GetString());
            Assert.Equal(3, coverage[0].GetProperty("Count").GetInt32());
            Assert.Equal(2, coverage[0].GetProperty("WithPoster").GetInt32());
            Assert.Equal("Film", categories[0].GetProperty("key").GetString());
        }

        Assert.Equal(5, overview.GetProperty("releasesPerDay").EnumerateArray().Sum(r => r.GetProperty("count").GetInt32()));
        Assert.Equal("Disabled poster", releases.GetProperty("topGrabbed")[0].GetProperty("title").GetString());

        static JsonElement Read(IActionResult result) =>
            JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(result).Value);
    }

    [Theory]
    [InlineData(7)] [InlineData(30)] [InlineData(90)]
    public void ActivityUsesUtcCalendarDaysAndDoesNotInventDeletedHistory(int days)
    {
        var now = DateTimeOffset.Parse("2026-11-29T01:00:00+02:00");
        var rows = StatsDashboardProjection.DailyActivity([("2026-11-28", 3), ("2026-11-28", 2), ("2026-11-29", 99), ("2020-01-01", 100)], days, now);
        Assert.Equal(days, rows.Count); Assert.Equal("2026-11-28", rows[^1].Date);
        Assert.Equal(5, rows[^1].Count); Assert.All(rows.SkipLast(1), row => Assert.Equal(0, row.Count));
        Assert.Equal(30, StatsDashboardProjection.DailyActivity([], 15, now).Count);
    }
    [Fact]
    public async Task DashboardCoveragePreservesLegacyContractAndUsesExplicitEvidenceOnly()
    {
        using var workspace = new StatsTestWorkspace(); var db = SystemStatsTestFactory.CreateDb(workspace);
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        using (var c = db.Open())
        {
            c.Execute("INSERT INTO sources(id,name,enabled,torznab_url,api_key,auth_mode,created_at_ts,updated_at_ts,color) VALUES(1,'custom',1,'http://test','k','query',1,1,'#187d3d')");
            c.Execute("INSERT INTO media_entities(id,unified_category,title_clean,created_at_ts,updated_at_ts,poster_file,manual_match_provider,manual_match_id) VALUES(1,'films','entity',1,1,'shared.jpg','tmdb','123')");
            c.Execute("""
                INSERT INTO releases(id,source_id,guid,title,created_at_ts,unified_category,entity_id,poster_file,grabs)
                VALUES(1,1,'a','A',unixepoch(),'films',1,NULL,1),(2,1,'b','B',unixepoch(),'series',NULL,'shared.jpg',2),(3,1,'c','C',unixepoch(),NULL,NULL,NULL,3);
                INSERT INTO local_identity_reuse VALUES(2,1,1,1,'tmdb','123','test',unixepoch());
                """);
        }
        var controller = SystemStatsTestFactory.CreateController(db, workspace);
        var result = Assert.IsType<OkObjectResult>(await controller.StatsFeedarr(7));
        var data = JsonSerializer.SerializeToElement(result.Value);
        var web = JsonSerializer.SerializeToElement(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.True(web.GetProperty("coverageByCategory")[0].TryGetProperty("categoryKey", out _));
        Assert.True(web.GetProperty("dailyActivity")[0].TryGetProperty("count", out _));
        Assert.Equal(3, data.GetProperty("releasesCount").GetInt32());
        Assert.Equal(1, data.GetProperty("missingPosters").GetInt32());
        Assert.Equal(1, data.GetProperty("distinctPosterFiles").GetInt32());
        Assert.Equal(2, data.GetProperty("posterReuseRatio").GetDouble());
        Assert.Equal(67, data.GetProperty("matchingPercent").GetInt32());
        Assert.Equal(7, data.GetProperty("dailyActivity").GetArrayLength());
        Assert.Equal(3, data.GetProperty("coverageByCategory").EnumerateArray().Sum(row => row.GetProperty("Count").GetInt32()));
        Assert.Equal(1, data.GetProperty("matchingEvidence").GetProperty("ManualEntities").GetInt32());
        Assert.Equal(1, data.GetProperty("matchingEvidence").GetProperty("LocalReuseReleases").GetInt32());
        foreach (var name in new[] { "releasesPerDay", "storage", "arrApps", "version", "uptimeSeconds" }) Assert.True(data.TryGetProperty(name, out _));
        var again = Assert.IsType<OkObjectResult>(await controller.StatsFeedarr(7)); Assert.Same(result.Value, again.Value);
        var releases = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(controller.StatsReleases()).Value);
        var top = releases.GetProperty("topGrabbed")[0]; Assert.False(top.GetProperty("seedersKnown").GetBoolean()); Assert.Equal(0, top.GetProperty("seeders").GetInt32()); Assert.Equal("#187d3d", top.GetProperty("sourceColor").GetString());
        var indexers = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(controller.StatsIndexers()).Value);
        var source = indexers.GetProperty("indexerDetails")[0]; Assert.Equal("#187d3d", source.GetProperty("color").GetString()); Assert.Equal(JsonValueKind.Null, source.GetProperty("syncElapsedMs").ValueKind);
    }
    [Fact]
    public async Task AggregatesTenThousandRowsInOneCachedSnapshot()
    {
        using var workspace = new StatsTestWorkspace(); var db = SystemStatsTestFactory.CreateDb(workspace);
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        using (var c = db.Open())
        {
            c.Execute("INSERT INTO sources(id,name,enabled,torznab_url,api_key,auth_mode,created_at_ts,updated_at_ts) VALUES(1,'bulk',1,'http://test','k','query',1,1)");
            c.Execute("""
                WITH RECURSIVE numbers(n) AS (SELECT 1 UNION ALL SELECT n+1 FROM numbers WHERE n<10000)
                INSERT INTO releases(source_id,guid,title,created_at_ts,unified_category,poster_file)
                SELECT 1, 'bulk-'||n, 'Bulk '||n, unixepoch(), CASE WHEN n%2=0 THEN 'films' ELSE 'series' END,
                       CASE WHEN n%4=0 THEN NULL ELSE 'shared.jpg' END FROM numbers;
                """);
        }
        var controller = SystemStatsTestFactory.CreateController(db, workspace);
        var snapshot = Assert.IsType<OkObjectResult>(await controller.StatsFeedarr(30));
        var data = JsonSerializer.SerializeToElement(snapshot.Value);
        Assert.Equal(10000, data.GetProperty("releasesCount").GetInt32());
        Assert.Equal(2500, data.GetProperty("missingPosters").GetInt32());
        Assert.Equal(2, data.GetProperty("coverageByCategory").GetArrayLength());
        Assert.Equal(7500, data.GetProperty("coverageByCategory").EnumerateArray().Sum(row => row.GetProperty("WithPoster").GetInt32()));
        Assert.Same(snapshot.Value, Assert.IsType<OkObjectResult>(await controller.StatsFeedarr(30)).Value);
    }

    [Fact]
    public async Task EmptyLibraryReturnsKnownZerosWithoutFabricatedMatchingEvidence()
    {
        using var workspace = new StatsTestWorkspace(); var db = SystemStatsTestFactory.CreateDb(workspace);
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        var controller = SystemStatsTestFactory.CreateController(db, workspace);
        var data = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await controller.StatsFeedarr(90)).Value);
        Assert.Equal(0, data.GetProperty("releasesCount").GetInt32()); Assert.Equal(0, data.GetProperty("coverageByCategory").GetArrayLength());
        Assert.Equal(90, data.GetProperty("dailyActivity").GetArrayLength());
        Assert.All(data.GetProperty("dailyActivity").EnumerateArray(), row => Assert.Equal(0, row.GetProperty("Count").GetInt32()));
    }
}
