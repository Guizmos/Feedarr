using System.Text.Json;
using Dapper;
using Feedarr.Api.Controllers;
using Feedarr.Api.Data;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models.Settings;
using Feedarr.Api.Options;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Feedarr.Api.Tests;

public sealed class LoggingCollectionPolicyTests : IDisposable
{
    private const string Sources = "sources-indexers";
    private const string Started = "indexer.request.started";
    private const string Empty = "indexer.category.empty";
    private const string Candidate = "sources.console.trace";
    private const string Audit = "maintenance.entities.reclaimed";
    private const string History = "rss.sync.completed";
    private const string Torznab = "Feedarr.Api.Services.Torznab.TorznabClient";

    private readonly string directory = Path.Combine(Path.GetTempPath(), "feedarr-logging-policy-" + Guid.NewGuid().ToString("N"));
    private readonly TestClock clock = new();

    private Db Database()
    {
        var db = new Db(OptionsFactory.Create(new AppOptions { DataDir = directory }));
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        return db;
    }

    [Fact]
    public void L6LeavesLegacyFamilySelectionsIntactUntilExplicitOptIn()
    {
        const string added = "indexer.request.http_failed";
        var db = Database();
        using (var conn = db.Open())
            conn.Execute("""
                INSERT INTO app_settings(key,value_json,updated_at_ts)
                VALUES ('logging','{"minimumLevel":"Debug","version":12,"families":{"sources-indexers":true},
                    "events":{"indexer.category.empty":false}}',unixepoch());
                """);

        var repository = new SettingsRepository(db);
        var runtime = new RuntimeLogLevel(clock);
        runtime.Configure(repository.GetLogging());
        var controller = new LoggingSettingsController(repository, runtime, clock);
        Assert.True(runtime.ShouldCollect(Started, LogLevel.Debug));
        Assert.False(runtime.ShouldCollect(Empty, LogLevel.Debug));
        Assert.False(runtime.ShouldCollect(added, LogLevel.Warning));
        Assert.False(repository.GetLogging().Events[added]);
        Assert.Equal(13, repository.GetLogging().Version);

        // An open pre-L6 draft cannot remove the migrated exclusions with its complete old maps.
        Assert.IsType<ConflictObjectResult>(controller.Put(new()
        {
            Version = 12, Families = new() { [Sources] = true }, Events = new() { [Empty] = false }
        }));
        Assert.False(runtime.ShouldCollect(added, LogLevel.Warning));

        Assert.IsType<OkObjectResult>(controller.Put(new() { MinimumLevel = "Error" }));
        Assert.IsType<OkObjectResult>(controller.Start(new("Trace", 15)));
        Assert.False(runtime.ShouldCollect(added, LogLevel.Warning));
        Assert.IsType<OkObjectResult>(controller.Put(new()
        {
            Version = 15, Events = new() { [added] = true, [Empty] = false }
        }));
        Assert.True(runtime.ShouldCollect(added, LogLevel.Warning));
        Assert.IsType<OkObjectResult>(controller.Stop());
        Assert.False(runtime.ShouldCollect(added, LogLevel.Warning));

        Assert.IsType<OkObjectResult>(controller.Put(new()
        {
            Version = 17, MinimumLevel = "Debug", Families = new() { [Sources] = true },
            Events = new() { [Empty] = false }
        }));
        runtime.Configure(new SettingsRepository(db).GetLogging());
        Assert.True(runtime.ShouldCollect(added, LogLevel.Warning));
        Assert.False(runtime.ShouldCollect(Empty, LogLevel.Debug));
        Assert.IsType<OkObjectResult>(controller.Put(new() { Version = 18, ResetToDefaults = true }));
        Assert.False(runtime.ShouldCollect(added, LogLevel.Warning));
    }

