using Microsoft.Data.Sqlite;

namespace Feedarr.Api.Data;

public static class StartupDatabaseGuard
{
    public static void Validate(string databasePath)
    {
        if (!File.Exists(databasePath)) return;

        // SQLite read-only connections can still create WAL sidecars. Inspect a
        // private snapshot instead, including committed, uncheckpointed WAL data.
        var scratch = Path.Combine(Path.GetTempPath(), "feedarr-schema-" + Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(scratch);
        else Directory.CreateDirectory(scratch, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            var snapshot = Path.Combine(scratch, "database.db");
            File.Copy(databasePath, snapshot);
            if (File.Exists(databasePath + "-wal")) File.Copy(databasePath + "-wal", snapshot + "-wal");
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = snapshot, Mode = SqliteOpenMode.ReadOnly, Pooling = false
            }.ToString());
            connection.Open();
            // V1 also had sessions: require the V2 identity/provenance schema
            // and session schema. Administrator/transport migrations may still
            // be pending on an otherwise compatible beta V2 database.
            foreach (var (table, columns) in new (string, string[])[]
            {
                ("media_entities", ["tmdb_media_type", "match_revision", "manual_match_provider"]),
                ("releases", ["tmdb_media_type", "ext_snapshot_version"]),
                ("web_sessions", ["token_hash", "generation"])
            })
            {
                using var command = connection.CreateCommand();
                command.CommandText = $"PRAGMA table_info({table})";
                using var reader = command.ExecuteReader();
                var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                while (reader.Read()) found.Add(reader.GetString(1));
                if (columns.Any(column => !found.Contains(column))) throw new InvalidDataException("Incompatible schema");
            }
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            throw new InvalidOperationException(
                "Feedarr V3: incompatible V1 or unsupported database. A fresh installation in a NEW data directory is required. " +
                "No automatic migration is supported. Existing data has not been modified; keep the original directory for V1.", ex);
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }
}
