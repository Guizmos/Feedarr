using System.Text.Json;
using Dapper;
using Feedarr.Api.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

namespace Feedarr.Api.Tests;

// Other fixtures clear all SQLite pools as part of their cleanup.
[CollectionDefinition("Feed Top SQLite trace", DisableParallelization = true)]
public sealed class FeedTopSqlTraceCollection { }

public sealed partial class FeedTopByCategoryTests
{
    [Fact]
    public void Variants_UseEntityRatherThanPosterOrCategory_AndPreserveSourcePrecedence()
    {
        using var workspace = new TestWorkspace();
        var db = CreateDb(workspace);
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        var first = InsertSource(db, "first");
        var second = InsertSource(db, "second");
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        InsertRelease(db, first, "representative", 2000, "Film", 100, "2000", entityId: 50, publishedAt: now);
        InsertRelease(db, first, "other-category", 5000, "Serie", 50, "5000", entityId: 50, publishedAt: now - 1);
        InsertRelease(db, first, "other-entity", 2000, "Film", 10, "2000", entityId: 51, publishedAt: now - 2);
        InsertRelease(db, first, "no-entity", 2000, "Film", 2, "2000", publishedAt: now - 3);
        InsertRelease(db, first, "invalid-entity", 2000, "Film", 1, "2000", entityId: 0, publishedAt: now - 4);
        InsertRelease(db, first, "negative-entity", 2000, "Film", 1, "2000", entityId: -1, publishedAt: now - 5);
        InsertRelease(db, second, "outside-source", 2000, "Film", 150, "2000", entityId: 50, publishedAt: now);
        using var conn = db.Open();
        conn.Execute("UPDATE releases SET poster_file = CASE guid WHEN 'other-category' THEN 'other.jpg' ELSE 'same.jpg' END");

        var controller = CreateController(db);
        var top = ReadResult(controller.Top(24, 1, 1, "seeders", "entity", null, first, second));
        var global = top.GetProperty("globalTop")[0];
        var category = top.GetProperty("categories")[0];
        Assert.Equal(5, category.GetProperty("count").GetInt32());
        Assert.Equal(2, global.GetProperty("releaseCount").GetInt64());
        Assert.Equal(global.GetProperty("variantsRef").GetString(), category.GetProperty("top")[0].GetProperty("variantsRef").GetString());
        var variants = ReadResult(controller.TopVariants(Reference(global)));
        Assert.Equal(new[] { "Release representative", "Release other-category" }, Titles(variants.GetProperty("items")));
        Assert.Equal(2, variants.GetProperty("totalCount").GetInt64());
        Assert.All(variants.GetProperty("items").EnumerateArray(), row =>
        {
            Assert.Equal(first, row.GetProperty("sourceId").GetInt64());
            Assert.False(row.TryGetProperty("releaseCount", out _));
            Assert.False(row.TryGetProperty("topGroupKey", out _));
            Assert.StartsWith("/api/releases/", row.GetProperty("downloadPath").GetString());
        });

        var all = ReadResult(controller.Top(24, 50, 50, "seeders", "entity", null, null, null));
        var allRows = all.GetProperty("globalTop").EnumerateArray().ToArray();
        Assert.Equal(new long[] { 3, 1, 1, 1, 1 }, allRows.Select(row => row.GetProperty("releaseCount").GetInt64()));
        foreach (var singleton in allRows.Skip(1))
            Assert.Equal(1, ReadResult(controller.TopVariants(Reference(singleton))).GetProperty("totalCount").GetInt64());

        var alias = ReadResult(controller.Top(24, 5, null, "seeders", "entity", null, null, second));
        Assert.Equal(1, alias.GetProperty("globalTop")[0].GetProperty("releaseCount").GetInt64());

        var normal = ReadResult(controller.Top(24, 50, 50, "seeders", null, null, null, null));
        Assert.All(normal.GetProperty("globalTop").EnumerateArray(), row =>
        {
            Assert.False(row.TryGetProperty("releaseCount", out _));
            Assert.False(row.TryGetProperty("variantsRef", out _));
        });
    }

    [Theory]
    [InlineData("title_year", 2)]
    [InlineData("title", 3)]
    public void Variants_UseStoredAndCompatibilityKeys(string mode, int expected)
    {
        using var workspace = new TestWorkspace();
        var db = CreateDb(workspace);
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        var source = InsertSource(db, "first");
        InsertRelease(db, source, "fallback", 2000, "Film", 50, "2000", titleClean: " Team ", mediaType: " Movie ", year: 2024);
        InsertRelease(db, source, "stored", 2000, "Film", 40, "2000", titleClean: "Team", mediaType: "movie", year: 2023);
        InsertRelease(db, source, "different-key", 2000, "Film", 30, "2000", titleClean: "Team", mediaType: "movie", year: 2024);
        using var conn = db.Open();
        conn.Execute("UPDATE releases SET dedupe_key = 'title_year:team|2024|movie' WHERE guid = 'stored'");
        conn.Execute("UPDATE releases SET dedupe_key = 'legacy:custom' WHERE guid = 'different-key'");
        var controller = CreateController(db);
        var top = ReadResult(controller.Top(24, 1, 1, "seeders", mode, null, null, null));
        var representative = top.GetProperty("globalTop")[0];
        Assert.Equal(expected, representative.GetProperty("releaseCount").GetInt64());
        Assert.Equal(expected, ReadResult(controller.TopVariants(Reference(representative))).GetProperty("totalCount").GetInt64());
    }

