// Copy into Feedarr.Api.Tests in an isolated checkout. See the Lot 3 report.
using System.Diagnostics;
using System.Text.Json;
using Dapper;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Torznab;

namespace Feedarr.Api.Tests;

public sealed partial class RetentionServiceTests
{
    private static readonly object Lot3OutputLock = new();

    private static void Lot3Write(object value)
    {
        var path = Environment.GetEnvironmentVariable("FEEDARR_LOT3_OUTPUT")
            ?? throw new InvalidOperationException("Set FEEDARR_LOT3_OUTPUT to a fresh report file.");
        lock (Lot3OutputLock)
            File.AppendAllText(path, JsonSerializer.Serialize(value) + Environment.NewLine);
    }

    private static void Lot3Integrity(RetentionTestContext c)
    {
        using var conn = c.Db.Open();
        Assert.Equal("ok", conn.QuerySingle<string>("PRAGMA quick_check"));
        Assert.Empty(conn.Query("PRAGMA foreign_key_check"));
    }

    private static HashSet<string> Lot3Missing(RetentionTestContext c)
    {
        using var conn = c.Db.Open();
        var missing = new HashSet<string>(StringComparer.Ordinal);
        // Fixture schema uses these ownership columns and no extension tables.
        foreach (var prefix in new[] { "releases", "media_entities", "poster_matches" })
        {
            foreach (var row in conn.Query<(long Id, string File)>(
                $"SELECT rowid,poster_file FROM {prefix} WHERE COALESCE(poster_file,'')<>''"))
                if (!File.Exists(Path.Combine(c.Posters.PostersDirPath, row.File)))
                    missing.Add($"{prefix}:{row.Id}:poster:{row.File}");
        }
        foreach (var prefix in new[] { "releases", "media_entities", "poster_store_refs" })
        {
            var column = prefix == "poster_store_refs" ? "store_dir" : "poster_store_dir";
            foreach (var row in conn.Query<(long Id, string File)>(
                $"SELECT rowid,{column} FROM {prefix} WHERE COALESCE({column},'')<>''"))
                if (!Directory.Exists(Path.Combine(c.Posters.PosterStoreDirPath, row.File)))
                    missing.Add($"{prefix}:{row.Id}:store:{row.File}");
        }
        return missing;
    }