    [Fact]
    public void ReadsLegacySettingsAndLevelOnlyClientsPreserveOverrides()
    {
        var db = Database();
        using (var conn = db.Open())
            conn.Execute("""
                INSERT INTO app_settings(key,value_json,updated_at_ts)
                VALUES ('logging','{"minimumLevel":"Debug"}',unixepoch());
                """);

        var repository = new SettingsRepository(db);
        var runtime = new RuntimeLogLevel(clock);
        runtime.Configure(repository.GetLogging());
        var controller = new LoggingSettingsController(repository, runtime, clock);

        Assert.Equal(0, repository.GetLogging().Version);
        Assert.True(runtime.ShouldCollect(Started, LogLevel.Debug));
        Assert.False(runtime.ShouldCollect(Candidate, LogLevel.Warning));

        Assert.IsType<OkObjectResult>(controller.Put(new() { Version = 0, Events = new() { [Started] = false } }));
        Assert.IsType<OkObjectResult>(controller.Put(new() { MinimumLevel = "Trace" }));
        Assert.Equal(2, repository.GetLogging().Version);
        Assert.False(runtime.ShouldCollect(Started, LogLevel.Debug));
        Assert.True(runtime.ShouldCollect(Empty, LogLevel.Debug));

        var restarted = new RuntimeLogLevel(clock);
        restarted.Configure(new SettingsRepository(db).GetLogging());
        Assert.Equal("Trace", restarted.MinimumLevel);
        Assert.False(restarted.ShouldCollect(Started, LogLevel.Debug));

        Assert.IsType<OkObjectResult>(controller.Put(new() { Version = 2, ResetToDefaults = true }));
        Assert.Empty(repository.GetLogging().Events);
        Assert.Equal("Information", runtime.MinimumLevel);
        Assert.False(runtime.ShouldCollect(Started, LogLevel.Debug));
    }

    [Fact]
    public void CompiledPolicyUsesOverridesBeforeThresholdAndTemporaryModeNeverReenablesEvents()
    {
        var runtime = new RuntimeLogLevel(clock);
        runtime.Configure(new LoggingSettings
        {
            MinimumLevel = "Error",
            DiagnosticLevel = "Debug",
            DiagnosticExpiresAt = clock.GetUtcNow().AddMinutes(15),
            Families = new() { [Sources] = false, ["maintenance-storage"] = false },
            Events = new() { [Started] = true, [Candidate] = true, [Audit] = false }
        });

        Assert.True(runtime.ShouldCollect(Started, LogLevel.Debug));
        Assert.False(runtime.ShouldCollect(Empty, LogLevel.Debug));
        Assert.False(runtime.ShouldCollect(Candidate, LogLevel.Warning));
        Assert.False(runtime.ShouldCollect(History, LogLevel.Information));
        Assert.True(runtime.ShouldCollect(Audit, LogLevel.Information));
        Assert.False(runtime.ShouldCollect("sources.indexer.created", LogLevel.Information));
        Assert.True(runtime.IsEnabled(LogLevel.Debug, Torznab));
        Assert.False(runtime.IsEnabled(LogLevel.Debug, "Feedarr.Api.Unrelated"));

        var buffer = new DiagnosticLogBuffer(clock);
        using var provider = new ActivityDiagnosticLoggerProvider(buffer, runtime);
        var logger = provider.CreateLogger(Torznab);
        logger.LogDebug("Torznab category {CategoryId} returned 0 items", 5);
        logger.LogWarning("Torznab HTTP {StatusCode} operation={Operation} host={Host} correlationId={CorrelationId}",
            502, "caps", "example.test", "synthetic");
        Assert.False(buffer.Reader.TryRead(out _));
        logger.LogDebug("Torznab fetch host={Host} mode={Mode}", "example.test", "rss");
        Assert.True(buffer.Reader.TryRead(out _));

        clock.Now += TimeSpan.FromMinutes(15);
        Assert.False(runtime.DiagnosticActive);
        Assert.False(runtime.ShouldCollect(Started, LogLevel.Debug));
        Assert.False(runtime.ShouldCollect(Empty, LogLevel.Debug));
    }

    [Fact]
    public void RespectsSeveritySpecificPosterDecisionsWithoutChangingConsoleThreshold()
    {
        const string category = "Feedarr.Api.Services.Posters.PosterFetchJobProcessor";
        const string template = "Poster worker {WorkerId} job ended without a poster {ItemId} status={Status}";
        var runtime = new RuntimeLogLevel(clock);
        Assert.Null(runtime.FindProjection(category, template, LogLevel.Information));
        Assert.NotNull(runtime.FindProjection(category, template, LogLevel.Warning));
        Assert.NotNull(runtime.FindProjection(category, template, LogLevel.Error));

        runtime.Configure(new LoggingSettings
        {
            MinimumLevel = "Debug",
            Events = new() { ["posters.job.failed"] = false }
        });
        Assert.NotNull(runtime.FindProjection(category, template, LogLevel.Information));
        Assert.NotNull(runtime.FindProjection(category, template, LogLevel.Warning));
        Assert.Null(runtime.FindProjection(category, template, LogLevel.Error));
        Assert.True(runtime.IsEnabled(LogLevel.Error, category));
    }

