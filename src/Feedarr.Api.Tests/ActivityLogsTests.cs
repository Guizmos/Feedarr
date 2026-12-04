using System.Text.Json;
using Dapper;
using Feedarr.Api.Controllers;
using Feedarr.Api.Data;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models.Settings;
using Feedarr.Api.Options;
using Feedarr.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Feedarr.Api.Tests;

public sealed class ActivityLogsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "feedarr-logs-tests-" + Guid.NewGuid().ToString("N"));
    private readonly Db db;
    private readonly RuntimeLogLevel levels = new();
    private readonly ActivityRepository activity;
    public ActivityLogsTests()
    {
        db = new(OptionsFactory.Create(new AppOptions { DataDir = root }));
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        activity = new(db, new BadgeSignal(), levels);
    }
    private JsonElement Page(int page = 1, int size = 15, string? type = null, string? level = null, string? query = null)
        => JsonSerializer.SerializeToElement(activity.ListLogsPage(page, size, type, level, query));

    [Fact]
    public void IdCursorKeepsSameSecondEventsAndUsesUnfilteredPageWatermark()
    {
        using var conn = db.Open();
        void Insert(string level, string type, long ts) => conn.Execute(
            "INSERT INTO activity_log(level,event_type,message,created_at_ts) VALUES(@level,@type,'test',@ts)",
            new { level, type, ts });

        Insert("error", "source", 99);
        Insert("warning", "source", 100);
        Insert("error", "sync", 100);
        var page = Page(type: "poster_fetch", query: "no display matches");
        Assert.Equal(0, page.GetProperty("total").GetInt32());
        var through = page.GetProperty("activityThroughId").GetInt64();
        var generation = page.GetProperty("activityGeneration").GetString();
        Assert.Equal(3, through);

        Insert("error", "source", 100);
        var migration = activity.GetBadgeSummary(100, false, true, true, sinceId: 0);
        Assert.Equal(generation, migration.Generation);
        Assert.Equal(1, migration.ThroughId);
        Assert.Equal(2, migration.UnreadCount);
        var next = activity.GetBadgeSummary(0, false, true, true, sinceId: through, generation: generation);
        Assert.Equal(1, next.UnreadCount);
        Assert.Equal("error", next.Tone);
        Assert.Equal(4, next.LatestId);
    }

    [Fact]
    public void IdCursorSurvivesPurgeAndRebasesAfterDatabaseReplacementOrSequenceRewind()
    {
        using var conn = db.Open();
        void Insert() => conn.Execute(
            "INSERT INTO activity_log(level,event_type,message,created_at_ts) VALUES('error','source','test',100)");
        Insert();
        var original = activity.GetBadgeSummary(0, false, true, true, sinceId: 0);
        activity.PurgeLogs();
        var afterPurge = activity.GetBadgeSummary(0, false, true, true, sinceId: original.LatestId, generation: original.Generation);
        Assert.Equal(original.Generation, afterPurge.Generation);
        Assert.Equal(original.LatestId, afterPurge.ThroughId);
        Assert.Equal(0, afterPurge.LatestId);
        Assert.Equal(0, afterPurge.UnreadCount);

        Insert();
        var afterInsert = activity.GetBadgeSummary(0, false, true, true, sinceId: original.LatestId, generation: original.Generation);
        Assert.Equal(1, afterInsert.UnreadCount);
        Assert.True(afterInsert.LatestId > original.LatestId);

        conn.Execute("UPDATE activity_log_generation SET generation = lower(hex(randomblob(16)))");
        var replaced = activity.GetBadgeSummary(0, false, true, true, sinceId: original.LatestId, generation: original.Generation);
        Assert.NotEqual(original.Generation, replaced.Generation);
        Assert.Equal(afterInsert.LatestId, replaced.ThroughId);
        Assert.Equal(0, replaced.UnreadCount);

        activity.PurgeLogs();
        conn.Execute("UPDATE sqlite_sequence SET seq = 0 WHERE name = 'activity_log'");
        Insert();
        var rewind = activity.GetBadgeSummary(0, false, true, true, sinceId: replaced.ThroughId, generation: replaced.Generation);
        Assert.Equal(1, rewind.ThroughId);
        Assert.Equal(0, rewind.UnreadCount);
        Insert();
        var resumed = activity.GetBadgeSummary(0, false, true, true, sinceId: rewind.ThroughId, generation: rewind.Generation);
        Assert.Equal(1, resumed.UnreadCount);
    }

    [Fact]
    public void PaginationIsStableScopedAndClampsAfterPurge()
    {
        using (var c = db.Open())
        {
            for (var i = 1; i <= 35; i++) c.Execute("INSERT INTO activity_log(level,event_type,message,created_at_ts) VALUES('info','poster_fetch',@message,100)", new { message = "row " + i });
            c.Execute("INSERT INTO activity_log(level,event_type,message,created_at_ts) VALUES('error','SYNC','history',200)");
        }
        var first = Page(); var second = Page(2); var last = Page(int.MaxValue);
        Assert.Equal(35, first.GetProperty("total").GetInt32());
        Assert.Equal(15, first.GetProperty("items").GetArrayLength());
        var ids = first.GetProperty("items").EnumerateArray().Concat(second.GetProperty("items").EnumerateArray()).Concat(last.GetProperty("items").EnumerateArray()).Select(x => x.GetProperty("id").GetInt64()).ToArray();
        Assert.Equal(35, ids.Distinct().Count()); Assert.Equal(ids.OrderDescending(), ids);
        Assert.Equal(3, last.GetProperty("page").GetInt32());
        Assert.Equal(200, Page(1, 999).GetProperty("pageSize").GetInt32());
        activity.PurgeLogs();
        Assert.Equal(1, Page(99).GetProperty("page").GetInt32());
        Assert.Equal(0, Page().GetProperty("total").GetInt32());
        Assert.Single(activity.List(scope: "history"));
    }

    [Fact]
    public void SearchAndLevelAliasesPreserveLegacyJsonAndLiteralWildcards()
    {
        activity.Add(12, "WARNING", "provider", "literal %_\\ match", "not JSON");
        activity.Add(13, "warn", "source", "other", "{\"correlationId\":\"corr-42\"}");
        activity.Add(null, "info", "maintenance", "unrelated");
        var result = Page(type: "provider", level: "warning", query: "%_\\");
        Assert.Equal(1, result.GetProperty("total").GetInt32());
        Assert.Equal("not JSON", result.GetProperty("items")[0].GetProperty("dataJson").GetString());
        Assert.Equal(2, Page(level: "warn").GetProperty("total").GetInt32());
        Assert.Equal(1, Page(query: "corr-42").GetProperty("total").GetInt32());
        Assert.Equal(0, Page(query: "%' OR 1=1 --").GetProperty("total").GetInt32());
    }

    [Fact]
    public void MinimumLevelIsValidatedPersistedAndAppliedWithoutFilteringSyncHistory()
    {
        var settings = new SettingsRepository(db); var controller = new LoggingSettingsController(settings, levels);
        Assert.IsType<BadRequestObjectResult>(controller.Put(new() { MinimumLevel = "None" }));
        Assert.Equal("Information", settings.GetLogging().MinimumLevel);
        Assert.IsType<OkObjectResult>(controller.Put(new() { MinimumLevel = "Error" }));
        activity.Add(null, "info", "poster_fetch", "filtered");
        activity.Add(null, "error", "poster_fetch", "retained");
        activity.Add(1, "info", "sync", "history preserved");
        Assert.Equal(1, Page().GetProperty("total").GetInt32());
        Assert.Single(activity.List(scope: "history"));
        var restarted = new RuntimeLogLevel(); restarted.Configure(new SettingsRepository(db).GetLogging());
        Assert.False(restarted.IsEnabled(LogLevel.Warning)); Assert.True(restarted.IsEnabled(LogLevel.Error));
        Assert.IsType<OkObjectResult>(controller.Put(new() { MinimumLevel = "Trace" }));
        activity.Add(null, "debug", "provider", "debug enabled");
        activity.Add(null, "trace", "provider", "trace enabled");
        Assert.Equal(3, Page().GetProperty("total").GetInt32());
    }

    [Fact]
    public void FeedarrLoggerFilterChangesLiveWhileFrameworkFilterRemainsRestrictive()
    {
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(new NullProvider())
            .AddFilter("Microsoft", LogLevel.Warning).AddFilter("Feedarr", level => levels.IsEnabled(level)));
        var app = factory.CreateLogger("Feedarr.Api.Provider"); var framework = factory.CreateLogger("Microsoft.AspNetCore");
        Assert.False(app.IsEnabled(LogLevel.Debug));
        levels.Configure(new LoggingSettings { MinimumLevel = "Debug" }); Assert.True(app.IsEnabled(LogLevel.Debug)); Assert.False(app.IsEnabled(LogLevel.Trace));
        Assert.False(framework.IsEnabled(LogLevel.Information));
        levels.Configure(new LoggingSettings { MinimumLevel = "Error" }); Assert.False(app.IsEnabled(LogLevel.Warning)); Assert.True(app.IsEnabled(LogLevel.Error));
    }
    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
    private sealed class EnabledLogger : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) { }
    }
    private sealed class NullProvider : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new EnabledLogger();
        public void Dispose() { }
    }
}
