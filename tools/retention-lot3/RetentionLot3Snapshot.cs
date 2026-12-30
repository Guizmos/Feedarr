using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Feedarr.Api.Tests;

public sealed partial class RetentionServiceTests
{
    [Fact]
    public async Task Lot3Snapshot_Replay()
    {
        var path = Environment.GetEnvironmentVariable("FEEDARR_LOT3_SNAPSHOT")
            ?? throw new InvalidOperationException("Set FEEDARR_LOT3_SNAPSHOT to an offline technical copy.");
        var snapshot = Path.GetFullPath(path);
        if (!File.Exists(Path.Combine(snapshot, ".feedarr-lot3-snapshot")))
            throw new InvalidOperationException("The offline reference must carry .feedarr-lot3-snapshot.");
        EnsureUnlinked(snapshot);
        if (File.Exists(Path.Combine(snapshot, "feedarr.db-journal")))
            throw new InvalidOperationException("Rollback journal found. Verify the snapshot before replay.");
        var cycles = int.Parse(Environment.GetEnvironmentVariable("FEEDARR_LOT3_CYCLES") ?? "1");
        Assert.InRange(cycles, 1, 2000);
        var live = Environment.GetEnvironmentVariable("FEEDARR_LOT3_PURGE_CLONE") == "yes";

        using var staging = new TestWorkspace();
        using var work = new RetentionTestContext();
        foreach (var name in new[] { "feedarr.db", "feedarr.db-wal", "feedarr.db-shm" })
        {
            var source = Path.Combine(snapshot, name);
            if (!File.Exists(source) && name != "feedarr.db") continue;
            EnsureUnlinked(source);
            File.Copy(source, Path.Combine(staging.DataDir, name));
        }

        // Open SQLite only in the copy created by the harness. A coherent WAL
        // accompanies the snapshot when present. Source files are never opened by SQLite.
        using (var incoming = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(staging.DataDir, "feedarr.db"), Mode = SqliteOpenMode.ReadWrite, Pooling = false
        }.ToString()))
        using (var conn = work.Db.Open())
        {
            incoming.Open();
            var migrated = conn.Query<string>("SELECT id FROM schema_migrations").ToHashSet(StringComparer.Ordinal);
            Assert.True(migrated.SetEquals(incoming.Query<string>("SELECT id FROM schema_migrations")),
                "Use a technical copy already at the target schema. See A6.5b for a separate migration rehearsal.");
            Assert.Equal("ok", incoming.QuerySingle<string>("PRAGMA quick_check"));
            Assert.Empty(incoming.Query("PRAGMA foreign_key_check"));
            incoming.BackupDatabase(conn);
        }
        CopyTree(Path.Combine(snapshot, "posters"), work.Posters.PostersDirPath);

        var clock = new Lot3Clock();
        Lot3Integrity(work);
        var before = SnapshotMissing(work);
        var protectedBefore = SnapshotManual(work);
        Lot3Write(new { Scenario = "snapshot", State = "before", MissingOwners = before.Count,
            Snapshot = Lot3Snapshot(work, clock.GetUtcNow().ToUnixTimeSeconds()) });
        var settings = work.Settings.GetMaintenance(new());
        settings.ReleaseRetentionDays = 30;
        settings.AutomaticReleaseExpirationEnabled = live;
        settings.AutomaticHistoryPurgeEnabled = live;
        settings.AutomaticDerivedStoreEvictionEnabled = false;
        work.Settings.SaveMaintenance(settings);

        var worker = MaintenanceWorker(work, clock);
        var reports = new List<Feedarr.Api.Services.HistoryMaintenanceReport>();
        for (var n = 0; n < cycles; n++)
        {
            if (n == cycles / 2) worker = MaintenanceWorker(work, clock);
            var report = await worker.RunCycleAsync();
            reports.Add(report);
            Lot3Write(new { Scenario = "snapshot-cycle", Cycle = n + 1, Report = report,
                PhaseMs = report.Lot3PhaseMs,
                Cursor = work.Releases.ReadHistoryMaintenance<Feedarr.Api.Services.HistoryMaintenanceState>("cursor") });
            Assert.Equal(0, report.Cleanup.Errors);
        }
        Lot3Integrity(work);
        var after = SnapshotMissing(work);
        Assert.DoesNotContain(after, kv => kv.Value > before.GetValueOrDefault(kv.Key));
        Assert.Equal(protectedBefore, SnapshotManual(work));
        Lot3Write(new { Scenario = "snapshot", State = "after", MissingOwners = after.Count, NewBroken = 0,
            Snapshot = Lot3Snapshot(work, clock.GetUtcNow().ToUnixTimeSeconds()), Totals = Lot3Totals(reports) });
    }

    private static void EnsureUnlinked(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked input is not supported in a portable snapshot replay.");
    }

    private static void CopyTree(string source, string destination)
    {
        EnsureUnlinked(source);
        Directory.CreateDirectory(destination);
        foreach (var entry in Directory.EnumerateFileSystemEntries(source))
        {
            EnsureUnlinked(entry);
            var target = Path.Combine(destination, Path.GetFileName(entry));
            if (Directory.Exists(entry)) CopyTree(entry, target);
            else
            {
                File.Copy(entry, target);
                File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(entry));
            }
        }
    }

    private static Dictionary<string, long> SnapshotMissing(RetentionTestContext c)
    {
        using var conn = c.Db.Open();
        var missing = new Dictionary<string, long>(StringComparer.Ordinal);
        var columns = conn.Query<(string Table, string Column)>("""
            SELECT t.name,c.name FROM sqlite_master t JOIN pragma_table_info(t.name) c
            WHERE t.type='table' AND t.name NOT LIKE 'sqlite_%'
            AND lower(c.name) IN ('poster_file','poster_store_dir','store_dir')
            """).ToArray();
        foreach (var (table, column) in columns)
        {
            var name = "\"" + column.Replace("\"", "\"\"") + "\"";
            var relation = "\"" + table.Replace("\"", "\"\"") + "\"";
            var poster = column.Equals("poster_file", StringComparison.OrdinalIgnoreCase);
            var root = poster ? c.Posters.PostersDirPath : c.Posters.PosterStoreDirPath;
            foreach (var (file, owners) in conn.Query<(string File, long Owners)>(
                $"SELECT {name},COUNT(*) FROM {relation} WHERE COALESCE({name},'')<>'' GROUP BY {name}"))
            {
                var safe = file is not ("." or "..") && file.IndexOfAny(['/', '\\', ':', '\0']) < 0;
                if (!safe || !(poster ? File.Exists(Path.Combine(root, file)) : Directory.Exists(Path.Combine(root, file))))
                    missing[JsonSerializer.Serialize(new[] { table, column, file })] = owners;
            }
        }
        return missing;
    }

    private static string SnapshotManual(RetentionTestContext c)
    {
        using var conn = c.Db.Open();
        return JsonSerializer.Serialize(new
        {
            Releases = conn.Query("""
                SELECT id, title, title_clean, title_manual_override, poster_file, poster_size, entity_id
                FROM releases WHERE title_manual_override<>0 OR poster_size='manual'
                  OR lower(COALESCE(poster_file,'')) LIKE '%-manual%' ORDER BY id
                """),
            Entities = conn.Query("""
                SELECT * FROM media_entities WHERE retention_origin='manual'
                  OR manual_match_provider IS NOT NULL OR manual_match_type IS NOT NULL OR manual_match_id IS NOT NULL
                  OR lower(COALESCE(poster_file,'')) LIKE '%-manual%' ORDER BY id
                """),
            Cache = conn.Query("""
                SELECT * FROM poster_matches WHERE lower(COALESCE(match_source,'')) LIKE '%manual%'
                  OR lower(COALESCE(poster_file,'')) LIKE '%-manual%' ORDER BY fingerprint
                """)
        });
    }
}