    private static object Lot3Snapshot(RetentionTestContext c, long now)
    {
        using var conn = c.Db.Open();
        var root = c.Posters.PostersDirPath;
        var storeRoot = c.Posters.PosterStoreDirPath;
        var posters = Directory.Exists(root) ? Directory.GetFiles(root) : [];
        var stores = Directory.Exists(storeRoot) ? Directory.GetDirectories(storeRoot) : [];
        var posterOwners = conn.Query<string>("""
            SELECT poster_file FROM releases WHERE poster_file IS NOT NULL
            UNION SELECT poster_file FROM media_entities WHERE poster_file IS NOT NULL
            UNION SELECT poster_file FROM poster_matches WHERE poster_file IS NOT NULL
            """).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var storeOwners = conn.Query<string>("""
            SELECT poster_store_dir FROM releases WHERE poster_store_dir IS NOT NULL
            UNION SELECT poster_store_dir FROM media_entities WHERE poster_store_dir IS NOT NULL
            UNION SELECT store_dir FROM poster_store_refs
            """).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var queryTimer = Stopwatch.StartNew();
        var entityReasons = c.Releases.HistoryEntityCounts(now - 30 * 86400L);
        var classificationMs = queryTimer.Elapsed.TotalMilliseconds;
        return new
        {
            Sources = conn.Query("""
                SELECT s.name,r.unified_category AS category,count(r.id) AS releases,
                       sum(CASE WHEN r.created_at_ts > 0 AND
                           COALESCE(r.published_at_ts,r.created_at_ts)<=@cutoff
                           AND COALESCE(r.title_manual_override,0)=0 THEN 1 ELSE 0 END) AS oldUncorrected
                FROM sources s LEFT JOIN releases r ON r.source_id=s.id
                GROUP BY s.id,r.unified_category ORDER BY s.id,r.unified_category
                """, new { cutoff = now - 30 * 86400L }),
            Age = conn.Query("""
                SELECT sum(age BETWEEN 0 AND 7) AS days0to7, sum(age BETWEEN 8 AND 30) AS days8to30,
                       sum(age BETWEEN 31 AND 60) AS days31to60, sum(age BETWEEN 61 AND 90) AS days61to90,
                       sum(age>90) AS over90
                FROM (SELECT (@now-coalesce(published_at_ts,created_at_ts))/86400 AS age FROM releases)
                """, new { now }).Single(),
            Entities = conn.Query("""
                SELECT retention_origin, count(*) AS total,
                       sum(NOT EXISTS(SELECT 1 FROM releases r WHERE r.entity_id=media_entities.id)) AS orphaned
                FROM media_entities GROUP BY retention_origin
                """),
            EntityReasons = entityReasons, ClassificationMs = classificationMs,
            ManualReleases = conn.ExecuteScalar<long>("SELECT count(*) FROM releases WHERE title_manual_override<>0"),
            PosterMatches = conn.ExecuteScalar<long>("SELECT count(*) FROM poster_matches"),
            ArrAssociations = conn.ExecuteScalar<long>("SELECT count(*) FROM media_entity_arr_status"),
            ReuseProofs = conn.ExecuteScalar<long>("SELECT count(*) FROM local_identity_reuse"),
            Posters = posters.Length, Stores = stores.Length,
            UnownedPosters = posters.Count(p => !posterOwners.Contains(Path.GetFileName(p))),
            UnownedStores = stores.Count(p => !storeOwners.Contains(Path.GetFileName(p))),
            DeclaredPosters = posterOwners.Count, DeclaredStores = storeOwners.Count,
            AllocatedKiB = Lot3AllocatedKiB(Path.GetDirectoryName(c.Db.DbPath)!),
            FlatBytes = posters.Sum(p => new FileInfo(p).Length),
            StoreBytes = stores.SelectMany(p => Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories))
                .Sum(p => new FileInfo(p).Length),
            Missing = Lot3Missing(c).Count,
            Sqlite = c.Releases.ReadSqliteStorage()
        };
    }

    private static long? Lot3AllocatedKiB(string root)
    {
        var cmd = new ProcessStartInfo("du") { RedirectStandardOutput = true, UseShellExecute = false };
        cmd.ArgumentList.Add("-sk");
        cmd.ArgumentList.Add(root);
        using var process = Process.Start(cmd) ?? throw new InvalidOperationException("du unavailable");
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0 && long.TryParse(output.Split('\t')[0], out var size) ? size : null;
    }

    private static void Lot3Sources(RetentionTestContext c)
    {
        using var conn = c.Db.Open();
        conn.Execute("""
            UPDATE sources SET name='active' WHERE id=1;
            INSERT INTO sources(id,name,enabled,torznab_url,api_key,auth_mode,created_at_ts,updated_at_ts)
            VALUES (2,'sparse',1,'http://127.0.0.1/sparse','fixture','query',1,1),
                   (3,'disabled',0,'http://127.0.0.1/disabled','fixture','query',1,1),
                   (4,'unavailable',1,'http://127.0.0.1/unavailable','fixture','query',1,1);
            """);
    }

    private static void Lot3File(RetentionTestContext c, string file, DateTimeOffset date)
    {
        var path = c.CreatePosterFile(file);
        File.WriteAllBytes(path, new byte[4096]);
        File.SetLastWriteTimeUtc(path, date.UtcDateTime);
    }

    private static int Lot3SeedBatch(RetentionTestContext c, int source, int day, int count,
        DateTimeOffset now, bool artwork = true)
    {
        var timestamp = now.ToUnixTimeSeconds();
        var rows = Enumerable.Range(0, count).Select(i => new TorznabItem
        {
            Guid = $"synthetic-{source}-{day}-{i}",
            PreserveGuid = true,
            Title = $"Synthetic Movie {source} {day + 100} {i} 2025 1080p",
            PublishedAtTs = i % 11 == 0 ? null : timestamp,
            CategoryId = 2000
        }).ToArray();
        var inserted = c.Releases.UpsertMany(source, "fixture", rows, timestamp);
        if (!artwork) return inserted;

        using var conn = c.Db.Open();
        using var tx = conn.BeginTransaction();
        for (var i = 0; i < count; i += 4)
        {
            var fileId = 100000 + (day + 100) * 1000 + source * 100 + i;
            var file = $"tmdb-{fileId}-w500.jpg";
            Lot3File(c, file, now);
            var store = i % 12 == 0 ? $"tmdb-{fileId}" : null;
            if (store is not null) c.CreateStoreDirectory(store);
            // Share the physical artwork between two releases when the second exists.
            conn.Execute("""
                UPDATE releases SET poster_file=@file,poster_store_dir=@store
                WHERE source_id=@source AND guid IN (@first,@second)
                """, new { file, store, source, first = rows[i].Guid, second = rows[Math.Min(i+1, count-1)].Guid }, tx);
        }
        tx.Commit();
        return inserted;
    }

    [Fact]
    public async Task Lot3_TimeSimulation()
    {
        using var reference = new RetentionTestContext();
        using var work = new RetentionTestContext();
        var clock = new Lot3Clock();
        clock.Advance(TimeSpan.FromDays(-200));
        var origin = clock.GetUtcNow();
        Lot3Sources(reference);
        const string manualFile = "tmdb-90-manual.jpg";
        const string unknownFile = "tmdb-91-w500.jpg";
        Lot3File(reference, manualFile, origin.AddDays(-70));
        Lot3File(reference, unknownFile, origin.AddDays(-70));
        var manualRelease = reference.CreateRelease("manual", origin.AddDays(-70).ToUnixTimeSeconds(), manualFile);
        var unknown = AddHistoryEntity(reference, "legacy protected", unknownFile, "legacy_unknown");
        var arr = AddHistoryEntity(reference, "arr protected");
        var donor = AddHistoryEntity(reference, "donor protected");
        var hand = AddHistoryEntity(reference, "manually matched", origin: "manual");
        const string cached = "tmdb-92-w500.jpg";
        Lot3File(reference, cached, origin.AddDays(-70));
        Lot3SeedBatch(reference, 3, -50, 35, origin.AddDays(-50));
        Lot3SeedBatch(reference, 4, -48, 25, origin.AddDays(-48));
        using (var src = reference.Db.Open())
        using (var dst = work.Db.Open())
        {
            src.Execute("""
                UPDATE releases SET title_manual_override=1 WHERE id=@manualRelease;
                UPDATE media_entities SET orphaned_at_ts=NULL WHERE id=@unknown;
                UPDATE media_entities SET orphaned_at_ts=@old, created_at_ts=@old, updated_at_ts=@old
                WHERE id IN (@hand,@arr,@donor);
                INSERT INTO media_entity_arr_status(entity_id,in_sonarr,checked_at_ts,match_method)
                VALUES(@arr,1,@old,'fixture');
                INSERT INTO local_identity_reuse VALUES(@manualRelease,999,1,@donor,'tmdb','123','fixture',@old);
                INSERT INTO poster_matches(fingerprint,match_source,poster_file,created_ts,last_seen_ts)
                VALUES('fixture-cache','manual','tmdb-92-w500.jpg',@old,@old);
                INSERT INTO releases(source_id,guid,title,created_at_ts,poster_file,title_manual_override)
                VALUES(1,'known-missing','Protected missing fixture',@old,'tmdb-9999999-w500.jpg',1);
                """, new { manualRelease, unknown, hand, arr, donor, old = origin.AddDays(-55).ToUnixTimeSeconds() });
            src.BackupDatabase(dst);
        }
        var srcRoot = reference.Posters.PostersDirPath;
        var dstRoot = work.Posters.PostersDirPath;
        foreach (var path in Directory.EnumerateFiles(srcRoot, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(dstRoot, Path.GetRelativePath(srcRoot, path));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(path, target);
            File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(path));
        }
        var referenceBefore = BusinessSnapshot(reference);
        var referenceFiles = HistorySnapshot(srcRoot);
        Lot3Integrity(reference);
        Lot3Integrity(work);
        var missingBefore = Lot3Missing(work);
        Assert.Single(missingBefore);
        work.Db.EnsureWalMode();
        Lot3Write(new { Scenario = "time", Day = 0, Snapshot = Lot3Snapshot(work, origin.ToUnixTimeSeconds()) });

        work.Settings.SaveMaintenance(new() { AutomaticReleaseExpirationEnabled = true, AutomaticHistoryPurgeEnabled = true });
        var reports = new List<HistoryMaintenanceReport>();
        var rate = new List<long>();
        var added = 0;
        var worker = MaintenanceWorker(work, clock);
        var timer = Stopwatch.StartNew();
        for (var day = 0; day < 184; day++)
        {
            var now = clock.GetUtcNow();
            added += Lot3SeedBatch(work, 1, day, 36, now);
            if (day % 3 == 0) added += Lot3SeedBatch(work, 2, day, 2, now);
            for (var window = 0; window < 3; window++)
            {
                if (day == 70 && window == 1) worker = MaintenanceWorker(work, clock);
                var report = await worker.RunCycleAsync();
                reports.Add(report);
                Assert.Equal(0, report.Cleanup.Errors);
                long ts = clock.GetUtcNow().ToUnixTimeSeconds();
                using (var conn = work.Db.Open())
                {
                    // SQLite triggers use wall time, which is later than the entire
                    // simulated interval. Translate new orphan timestamps only.
                    conn.Execute("UPDATE media_entities SET orphaned_at_ts=@ts WHERE orphaned_at_ts>@ts", new { ts });
                    if (window == 2) rate.Add(conn.ExecuteScalar<long>("""
                        SELECT count(*) FROM releases WHERE title_manual_override=0
                        AND COALESCE(published_at_ts,created_at_ts)<=@cutoff
                        """, new { cutoff = ts - 30 * 86400L }));
                }
                clock.Advance(TimeSpan.FromHours(8));
            }

            if (day == 2)
            {
                var rss = new[]
                {
                    new TorznabItem { Guid = "synthetic-3--50-0", PreserveGuid = true, Title = "Republished with new date", PublishedAtTs = now.ToUnixTimeSeconds(), CategoryId = 2000 },
                    new TorznabItem { Guid = "synthetic-4--48-0", PreserveGuid = true, Title = "Republished without date", CategoryId = 2000 }
                };
                Assert.Equal(0, work.Releases.UpsertMany(3, "fixture", [rss[0]], now.ToUnixTimeSeconds()));
                Assert.Equal(0, work.Releases.UpsertMany(4, "fixture", [rss[1]], now.ToUnixTimeSeconds()));
            }

            if ((day + 1) % 30 == 0 || day == 183)
                Lot3Write(new { Scenario = "time", Day = day + 1, OlderBacklog = rate[^1],
                    Snapshot = Lot3Snapshot(work, clock.GetUtcNow().ToUnixTimeSeconds()) });
        }

        Assert.InRange(rate.Skip(120).Max(), 0, 1000);
        Assert.True(rate.TakeLast(30).Average() <= rate.Skip(120).Take(30).Average() + 100);
        Lot3Integrity(work);
        Assert.Empty(Lot3Missing(work).Except(missingBefore));
        Assert.True(File.Exists(Path.Combine(work.Posters.PostersDirPath, manualFile)));
        Assert.True(File.Exists(Path.Combine(work.Posters.PostersDirPath, unknownFile)));
        Assert.True(File.Exists(Path.Combine(work.Posters.PostersDirPath, cached)));
        Assert.All(new[] { unknown, hand, arr, donor }, id => Assert.True(HistoryExists(work, id)));
        using (var conn = work.Db.Open())
        {
            Assert.Equal(0, conn.ExecuteScalar<int>("SELECT count(*) FROM releases WHERE source_id IN (3,4)"));
            Assert.Equal("manual", conn.QuerySingle<string>("SELECT guid FROM releases WHERE id=@manualRelease AND title_manual_override=1", new { manualRelease }));
        }
        Assert.Equal(referenceBefore, BusinessSnapshot(reference));
        Assert.Equal(referenceFiles.OrderBy(kv => kv.Key), HistorySnapshot(srcRoot).OrderBy(kv => kv.Key));
        Lot3Write(new { Scenario = "time", Added = added, ElapsedMs = timer.ElapsedMilliseconds,
            Months = rate.Chunk(30).Select(values => new { Min = values.Min(), Mean = values.Average(), Max = values.Max() }),
            Totals = Lot3Totals(reports) });
    }

    [Fact]
    public async Task Lot3_ScaleSample()
    {
        using var work = new RetentionTestContext();
        var clock = new Lot3Clock();
        var start = clock.GetUtcNow();
        var ts = start.AddDays(-90).ToUnixTimeSeconds();
        work.Db.EnsureWalMode();
        Lot3Sources(work);
        using (var conn = work.Db.Open())
        {
            conn.Execute("""
                WITH RECURSIVE seq(n) AS (SELECT 1 UNION ALL SELECT n+1 FROM seq WHERE n<105000)
                INSERT INTO media_entities(unified_category,title_clean,created_at_ts,updated_at_ts,retention_origin,poster_file,orphaned_at_ts)
                SELECT 'Film','scale-'||n,@ts,@ts,
                    CASE WHEN n<=1000 THEN 'automatic' ELSE 'legacy_unknown' END,
                    CASE WHEN n<=19000 THEN 'tmdb-'||(300000+n)||'-w500.jpg' END,NULL FROM seq;
                UPDATE media_entities SET orphaned_at_ts=CASE WHEN retention_origin='automatic' THEN @ts ELSE NULL END;
                """, new { ts });
        }
        for (var i = 1; i <= 20000; i++) Lot3File(work, $"tmdb-{300000+i}-w500.jpg", start.AddDays(-90));
        for (var i = 0; i < 260; i++) work.CreateStoreDirectory($"rawg-{400000+i}");
        for (var source = 1; source <= 4; source++) Lot3SeedBatch(work, source, -60, 1200, start.AddDays(-60), artwork: false);
        var missingBefore = Lot3Missing(work);
        Lot3Integrity(work);
        Lot3Write(new { Scenario = "scale", Phase = "before", Snapshot = Lot3Snapshot(work, start.ToUnixTimeSeconds()) });
        work.Settings.SaveMaintenance(new() { AutomaticReleaseExpirationEnabled = true, AutomaticHistoryPurgeEnabled = true });
        var worker = MaintenanceWorker(work, clock);
        var reports = new List<HistoryMaintenanceReport>();
        for (var n = 0; n < 110; n++)
        {
            var report = await worker.RunCycleAsync();
            reports.Add(report);
            var state = work.Releases.ReadHistoryMaintenance<HistoryMaintenanceState>("cursor");
            Lot3Write(new { Scenario = "scale-cycle", Cycle = n + 1, State = state, Counters = Lot3Totals([report]) });
            clock.Advance(TimeSpan.FromHours(1));
            if (reports.Sum(x => x.ReleasesDeleted) == 4800 &&
                reports.Sum(x => x.Cleanup.PostersDeleted) == 2000) break;
        }
        Assert.All(reports, report => Assert.Equal(0, report.Cleanup.Errors));
        Assert.All(reports, report => Assert.InRange(report.ReleasesExamined, 0, 100));
        Assert.All(reports, report => Assert.InRange(report.EntitiesExamined, 0, 100));
        Assert.All(reports, report => Assert.InRange(report.Cleanup.PosterDeleteAttempts, 0, 100));
        Assert.Equal(4800, reports.Sum(x => x.ReleasesDeleted));
        Assert.Equal(2000, reports.Sum(x => x.Cleanup.PostersDeleted));
        Assert.Equal(260, reports.Sum(x => x.StoresDeleted));
        Lot3Integrity(work);
        Assert.Empty(Lot3Missing(work).Except(missingBefore));
        Lot3Write(new { Scenario = "scale", Phase = "after", Snapshot = Lot3Snapshot(work, clock.GetUtcNow().ToUnixTimeSeconds()), Totals = Lot3Totals(reports) });
    }

    // Advance only calendar time. TimeProvider still uses the real monotonic
    // clock and timers, so per-cycle durations and the real budget stay measurable.
    private sealed class Lot3Clock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => _now;
        internal void Advance(TimeSpan amount) => _now += amount;
    }

    private static object Lot3Totals(IReadOnlyCollection<HistoryMaintenanceReport> reports) => new
    {
        Cycles = reports.Count,
        Releases = reports.Sum(r => r.ReleasesExamined),
        ReleasesEligible = reports.Sum(r => r.ReleasesEligible),
        ReleasesDeleted = reports.Sum(r => r.ReleasesDeleted),
        ReleasesManual = reports.Sum(r => r.ReleaseManualCorrections),
        Entities = reports.Sum(r => r.EntitiesExamined),
        EntitiesEligible = reports.Sum(r => r.Cleanup.EntityCandidates),
        EntitiesDeleted = reports.Sum(r => r.Cleanup.EntitiesDeleted),
        Posters = reports.Sum(r => r.Cleanup.PostersScanned),
        PostersEligible = reports.Sum(r => r.Cleanup.PosterCandidates),
        PostersDeleted = reports.Sum(r => r.Cleanup.PostersDeleted),
        Stores = reports.Sum(r => r.Cleanup.StoresScanned),
        StoresEligible = reports.Sum(r => r.StoresEligible),
        StoresDeleted = reports.Sum(r => r.StoresDeleted),
        Bytes = reports.Sum(r => r.Cleanup.ReclaimedBytes),
        Errors = reports.Sum(r => r.Cleanup.Errors),
        Missing = reports.Sum(r => r.Cleanup.MissingPosterFiles + r.Cleanup.MissingStoreDirectories),
        Deferred = reports.Sum(r => r.DeferredItems),
        Budget = reports.Count(r => r.BudgetExpired),
        AverageMs = reports.Average(r => r.DurationMs),
        MaxMs = reports.Max(r => r.DurationMs),
        Names = reports.Sum(r => r.DirectoryNamesEnumerated),
        EnumerationMs = reports.Sum(r => r.DirectoryEnumerationMs),
        PhaseMs = reports.SelectMany(r => r.Lot3PhaseMs).GroupBy(kv => kv.Key)
            .ToDictionary(g => g.Key, g => g.Average(kv => kv.Value)),
        Protections = reports.SelectMany(r => r.Cleanup.ProtectionReasons)
            .GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value))
    };
}
