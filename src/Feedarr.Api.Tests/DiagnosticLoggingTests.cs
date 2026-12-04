using System.Diagnostics;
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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Feedarr.Api.Tests;

public sealed class DiagnosticLoggingTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private readonly Clock clock = new();
    private readonly string directory = Path.Combine(Path.GetTempPath(), "feedarr-diagnostics-" + Guid.NewGuid().ToString("N"));
    private Db Database()
    {
        var db = new Db(OptionsFactory.Create(new AppOptions { DataDir = directory }));
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run(); return db;
    }
    private const string Torznab = "Feedarr.Api.Services.Torznab.TorznabClient";
    private static KeyValuePair<string, object?>[] State(int id = 1) => [new("{OriginalFormat}", "Torznab category {CategoryId} returned 0 items"), new("CategoryId", id)];
    [Fact]
    public void NewBindingsProjectOnlyDeclaredIntegralFieldsAfterOptIn()
    {
        var runtime = new RuntimeLogLevel(clock);
        var buffer = new DiagnosticLogBuffer(clock);
        var scope = new LoggerExternalScopeProvider();
        using var withSecretScope = scope.Push(new[] { new KeyValuePair<string, object?>("CorrelationId", "fake-secret") });
        var catalog = DiagnosticEventCatalog.ReadCatalog().ToDictionary(item => item.Id);
        var bindings = DiagnosticEventCatalog.AuthorizedTemplates
            .Select(pair => (pair, entry: DiagnosticEventCatalog.Find(pair.Category, pair.Template)!))
            .Where(item => !item.entry.NumericFields.IsDefault).ToArray();
        Assert.Equal(20, bindings.Length);

        foreach (var (pair, entry) in bindings)
        {
            var id = Assert.Single(entry.EventIds);
            var level = RuntimeLogLevel.Parse(Assert.Single(catalog[id].Levels));
            KeyValuePair<string, object?>[] state =
            [
                new("{OriginalFormat}", pair.Template), new("Host", "https://user:fake-secret@test"),
                new("Title", "fake-secret"), new("Body", "{\"token\":\"fake-secret\"}"), new("Year", 2026),
                .. entry.NumericFields.Select(field => new KeyValuePair<string, object?>(field, 42L))
            ];
            runtime.Configure(new() { MinimumLevel = "Trace" });
            buffer.Capture(pair.Category, level, state, null, scope, runtime);
            Assert.False(buffer.Reader.TryRead(out _));

            runtime.Configure(new() { MinimumLevel = "Trace", Events = new() { [id] = true } });
            buffer.Capture(pair.Category, level, state, new Exception("fake-secret"), scope, runtime);
            Assert.True(buffer.Reader.TryRead(out var row));
            Assert.Equal(entry.Summary, row.Message);
            Assert.DoesNotContain("fake-secret", row.Data);
            using var json = JsonDocument.Parse(row.Data);
            var fields = json.RootElement.GetProperty("fields").EnumerateObject().ToArray();
            Assert.Equal(entry.NumericFields.Order(), fields.Select(field => field.Name).Order());
            Assert.All(fields, field => Assert.Equal(42L, field.Value.GetInt64()));
            buffer.Capture(pair.Category, level, state, new Exception("different-secret"), scope, runtime);
            Assert.False(buffer.Reader.TryRead(out _));
        }
    }

    [Fact]
    public void OptInBurstIsBoundedAndOnlyCommittedRowsNotifyAndCountInBadges()
    {
        var signal = new BadgeSignal();
        var repository = new ActivityRepository(Database(), signal);
        var runtime = new RuntimeLogLevel(clock);
        const string template = "Torznab HTTP {StatusCode} operation={Operation} host={Host} correlationId={CorrelationId}";
        var buffer = new DiagnosticLogBuffer(clock);
        using var provider = new ActivityDiagnosticLoggerProvider(buffer, runtime);
        var logger = provider.CreateLogger(Torznab);
        logger.LogWarning(template, 503, "fetch", "fake-secret", "fake-secret");
        Assert.False(buffer.Reader.TryRead(out _));
        Assert.Equal(0, signal.LogsRevision);

        runtime.Configure(new() { Events = new() { ["indexer.request.http_failed"] = true } });
        var stopwatch = Stopwatch.StartNew();
        for (var i = 0; i < 10_000; i++) logger.LogWarning(template, i, "fetch", "fake-secret", "fake-secret");
        var burst = stopwatch.Elapsed;
        Assert.Equal(9_980, buffer.Dropped);
        for (var second = 1; second <= 13; second++)
        {
            clock.Now = clock.Now.AddSeconds(1);
            for (var i = 0; i < 20; i++) logger.LogWarning(template, second * 20 + i, "fetch", "fake-secret", "fake-secret");
        }
        Assert.Equal(DiagnosticLogBuffer.Capacity, buffer.Reader.Count);
        Assert.Equal(0, signal.LogsRevision);
        Assert.Equal(0, repository.GetBadgeSummary(0, true, true, true).UnreadCount);
        var batch = new List<DiagnosticRecord>();
        while (batch.Count < 50 && buffer.Reader.TryRead(out var row)) batch.Add(row);
        stopwatch.Restart();
        repository.WriteDiagnostics(batch, clock.Now.ToUnixTimeSeconds());
        var write = stopwatch.Elapsed;
        Assert.Equal(1, signal.LogsRevision);
        var badge = repository.GetBadgeSummary(0, true, true, true);
        Assert.Equal(50, badge.UnreadCount);
        Assert.Equal("warn", badge.Tone);
        Console.WriteLine($"L6 synthetic: 10,000 candidates in {burst.TotalMilliseconds:F1} ms; 20 admitted/s, queue 256; 50 inserts in {write.TotalMilliseconds:F1} ms, 1 signal.");
    }

    [Fact]
    public void TemporaryLevelExpiresAcrossRestartWithoutExtendingOnGetAndPreservesPermanentChanges()
    {
        var db = Database(); var settings = new SettingsRepository(db); var levels = new RuntimeLogLevel(clock);
        var api = new LoggingSettingsController(settings, levels, clock);
        Assert.IsType<BadRequestObjectResult>(api.Start(new("Information", 15)));
        Assert.IsType<BadRequestObjectResult>(api.Start(new("Debug", 5)));
        api.Put(new() { MinimumLevel = "Error" }); api.Start(new("Trace", 15));
        var deadline = settings.GetLogging().DiagnosticExpiresAt;
        Assert.True(levels.IsEnabled(LogLevel.Trace, Torznab));
        Assert.False(levels.IsEnabled(LogLevel.Debug, "Feedarr.Api.Services.Unrelated"));
        Assert.False(levels.IsEnabled(LogLevel.Warning));
        clock.Now = clock.Now.AddMinutes(7); api.Get();
        Assert.Equal(deadline, settings.GetLogging().DiagnosticExpiresAt);
        var restarted = new RuntimeLogLevel(clock); restarted.Configure(new SettingsRepository(db).GetLogging());
        Assert.True(restarted.IsEnabled(LogLevel.Trace, Torznab));
        api.Put(JsonSerializer.Deserialize<LoggingSettingsController.LoggingUpdate>(
            """{"minimumLevel":"Warning","diagnosticLevel":"Trace","diagnosticExpiresAt":"2040-01-01T00:00:00Z"}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!);
        Assert.Equal(deadline, settings.GetLogging().DiagnosticExpiresAt);
        clock.Now = clock.Now.AddMinutes(9);
        restarted.Configure(settings.GetLogging());
        Assert.False(restarted.DiagnosticActive); Assert.False(restarted.IsEnabled(LogLevel.Debug, Torznab));
        Assert.True(restarted.IsEnabled(LogLevel.Warning, Torznab));
        api.Start(new("Debug", 30)); api.Stop();
        Assert.False(levels.DiagnosticActive); Assert.Equal("Warning", settings.GetLogging().MinimumLevel);
    }
    [Fact]
    public void ProviderUsesStrictTemplatesDoesNotFormatSecretsAndDeduplicates()
    {
        var buffer = new DiagnosticLogBuffer(clock); var levels = new RuntimeLogLevel(clock); levels.Configure(new LoggingSettings { MinimumLevel = "Trace" });
        using var provider = new ActivityDiagnosticLoggerProvider(buffer, levels);
        var logger = provider.CreateLogger(Torznab);
        var state = new KeyValuePair<string, object?>[] { new("{OriginalFormat}", "Torznab fetch host={Host} mode={Mode}"), new("Url", "https://user:password@test/?apikey=secret"), new("Mode", "query"), new("Authorization", "Bearer secret"), new("Title", "private title") };
        for (var i = 0; i < 2; i++) logger.Log(LogLevel.Debug, 0, state, new Exception("secret exception body"), (_, _) => throw new Exception("formatter must never run"));
        Assert.True(buffer.Reader.TryRead(out var row));
        Assert.DoesNotContain("secret", row.Data); Assert.DoesNotContain("private", row.Data); Assert.DoesNotContain("password", row.Data);
        Assert.Contains("Exception", row.Data); Assert.Contains("query", row.Data);
        Assert.False(buffer.Reader.TryRead(out _)); Assert.Equal(1, buffer.Dropped);
        logger.Log(LogLevel.Error, 0, new[] { new KeyValuePair<string, object?>("{OriginalFormat}", "unlisted template") }, null, (_, _) => "ignored");
        provider.CreateLogger("Feedarr.Api.Unlisted").LogInformation("Library sync completed");
        Assert.False(buffer.Reader.TryRead(out _));
        // Existing SQLite sync summaries must not acquire a second diagnostic row.
        provider.CreateLogger("Feedarr.Api.Services.Sync.SyncExecutor").LogInformation("Sync completed");
        Assert.False(buffer.Reader.TryRead(out _));
    }
    [Fact]
    public void QueueRateAndDedupMemoryAreBoundedAndProducersNeverWaitForSqlite()
    {
        var buffer = new DiagnosticLogBuffer(clock); var scope = new LoggerExternalScopeProvider();
        var stopwatch = Stopwatch.StartNew();
        for (var i = 0; i < 10000; i++) buffer.Capture(Torznab, LogLevel.Debug, State(i), null, scope);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3));
        var count = 0; while (buffer.Reader.TryRead(out _)) count++;
        Assert.Equal(20, count); Assert.Equal(9980, buffer.Dropped);
        for (var second = 0; second < 20; second++)
        {
            clock.Now = clock.Now.AddSeconds(1);
            for (var i = 0; i < 20; i++) buffer.Capture(Torznab, LogLevel.Debug, State(20000 + second * 20 + i), null, scope);
        }
        count = 0; while (buffer.Reader.TryRead(out _)) count++;
        Assert.Equal(DiagnosticLogBuffer.Capacity, count);
        clock.Now = clock.Now.AddSeconds(31);
        buffer.Capture(Torznab, LogLevel.Debug, State(), null, scope);
        Assert.True(buffer.Reader.TryRead(out _));
    }
    [Fact]
    public void RetentionIsBoundedIndependentAndDiagnosticRowsUseExistingSearchAndFilters()
    {
        var db = Database(); var activity = new ActivityRepository(db, new BadgeSignal());
        var now = clock.Now.ToUnixTimeSeconds();
        using (var c = db.Open())
        using (var tx = c.BeginTransaction())
        {
            for (var i = 0; i < 10100; i++) c.Execute("INSERT INTO activity_log(level,event_type,message,created_at_ts) VALUES('debug','diagnostic','old',@ts)", new { ts = now - 8 * 86400 }, tx);
            c.Execute("INSERT INTO activity_log(level,event_type,message,created_at_ts) VALUES('info','sync','history',1),('info','provider','durable',1),('error','SYNC','legacy history',1)", transaction: tx);
            tx.Commit();
        }
        activity.WriteDiagnostics([], now);
        using (var c = db.Open()) Assert.Equal(9850, c.ExecuteScalar<int>("SELECT count(*) FROM activity_log WHERE event_type='diagnostic'"));
        for (var i = 0; i < 42; i++) activity.WriteDiagnostics([], now);
        var rows = Enumerable.Range(0, 50).Select(i => new DiagnosticRecord("debug", "safe matching", "{\"family\":\"matching\"}", now)).ToArray();
        for (var i = 0; i < 201; i++) activity.WriteDiagnostics(rows, now);
        using (var c = db.Open())
        {
            Assert.Equal(10000, c.ExecuteScalar<int>("SELECT count(*) FROM activity_log WHERE event_type='diagnostic'"));
            Assert.Equal(3, c.ExecuteScalar<int>("SELECT count(*) FROM activity_log WHERE event_type<>'diagnostic'"));
        }
        Assert.Equal(2, activity.List(scope: "history").Count());
        var page = JsonSerializer.SerializeToElement(activity.ListLogsPage(1, 15, "diagnostic", "debug", "matching"));
        Assert.Equal(10000, page.GetProperty("total").GetInt32());
        activity.WriteDiagnostics([], now + 8 * 86400);
        using (var c = db.Open()) Assert.Equal(9750, c.ExecuteScalar<int>("SELECT count(*) FROM activity_log WHERE event_type='diagnostic'"));
    }
    [Fact]
    public async Task WorkerSurvivesSqliteErrorsWithoutBlockingCapture()
    {
        var db = Database(); var activity = new ActivityRepository(db, new BadgeSignal());
        var buffer = new DiagnosticLogBuffer(clock); var scopes = new LoggerExternalScopeProvider();
        using var c = db.Open(); c.Execute("DROP TABLE activity_log");
        buffer.Capture(Torznab, LogLevel.Debug, State(), null, scopes);
        using var worker = new DiagnosticLogWorker(buffer, activity, clock);
        await worker.StartAsync(CancellationToken.None);
        await Task.Delay(100);
        Assert.Equal(1, buffer.Dropped);
        Assert.False(worker.ExecuteTask!.IsFaulted);
        await worker.StopAsync(CancellationToken.None);
    }
    [Fact]
    public async Task LockedSqliteCannotBlockProducerAndPersistenceHasShortTimeout()
    {
        var db = Database(); db.EnsureWalMode(); var activity = new ActivityRepository(db, new BadgeSignal());
        using var locked = db.Open(); using var tx = locked.BeginTransaction();
        locked.Execute("INSERT INTO activity_log(level,event_type,message,created_at_ts) VALUES('info','sync','locked history',1)", transaction: tx);
        var buffer = new DiagnosticLogBuffer(clock); var scopes = new LoggerExternalScopeProvider();
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 100; i++) buffer.Capture(Torznab, LogLevel.Debug, State(i), null, scopes);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1));
        var write = Task.Run(() => Record.Exception(() => activity.WriteDiagnostics([new("debug", "safe", "{}", clock.Now.ToUnixTimeSeconds())], clock.Now.ToUnixTimeSeconds())));
        var completed = await Task.WhenAny(write, Task.Delay(4000));
        Assert.Same(write, completed); Assert.IsType<Microsoft.Data.Sqlite.SqliteException>(await write);
        tx.Rollback();
    }
    [Fact]
    public void PersistenceSuppressionAndOversizedStateCannotRecurseOrGrowTheQueue()
    {
        var buffer = new DiagnosticLogBuffer(clock); var scopes = new LoggerExternalScopeProvider();
        using (DiagnosticLogBuffer.Suppress()) buffer.Capture(Torznab, LogLevel.Debug, State(), null, scopes);
        Assert.False(buffer.Reader.TryRead(out _));
        var oversized = Enumerable.Range(0, 100).Select(i => new KeyValuePair<string, object?>("key" + i, new string('x', 10000))).ToArray();
        buffer.Capture(Torznab, LogLevel.Debug, oversized, null, scopes);
        Assert.False(buffer.Reader.TryRead(out _));
        buffer.Capture(Torznab, LogLevel.Debug, State(), null, scopes);
        Assert.True(buffer.Reader.TryRead(out var row)); Assert.True(row.Data.Length <= 4096); Assert.True(row.Message.Length <= 256);
    }
    [Fact]
    public void RealLoggerFactoryAppliesTemporaryOverrideOnlyToCatalogCategories()
    {
        var levels = new RuntimeLogLevel(clock); levels.Configure(new LoggingSettings { MinimumLevel = "Error", DiagnosticLevel = "Debug", DiagnosticExpiresAt = clock.Now.AddMinutes(15) });
        var buffer = new DiagnosticLogBuffer(clock);
        using var factory = LoggerFactory.Create(builder =>
        {
            builder.AddProvider(new ActivityDiagnosticLoggerProvider(buffer, levels));
            foreach (var category in DiagnosticEventCatalog.Categories) builder.AddFilter(category, level => levels.IsEnabled(level, category));
            builder.AddFilter("Feedarr", level => levels.IsEnabled(level));
            builder.AddFilter("Microsoft", LogLevel.Warning);
        });
        var logger = factory.CreateLogger(Torznab);
        logger.LogDebug("Torznab category {CategoryId} returned 0 items", 42);
        Assert.True(buffer.Reader.TryRead(out _));
        Assert.False(factory.CreateLogger("Feedarr.Api.Unrelated").IsEnabled(LogLevel.Debug));
        clock.Now = clock.Now.AddMinutes(16);
        logger.LogDebug("Torznab category {CategoryId} returned 0 items", 43);
        Assert.False(buffer.Reader.TryRead(out _));
        var activity = new ActivityRepository(Database(), new BadgeSignal(), levels);
        activity.Add(null, "info", "sync", "history remains");
        Assert.Single(activity.List(scope: "history"));
    }
    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
}