    [Theory]
    [InlineData("recent", "tie", "recent", "grabs", "seeders", "seeders-tie", "grabs-tie", "score-tie")]
    [InlineData("seeders", "seeders", "grabs-tie", "seeders-tie", "tie", "recent", "score-tie", "grabs")]
    [InlineData("grabs", "grabs", "seeders-tie", "score-tie", "grabs-tie", "tie", "recent", "seeders")]
    [InlineData("score", "grabs", "seeders-tie", "grabs-tie", "tie", "recent", "score-tie", "seeders")]
    public void Variants_UseTopSortAndDeterministicIdTieBreak(string sort, params string[] order)
    {
        using var workspace = new TestWorkspace();
        var db = CreateDb(workspace);
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        var source = InsertSource(db, "first");
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        InsertRelease(db, source, "seeders", 2000, "Film", 30, "2000", grabs: 1, entityId: 50, publishedAt: now - 3);
        InsertRelease(db, source, "grabs", 2000, "Film", 2, "2000", grabs: 40, entityId: 50, publishedAt: now - 2);
        InsertRelease(db, source, "recent", 2000, "Film", 15, "2000", grabs: 6, entityId: 50, publishedAt: now);
        InsertRelease(db, source, "tie", 2000, "Film", 15, "2000", grabs: 6, entityId: 50, publishedAt: now);
        InsertRelease(db, source, "seeders-tie", 2000, "Film", 15, "2000", grabs: 7, entityId: 50, publishedAt: now - 4);
        InsertRelease(db, source, "grabs-tie", 2000, "Film", 16, "2000", grabs: 6, entityId: 50, publishedAt: now - 5);
        InsertRelease(db, source, "score-tie", 2000, "Film", 10, "2000", grabs: 7, entityId: 50, publishedAt: now - 6);

        var controller = CreateController(db);
        var top = ReadResult(controller.Top(24, 1, 1, sort, "entity", null, null, null));
        var representative = top.GetProperty("globalTop")[0];
        var items = ReadResult(controller.TopVariants(Reference(representative))).GetProperty("items");
        Assert.Equal(order.Select(title => "Release " + title), Titles(items));
        Assert.Equal(representative.GetProperty("id").GetInt64(), items[0].GetProperty("id").GetInt64());
    }

    [Fact]
    public void Variants_PageLargeLiveGroups_AndRetainOriginalIdentityAndWindow()
    {
        using var workspace = new TestWorkspace();
        var db = CreateDb(workspace);
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        var source = InsertSource(db, "first");
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        for (var i = 1; i <= 63; i++)
            InsertRelease(db, source, $"item{i}", 2000, "Film", i, "2000", entityId: 50, publishedAt: now - i);

        var controller = CreateController(db);
        var top = ReadResult(controller.Top(24, 1, 1, "seeders", "entity", null, null, null));
        var representative = top.GetProperty("globalTop")[0];
        var reference = Reference(representative);
        Assert.Equal(63, representative.GetProperty("releaseCount").GetInt64());

        var firstPage = ReadResult(controller.TopVariants(reference, 50));
        var next = firstPage.GetProperty("nextOffset").GetInt64();
        Assert.Equal(50, next);
        var secondPage = ReadResult(controller.TopVariants(reference, 50, next));
        Assert.Equal(13, secondPage.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, secondPage.GetProperty("nextOffset").ValueKind);
        Assert.Equal(63, Titles(firstPage.GetProperty("items")).Concat(Titles(secondPage.GetProperty("items"))).Distinct().Count());

        var since = DateTimeOffset.Parse(top.GetProperty("window").GetProperty("sinceUtc").GetString()!).ToUnixTimeSeconds();
        InsertRelease(db, source, "inclusive", 2000, "Film", 200, "2000", entityId: 50, publishedAt: since);
        InsertRelease(db, source, "outside", 2000, "Film", 300, "2000", entityId: 50, publishedAt: since - 1);
        using var conn = db.Open();
        conn.Execute("UPDATE releases SET entity_id = 51 WHERE guid = 'item63'; DELETE FROM releases WHERE guid = 'item62';");
        conn.Execute("UPDATE releases SET seeders = 250 WHERE guid = 'item1'");
        var live = ReadResult(controller.TopVariants(reference, 100));
        Assert.Equal(62, live.GetProperty("totalCount").GetInt64());
        var titles = Titles(live.GetProperty("items"));
        Assert.Equal(new[] { "Release item1", "Release inclusive" }, titles.Take(2));
        Assert.DoesNotContain("Release item63", titles);
        Assert.DoesNotContain("Release item62", titles);
        Assert.DoesNotContain("Release outside", titles);
        Assert.Equal(0, ReadResult(controller.TopVariants(reference, 10, 100)).GetProperty("items").GetArrayLength());
        conn.Execute("DELETE FROM releases WHERE guid = 'item63';");
        Assert.Equal(62, ReadResult(controller.TopVariants(reference)).GetProperty("totalCount").GetInt64());
        conn.Execute("UPDATE releases SET published_at_ts = NULL WHERE guid = 'item61';");
        Assert.Equal(61, ReadResult(controller.TopVariants(reference)).GetProperty("totalCount").GetInt64());
        conn.Execute("DELETE FROM releases WHERE entity_id = 50");
        Assert.IsType<NotFoundObjectResult>(controller.TopVariants(reference));
    }