    [Fact]
    public void RejectsUnknownAndLockedPreferencesAndCanDescribePartialFamilyState()
    {
        var repository = new SettingsRepository(Database());
        var runtime = new RuntimeLogLevel(clock);
        var controller = new LoggingSettingsController(repository, runtime, clock);

        foreach (var id in new[] { Candidate, Audit, History, "invalid.event.id" })
            Assert.IsType<BadRequestObjectResult>(controller.Put(new() { Version = 0, Events = new() { [id] = false } }));
        Assert.IsType<BadRequestObjectResult>(controller.Put(new() { Version = 0, Families = new() { ["missing"] = false } }));
        Assert.IsType<BadRequestObjectResult>(controller.Put(new() { Version = 0, Families = new() { ["security-startup"] = false } }));
        Assert.IsType<BadRequestObjectResult>(controller.Put(new() { Families = new() { [Sources] = false } }));
        Assert.Equal(0, repository.GetLogging().Version);

        var result = Assert.IsType<OkObjectResult>(controller.Put(new()
        {
            Version = 0,
            Families = new() { [Sources] = false },
            Events = new() { [Started] = true }
        }));
        var json = JsonSerializer.SerializeToElement(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var policy = json.GetProperty("policy");
        Assert.Equal(json.GetProperty("version").GetInt64(), policy.GetProperty("version").GetInt64());
        var sources = policy.GetProperty("families").EnumerateArray().Single(item => item.GetProperty("id").GetString() == Sources);
        Assert.Equal("partial", sources.GetProperty("state").GetString());
        Assert.Equal(1, sources.GetProperty("enabled").GetInt32());
        var audit = policy.GetProperty("events").EnumerateArray().Single(item => item.GetProperty("id").GetString() == Audit);
        Assert.Equal("transactional_audit", audit.GetProperty("lockReason").GetString());
        var direct = policy.GetProperty("events").EnumerateArray().Single(item => item.GetProperty("id").GetString() == "sources.indexer.created");
        Assert.True(direct.GetProperty("enforced").GetBoolean());
    }

    [Fact]
    public async Task ConcurrentVersionedWritesHaveOneWinnerAndFailedSaveKeepsTheSnapshot()
    {
        var db = Database();
        var repository = new SettingsRepository(db);
        var runtime = new RuntimeLogLevel(clock);
        var controller = new LoggingSettingsController(repository, runtime, clock);
        var operations = new[] { "Warning", "Debug" }.Select(level => Task.Run(() =>
            controller.Put(new() { Version = 0, MinimumLevel = level }))).ToArray();
        var results = await Task.WhenAll(operations);
        Assert.Single(results.OfType<OkObjectResult>());
        Assert.Single(results.OfType<ConflictObjectResult>());
        var current = repository.GetLogging();
        Assert.Equal(1, current.Version);
        Assert.Equal(current.MinimumLevel, runtime.MinimumLevel);

        using var conn = db.Open();
        conn.Execute("""
            CREATE TRIGGER reject_logging_save BEFORE UPDATE ON app_settings
            WHEN NEW.key = 'logging' BEGIN SELECT RAISE(ABORT, 'fixture'); END;
            """);
        var previous = runtime.Snapshot;
        Assert.Throws<SqliteException>(() => controller.Put(new() { Version = 1, MinimumLevel = "Error" }));
        Assert.Same(previous, runtime.Snapshot);
        Assert.Equal(1, repository.GetLogging().Version);

        conn.Execute("DROP TABLE app_settings;");
        Assert.Equal(current.MinimumLevel == "Debug", runtime.ShouldCollect(Started, LogLevel.Debug));
        Assert.False(runtime.ShouldCollect(Candidate, LogLevel.Warning));
        Assert.Equal(current.MinimumLevel == "Debug",
            runtime.FindProjection(Torznab, "Torznab fetch host={Host} mode={Mode}", LogLevel.Debug) is not null);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
