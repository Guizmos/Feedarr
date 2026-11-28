using Dapper;

namespace Feedarr.Api.Tests;

public sealed partial class RetentionServiceTests
{
    [Fact]
    public void SqliteCollectorPlans_CompareStoreLookupWithCollationMatchedIndexes()
    {
        using var c = new RetentionTestContext();
        using var db = c.Db.Open();
        // Fixture only: compare pre-index schema with the proposed additive indexes.
        db.Execute("DROP INDEX IF EXISTS idx_releases_store_nocase; DROP INDEX IF EXISTS idx_media_entities_store_nocase;");
        db.Execute("""
            WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x+1 FROM n WHERE x<10000)
            INSERT INTO media_entities(unified_category,title_clean,created_at_ts,updated_at_ts,poster_store_dir)
            SELECT 'Film','plan-'||x,1,1,'tmdb-movie-'||x FROM n;
            WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x+1 FROM n WHERE x<10000)
            INSERT INTO releases(source_id,guid,title,created_at_ts,poster_store_dir)
            SELECT @source,'plan-'||x,'plan',1,'tmdb-movie-'||x FROM n;
            """, new { source = c.SourceId });
        const string lookup = "EXPLAIN QUERY PLAN SELECT poster_store_dir FROM releases WHERE poster_store_dir COLLATE NOCASE IN @dirs UNION SELECT poster_store_dir FROM media_entities WHERE poster_store_dir COLLATE NOCASE IN @dirs";
        var args = new { dirs = new[] { "TMDB-MOVIE-1", "tmdb-movie-9999" } };
        string[] Plan() => db.Query(lookup, args).Select(row => (string)row.detail).ToArray();
        var before = Plan();
        Assert.Contains(before, line => line.Contains("SCAN releases"));
        Assert.Contains(before, line => line.Contains("SCAN media_entities"));
        db.Execute("CREATE INDEX idx_releases_store_nocase ON releases(poster_store_dir COLLATE NOCASE); CREATE INDEX idx_media_entities_store_nocase ON media_entities(poster_store_dir COLLATE NOCASE);");
        var after = Plan();
        Assert.Contains(after, line => line.Contains("SEARCH releases USING COVERING INDEX idx_releases_store_nocase"));
        Assert.Contains(after, line => line.Contains("SEARCH media_entities USING COVERING INDEX idx_media_entities_store_nocase"));
        Console.WriteLine("Before: " + string.Join(" | ", before));
        Console.WriteLine("After: " + string.Join(" | ", after));
        Assert.Empty(c.Releases.GetOrphanedStoreDirs(args.dirs));
        var logPlan = db.Query("EXPLAIN QUERY PLAN SELECT * FROM activity_log WHERE id>100 ORDER BY id LIMIT 500").Select(row => (string)row.detail).ToArray();
        Assert.Contains(logPlan, line => line.Contains("SEARCH activity_log USING INTEGER PRIMARY KEY"));
    }
}