    [Fact]
    public void Variants_BoundInputsAndProtectLongLegacyGroupKeys()
    {
        using var workspace = new TestWorkspace();
        var db = CreateDb(workspace);
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        var source = InsertSource(db, "first");
        var longTitle = new string('é', 5000);
        InsertRelease(db, source, "long-title", 2000, "Film", 50, "2000", titleClean: longTitle);
        InsertRelease(db, source, "long-title-2", 2000, "Film", 30, "2000", titleClean: longTitle);
        var controller = CreateController(db);
        var top = ReadResult(controller.Top(24, 1, 1, "seeders", "title_year", null, null, null));
        var reference = Reference(top.GetProperty("globalTop")[0]);
        Assert.True(reference.Length <= 4096);
        Assert.Equal(2, ReadResult(controller.TopVariants(reference)).GetProperty("totalCount").GetInt64());

        var tampered = reference[..30] + (reference[30] == 'A' ? 'B' : 'A') + reference[31..];
        Assert.IsType<BadRequestObjectResult>(controller.TopVariants(tampered));
        Assert.IsType<BadRequestObjectResult>(controller.TopVariants(null));
        Assert.IsType<BadRequestObjectResult>(controller.TopVariants(new string('A', 4097)));
        Assert.IsType<BadRequestObjectResult>(controller.TopVariants(reference, 201));
        Assert.IsType<BadRequestObjectResult>(controller.TopVariants(reference, 0));
        Assert.IsType<BadRequestObjectResult>(controller.TopVariants(reference, offset: -1));
        Assert.IsType<BadRequestObjectResult>(controller.TopVariants(reference, offset: long.MaxValue));

        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        controller.Request.QueryString = new QueryString("?sort=grabs&sourceId=19");
        Assert.IsType<BadRequestObjectResult>(controller.TopVariants(reference));
        controller.Request.QueryString = new QueryString("?offset=0&offset=1");
        Assert.IsType<BadRequestObjectResult>(controller.TopVariants(reference));
    }

    [Collection("Feed Top SQLite trace")]
    public sealed class SqlStatementTests
    {
        [Fact]
        public void TopAndVariants_UseFixedNumberOfSqlStatementsAcrossPageSizes()
        {
            using var workspace = new TestWorkspace();
            var db = CreateDb(workspace);
            new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
            var source = InsertSource(db, "first");
            for (var i = 0; i < 10; i++)
                InsertRelease(db, source, $"item{i}", 2000, "Film", i, "2000", entityId: i % 2 + 1);

            var statements = new List<string>();
            // Each fixture owns its database and connection pool. Return the traced handle
            // to that pool so the controller uses it through its normal connection path.
            using (var conn = db.Open())
            {
                SQLitePCL.raw.sqlite3_trace(conn.Handle,
                    (SQLitePCL.strdelegate_trace)((_, sql) =>
                    {
                        if (!sql.StartsWith("PRAGMA ", StringComparison.OrdinalIgnoreCase))
                            statements.Add(sql);
                    }), null);
            }

            try
            {
                var controller = CreateController(db);
                ReadResult(controller.Top(24, 1, 1, "seeders", "entity", null, null, null));
                Assert.Equal(5, statements.Count);

                statements.Clear();
                var top = ReadResult(controller.Top(24, 5, 5, "seeders", "entity", null, null, null));
                Assert.Equal(2, top.GetProperty("globalTop").GetArrayLength());
                Assert.Equal(5, statements.Count);

                var reference = Reference(top.GetProperty("globalTop")[0]);
                statements.Clear();
                var single = ReadResult(controller.TopVariants(reference, 1));
                Assert.Single(single.GetProperty("items").EnumerateArray());
                Assert.Single(statements);

                statements.Clear();
                var large = ReadResult(controller.TopVariants(reference, 200));
                Assert.Equal(5, large.GetProperty("items").GetArrayLength());
                Assert.Single(statements);
            }
            finally
            {
                using var conn = db.Open();
                SQLitePCL.raw.sqlite3_trace(conn.Handle, (SQLitePCL.strdelegate_trace?)null, null);
            }
        }
    }

    private static JsonElement ReadResult(IActionResult action) =>
        JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(action).Value,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    private static string Reference(JsonElement row) => row.GetProperty("variantsRef").GetString()!;

    private static string?[] Titles(JsonElement rows) =>
        rows.EnumerateArray().Select(row => row.GetProperty("title").GetString()).ToArray();
}
