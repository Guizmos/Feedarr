using System.Security.Cryptography;
using Dapper;
using Feedarr.Api.Data;
using Feedarr.Api.Options;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Feedarr.Api.Tests;

public sealed class StartupDatabaseGuardTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "feedarr-startup-test-" + Guid.NewGuid().ToString("N"));
    private string DatabasePath => Path.Combine(root, "feedarr.db");

    [Fact]
    public void FreshInstallationDoesNotCreateDataDirectory()
    {
        StartupDatabaseGuard.Validate(DatabasePath);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void V1WithSessionsIsRejectedWithoutChangingAnyFiles()
    {
        Directory.CreateDirectory(root);
        using (var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False"))
        {
            connection.Open();
            connection.Execute("CREATE TABLE releases(id INTEGER); CREATE TABLE media_entities(id INTEGER); CREATE TABLE web_sessions(token_hash TEXT, generation INTEGER); INSERT INTO releases VALUES(42);");
        }
        File.WriteAllText(Path.Combine(root, "precious-key"), "preserve this key");
        var before = Fingerprints();
        var error = Assert.Throws<InvalidOperationException>(() => StartupDatabaseGuard.Validate(DatabasePath));
        Assert.Contains("NEW data directory", error.Message);
        Assert.Equal(before, Fingerprints());
    }

    [Fact]
    public void CompatibleBetaIncludingUncheckpointedWalIsAcceptedWithoutWrites()
    {
        var db = new Db(OptionsFactory.Create(new AppOptions { DataDir = root }));
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        using var connection = db.Open();
        connection.Execute("PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; CREATE TABLE guard_wal_fixture(id INTEGER); INSERT INTO guard_wal_fixture VALUES(42);");
        var before = Fingerprints();
        StartupDatabaseGuard.Validate(DatabasePath);
        Assert.Equal(before, Fingerprints());
    }

    [Fact]
    public void CompatibleBetaWithPendingAdministratorMigrationsIsAcceptedWithoutWrites()
    {
        var db = new Db(OptionsFactory.Create(new AppOptions { DataDir = root }));
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        using (var connection = db.Open())
        {
            connection.Execute("DROP TRIGGER initial_security_inserted; DROP TRIGGER initial_security_updated; DROP TABLE instance_initialization; DROP TABLE security_transport_migration; ALTER TABLE web_sessions DROP COLUMN secure_only;");
        }
        var before = Fingerprints();
        StartupDatabaseGuard.Validate(DatabasePath);
        Assert.Equal(before, Fingerprints());
    }

    [Fact]
    public void EmptyExistingDatabaseIsRejectedRatherThanReset()
    {
        Directory.CreateDirectory(root);
        File.WriteAllBytes(DatabasePath, []);
        Assert.Throws<InvalidOperationException>(() => StartupDatabaseGuard.Validate(DatabasePath));
        Assert.Equal(0, new FileInfo(DatabasePath).Length);
    }

    private string[] Fingerprints() => Directory.GetFiles(root, "*", SearchOption.AllDirectories)
        .OrderBy(path => path, StringComparer.Ordinal)
        .Select(path => Path.GetRelativePath(root, path) + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))))
        .ToArray();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
}
