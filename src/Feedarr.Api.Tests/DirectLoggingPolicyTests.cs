using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Dapper;
using Feedarr.Api.Controllers;
using Feedarr.Api.Data;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models.Settings;
using Feedarr.Api.Options;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Categories;
using Feedarr.Api.Services.Diagnostics;
using Feedarr.Api.Services.Titles;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Feedarr.Api.Tests;

public sealed class DirectLoggingPolicyTests : IDisposable
{
    private const string Created = "sources.indexer.created";
    private const string Failed = "sources.categories.fetch_failed";
    private const string Sources = "sources-indexers";
    private readonly string directory = Path.Combine(Path.GetTempPath(), "feedarr-direct-logging-" + Guid.NewGuid().ToString("N"));

    private Db Database()
    {
        var db = new Db(OptionsFactory.Create(new AppOptions { DataDir = directory }));
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        return db;
    }

    [Fact]
    public void DirectCallSitesMatchTheCatalogCoverage()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "src", "Feedarr.Api")))
            root = root.Parent;
        Assert.NotNull(root);
        var source = Path.Combine(root.FullName, "src", "Feedarr.Api");
        string[] producers =
        [
            "Controllers/ArrAppsController.cs",
            "Controllers/ArrController.cs",
            "Controllers/MaintenanceController.HistoryRetention.cs",
            "Controllers/MaintenanceController.cs",
            "Controllers/PostersController.cs",
            "Controllers/SourcesController.cs",
            "Services/Posters/PosterFetchService.cs"
        ];
        var sites = producers.Order(StringComparer.Ordinal)
            .SelectMany(file =>
            {
                var code = File.ReadAllText(Path.Combine(source, file));
                Assert.DoesNotContain("_activity.Add(", code);
                Assert.DoesNotContain("LogActivity(", code);
                return Regex.Matches(code, """\.BeginEvent\("([^"]+)"\s*,""")
                    .Select(match => (File: file, Id: match.Groups[1].Value));
            }).ToArray();

        Assert.Equal(55, sites.Length);
        var directIds = DiagnosticEventCatalog.ReadCatalog()
            .Where(item => item.CollectableInLogs && !item.Required && !item.TemporaryDiagnostic)
            .Select(item => item.Id).Order(StringComparer.Ordinal);
        Assert.Equal(directIds, sites.Select(site => site.Id).Distinct().Order(StringComparer.Ordinal));
        var siteMap = string.Join('\n', sites.Select(site => $"{site.File}:{site.Id}"));
        Assert.Equal("C69C4A6323961FF0F2232CB515354329EFFB5B8F0559AA97469172A937A126BD",
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(siteMap))));
    }

    [Fact]
    public void AppliesFamilyAndIndividualChangesHotWithoutRewritingLegacyLogsOrTheirBadges()
    {
        var db = Database();
        var signal = new BadgeSignal();
        var runtime = new RuntimeLogLevel();
        var activity = new ActivityRepository(db, signal, runtime);
        var controller = new LoggingSettingsController(new SettingsRepository(db), runtime);
        using var conn = db.Open();
        conn.Execute("""
            INSERT INTO activity_log(level,event_type,message,data_json,created_at_ts)
            VALUES ('info','source','ancien','{"legacy":true}',1);
            """);
        activity.BeginEvent(Created, LogLevel.Information, "source")?.Write(null, "créé", """{"existingField":"preserved"}""");
        Assert.Equal(2, activity.GetBadgeSummary(0, true, true, true).UnreadCount);
        Assert.Equal(1, signal.LogsRevision);

        var changes = new LoggingSettingsController.LoggingUpdate { Version = 0, Families = new() { [Sources] = false } };
        Assert.IsType<OkObjectResult>(controller.Put(changes));
        var formatted = 0;
        string Format()
        {
            formatted++;
            return "interpolation et données";
        }
        activity.BeginEvent(Created, LogLevel.Information, "source")?.Write(null, Format(), Format());
        activity.BeginEvent(Failed, LogLevel.Error, "source")?.Write(null, Format());
        Assert.Equal(0, formatted);
        Assert.Equal(1, signal.LogsRevision);
        Assert.Equal(2, activity.GetBadgeSummary(0, true, true, true).UnreadCount);

        Assert.IsType<OkObjectResult>(controller.Put(new() { Version = 1, Events = new() { [Failed] = true } }));
        activity.BeginEvent(Failed, LogLevel.Error, "source")?.Write(null, Format());
        Assert.Equal(1, formatted);
        Assert.Equal(2, signal.LogsRevision);
        var badge = activity.GetBadgeSummary(0, true, true, true);
        Assert.Equal(3, badge.UnreadCount);
        Assert.Equal("error", badge.Tone);
        Assert.Equal("""{"legacy":true}""", conn.ExecuteScalar<string>("SELECT data_json FROM activity_log WHERE message='ancien'"));
        Assert.Equal("""{"existingField":"preserved"}""", conn.ExecuteScalar<string>("SELECT data_json FROM activity_log WHERE message='créé'"));

        Assert.IsType<OkObjectResult>(controller.Put(new() { Version = 2, Events = new() { [Failed] = false }, Families = [] }));
        Assert.Null(activity.BeginEvent(Failed, LogLevel.Error, "source"));
        Assert.NotNull(activity.BeginEvent(Created, LogLevel.Information, "source"));
        Assert.Equal(2, signal.LogsRevision);
    }

    [Fact]
    public void DirectAdmissionKeepsThePermanentThresholdAndPreservesHistoryAndAudits()
    {
        var db = Database();
        var signal = new BadgeSignal();
        var runtime = new RuntimeLogLevel();
        var activity = new ActivityRepository(db, signal, runtime);
        runtime.Configure(new LoggingSettings
        {
            MinimumLevel = "Error",
            DiagnosticLevel = "Trace",
            DiagnosticExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15),
            Families = new() { ["maintenance-storage"] = false },
            Events = new() { [Created] = true }
        });

        Assert.Null(activity.BeginEvent(Created, LogLevel.Information, "source"));
        Assert.Null(activity.BeginEvent("maintenance.entities.reclaimed", LogLevel.Information, "history_cleanup"));
        Assert.Null(activity.BeginEvent("indexer.request.http_failed", LogLevel.Warning, "source"));
        Assert.Null(activity.BeginEvent("arr.library.application_failed", LogLevel.Error, "arr"));
        Assert.Null(activity.BeginEvent(Failed, LogLevel.Error, "sync"));
        activity.AddTechnicalSync(1, "info", "historique conservé");

        var releases = new ReleaseRepository(db, new TitleParser(), new UnifiedCategoryResolver(), badgeSignal: signal);
        Assert.True(releases.DeleteHistoryPosterIfUnreferenced("fixture.jpg", () => Assert.Equal(0, signal.LogsRevision), audit: true));
        Assert.Single(activity.List(scope: "history"));
        Assert.Single(activity.List(scope: "logs"));
        Assert.Equal(1, signal.LogsRevision);
        Assert.Equal(1, activity.GetBadgeSummary(0, true, true, true).UnreadCount);
    }

    [Fact]
    public void FailedOrIgnoredInsertDoesNotBreakTheCallerOrNotifyBadges()
    {
        var db = Database();
        var signal = new BadgeSignal();
        var logger = new RecordingLogger<ActivityRepository>();
        var runtime = new RuntimeLogLevel();
        var activity = new ActivityRepository(db, signal, runtime, logger);
        using var conn = db.Open();
        conn.Execute("""
            CREATE TRIGGER reject_test_logs BEFORE INSERT ON activity_log
            BEGIN SELECT RAISE(ABORT, 'fixture-secret'); END;
            """);

        runtime.Configure(new LoggingSettings { Events = new() { [Failed] = false } });
        activity.BeginEvent(Failed, LogLevel.Error, "source")?.Write(null, "refusé");
        Assert.Empty(logger.Entries);
        Assert.Equal(0, signal.LogsRevision);

        runtime.Configure(new LoggingSettings());
        activity.BeginEvent(Failed, LogLevel.Error, "source")?.Write(null, "tentative");
        Assert.Single(logger.Entries);
        Assert.Equal(0, signal.LogsRevision);
        Assert.Empty(activity.List(scope: "logs"));

        conn.Execute("""
            DROP TRIGGER reject_test_logs;
            CREATE TRIGGER ignore_test_logs BEFORE INSERT ON activity_log
            BEGIN SELECT RAISE(IGNORE); END;
            """);
        activity.BeginEvent(Failed, LogLevel.Error, "source")?.Write(null, "ignoré");
        Assert.Empty(activity.List(scope: "logs"));
        Assert.Equal(0, signal.LogsRevision);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
