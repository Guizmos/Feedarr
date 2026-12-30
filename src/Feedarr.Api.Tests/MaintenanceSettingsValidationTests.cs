using System.Text.Json;
using Dapper;
using Feedarr.Api.Controllers;
using Feedarr.Api.Data;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models.Settings;
using Feedarr.Api.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Feedarr.Api.Tests;

public sealed class MaintenanceSettingsValidationTests
{
    [Fact]
    public void PutMaintenance_ValidPayload_PersistsAndReturnsNormalizedSettings()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(new AppOptions { SyncSourcesMaxConcurrency = 4 });
        controller.Request.Headers["X-Feedarr-Confirm-Maintenance"] = "ENABLE_AUTOMATIC_HISTORY_MAINTENANCE";

        var result = controller.PutMaintenance(new MaintenanceSettings
        {
            AutomaticHistoryPurgeEnabled = true,
            AutomaticDerivedStoreEvictionEnabled = true,
            MaintenanceAdvancedOptionsEnabled = true,
            SyncSourcesMaxConcurrency = 3,
            PosterWorkers = 2,
            ProviderRateLimitMode = "manual",
            ProviderConcurrencyManual = new ProviderConcurrencyManualSettings
            {
                Tmdb = 3,
                Igdb = 2,
                Fanart = 2,
                Tvmaze = 2,
                Others = 2,
            },
            SyncRunTimeoutMinutes = 18,
        });

        var ok = Assert.IsType<OkObjectResult>(result);
        var payload = SerializeToElement(ok.Value);
        Assert.True(GetPropertyInsensitive(payload, "automaticHistoryPurgeEnabled").GetBoolean());
        Assert.True(GetPropertyInsensitive(payload, "automaticDerivedStoreEvictionEnabled").GetBoolean());
        Assert.True(GetPropertyInsensitive(payload, "maintenanceAdvancedOptionsEnabled").GetBoolean());
        Assert.Equal(3, GetPropertyInsensitive(payload, "syncSourcesMaxConcurrency").GetInt32());
        Assert.Equal(2, GetPropertyInsensitive(payload, "posterWorkers").GetInt32());
        Assert.Equal("manual", GetPropertyInsensitive(payload, "providerRateLimitMode").GetString());
        Assert.Equal(18, GetPropertyInsensitive(payload, "syncRunTimeoutMinutes").GetInt32());

        var get = Assert.IsType<OkObjectResult>(controller.GetMaintenance());
        var persisted = SerializeToElement(get.Value);
        Assert.True(GetPropertyInsensitive(persisted, "automaticHistoryPurgeEnabled").GetBoolean());
        Assert.True(GetPropertyInsensitive(persisted, "automaticDerivedStoreEvictionEnabled").GetBoolean());
        Assert.True(GetPropertyInsensitive(persisted, "maintenanceAdvancedOptionsEnabled").GetBoolean());
        Assert.Equal(3, GetPropertyInsensitive(persisted, "syncSourcesMaxConcurrency").GetInt32());
        Assert.Equal(2, GetPropertyInsensitive(persisted, "posterWorkers").GetInt32());
        Assert.Equal(2, GetPropertyInsensitive(GetPropertyInsensitive(persisted, "providerConcurrencyManual"), "igdb").GetInt32());
    }

    [Fact]
    public void PutMaintenance_InvalidValues_ReturnsValidationProblemDetails()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController();

        var result = controller.PutMaintenance(new MaintenanceSettings
        {
            SyncSourcesMaxConcurrency = 0,
            PosterWorkers = 3,
            ProviderRateLimitMode = "burst",
            ProviderConcurrencyManual = new ProviderConcurrencyManualSettings
            {
                Tmdb = 4,
                Igdb = 0,
                Fanart = 3,
                Tvmaze = 0,
                Others = 3,
            },
            SyncRunTimeoutMinutes = 2,
        });

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        var details = Assert.IsType<ValidationProblemDetails>(bad.Value);

        Assert.Contains("syncSourcesMaxConcurrency", details.Errors.Keys);
        Assert.Contains("posterWorkers", details.Errors.Keys);
        Assert.Contains("providerRateLimitMode", details.Errors.Keys);
        Assert.Contains("providerConcurrencyManual.tmdb", details.Errors.Keys);
        Assert.Contains("providerConcurrencyManual.igdb", details.Errors.Keys);
        Assert.Contains("syncRunTimeoutMinutes", details.Errors.Keys);
    }

    [Fact]
    public void GetMaintenance_UsesAppDefaultWhenNoPersistedValueExists()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(new AppOptions { SyncSourcesMaxConcurrency = 4 });

        var ok = Assert.IsType<OkObjectResult>(controller.GetMaintenance());
        var payload = SerializeToElement(ok.Value);

        Assert.Equal(90, GetPropertyInsensitive(payload, "technicalLogRetentionDays").GetInt32());
        Assert.Equal(30, GetPropertyInsensitive(payload, "historicalEntityRetentionDays").GetInt32());
        Assert.Equal(30, GetPropertyInsensitive(payload, "orphanPosterRetentionDays").GetInt32());
        Assert.False(GetPropertyInsensitive(payload, "automaticHistoryPurgeEnabled").GetBoolean());
        Assert.False(GetPropertyInsensitive(payload, "automaticDerivedStoreEvictionEnabled").GetBoolean());
        Assert.Equal(4, GetPropertyInsensitive(payload, "syncSourcesMaxConcurrency").GetInt32());
        Assert.Equal(1, GetPropertyInsensitive(payload, "posterWorkers").GetInt32());
        Assert.Equal("auto", GetPropertyInsensitive(payload, "providerRateLimitMode").GetString());
        Assert.Empty(GetPropertyInsensitive(payload, "configuredProviders").EnumerateArray());
    }

    [Theory]
    [InlineData(0, 30, "historicalEntityRetentionDays")]
    [InlineData(366, 30, "historicalEntityRetentionDays")]
    [InlineData(30, 0, "orphanPosterRetentionDays")]
    [InlineData(30, 366, "orphanPosterRetentionDays")]
    public void PutMaintenance_RejectsOutOfRangeHistoryRetention(int entities, int posters, string field)
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController();
        var bad = Assert.IsType<BadRequestObjectResult>(controller.PutMaintenance(new MaintenanceSettings
        {
            HistoricalEntityRetentionDays = entities,
            OrphanPosterRetentionDays = posters
        }));
        Assert.Contains(field, Assert.IsType<ValidationProblemDetails>(bad.Value).Errors.Keys);
        Assert.Equal(30, fixture.Settings.GetMaintenance(new()).HistoricalEntityRetentionDays);
        Assert.Equal(30, fixture.Settings.GetMaintenance(new()).OrphanPosterRetentionDays);
    }

    [Fact]
    public void MaintenanceRetentionDefaultsForLegacyPayloadAndPersistsIndependentlyOfOptIns()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController();
        using (var conn = fixture.Db.Open())
            conn.Execute("""
                INSERT INTO app_settings(key,value_json,updated_at_ts)
                VALUES('maintenance','{"syncSourcesMaxConcurrency":3}',1);
                """);
        var settings = fixture.Settings.GetMaintenance(new());
        Assert.Equal(30, settings.HistoricalEntityRetentionDays);
        Assert.Equal(30, settings.OrphanPosterRetentionDays);

        settings.HistoricalEntityRetentionDays = 1;
        settings.OrphanPosterRetentionDays = 365;
        var saved = Assert.IsType<MaintenanceSettingsResponse>(Assert.IsType<OkObjectResult>(controller.PutMaintenance(settings)).Value);
        Assert.Equal(1, saved.HistoricalEntityRetentionDays);
        Assert.Equal(365, saved.OrphanPosterRetentionDays);
        settings = fixture.Settings.GetMaintenance(new());
        Assert.Equal(1, settings.HistoricalEntityRetentionDays);
        Assert.Equal(365, settings.OrphanPosterRetentionDays);
        Assert.Equal(3, settings.SyncSourcesMaxConcurrency);
        Assert.False(settings.AutomaticHistoryPurgeEnabled);
        Assert.False(settings.AutomaticDerivedStoreEvictionEnabled);
    }

    [Fact]
    public void GetMaintenance_IncludesConfiguredProvidersFromLegacyExternalSettings()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController();

        fixture.Settings.SaveExternalPartial(new ExternalSettings
        {
            TmdbApiKey = "tmdb-key",
            IgdbClientId = "igdb-id",
            IgdbClientSecret = "igdb-secret",
            FanartEnabled = false,
            TvmazeEnabled = false,
        });

        var ok = Assert.IsType<OkObjectResult>(controller.GetMaintenance());
        var payload = SerializeToElement(ok.Value);
        var providers = GetPropertyInsensitive(payload, "configuredProviders")
            .EnumerateArray()
            .Select(item => item.GetString() ?? string.Empty)
            .ToArray();

        Assert.Equal(["igdb", "tmdb"], providers);
    }

    [Fact]
    public void PutMaintenance_StaleActivationWithoutConfirmationFailsClosed()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController();
        var requested = new MaintenanceSettings { AutomaticHistoryPurgeEnabled = true, AutomaticDerivedStoreEvictionEnabled = true };
        Assert.IsType<BadRequestObjectResult>(controller.PutMaintenance(requested));
        Assert.False(fixture.Settings.GetMaintenance(new()).AutomaticHistoryPurgeEnabled);
        controller.Request.Headers["X-Feedarr-Confirm-Maintenance"] = "ENABLE_AUTOMATIC_HISTORY_MAINTENANCE";
        Assert.IsType<OkObjectResult>(controller.PutMaintenance(requested));
        controller.Request.Headers.Remove("X-Feedarr-Confirm-Maintenance");
        // Simulate restore resetting opt-ins while a browser still holds old true values.
        fixture.Settings.SaveMaintenance(new());
        Assert.IsType<BadRequestObjectResult>(controller.PutMaintenance(requested));
        Assert.False(fixture.Settings.GetMaintenance(new()).AutomaticHistoryPurgeEnabled);
    }

    [Fact]
    public void ReleaseExpiration_RequiresItsOwnConfirmationAndValidDays()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController();
        fixture.Settings.SaveMaintenance(new() { AutomaticHistoryPurgeEnabled = true });
        Assert.False(fixture.Settings.GetMaintenance(new()).AutomaticReleaseExpirationEnabled);
        Assert.Equal(30, fixture.Settings.GetMaintenance(new()).ReleaseRetentionDays);

        var requested = new MaintenanceSettings { AutomaticHistoryPurgeEnabled = true,
            AutomaticReleaseExpirationEnabled = true, ReleaseRetentionDays = 45 };
        controller.Request.Headers["X-Feedarr-Confirm-Maintenance"] = "ENABLE_AUTOMATIC_HISTORY_MAINTENANCE";
        Assert.IsType<BadRequestObjectResult>(controller.PutMaintenance(requested));
        controller.Request.Headers["X-Feedarr-Confirm-Release-Expiration"] = "ENABLE_RELEASE_EXPIRATION";
        foreach (var invalid in new[] { -1, 0, 366 })
        {
            requested.ReleaseRetentionDays = invalid;
            var bad = Assert.IsType<BadRequestObjectResult>(controller.PutMaintenance(requested));
            Assert.Contains("releaseRetentionDays", Assert.IsType<ValidationProblemDetails>(bad.Value).Errors.Keys);
        }
        Assert.False(fixture.Settings.GetMaintenance(new()).AutomaticReleaseExpirationEnabled);
        requested.ReleaseRetentionDays = 45;
        var response = Assert.IsType<MaintenanceSettingsResponse>(Assert.IsType<OkObjectResult>(controller.PutMaintenance(requested)).Value);
        Assert.True(response.AutomaticReleaseExpirationEnabled);
        Assert.Equal(45, response.ReleaseRetentionDays);
        Assert.Equal(45, fixture.Settings.GetMaintenance(new()).ReleaseRetentionDays);
    }

    private static JsonElement SerializeToElement(object? value)
    {
        var json = JsonSerializer.Serialize(value);
        return JsonSerializer.Deserialize<JsonElement>(json);
    }

    private static JsonElement GetPropertyInsensitive(JsonElement element, string propertyName)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                return property.Value;
        }

        throw new KeyNotFoundException(propertyName);
    }

    private sealed class ControllerFixture : IDisposable
    {
        private readonly IMemoryCache _cache = new MemoryCache(new MemoryCacheOptions());
        private readonly IConfiguration _configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>())
            .Build();
        private readonly TestWorkspace _workspace = new();

        public ControllerFixture()
        {
            Db = CreateDb(_workspace);
            new MigrationsRunner(Db, NullLogger<MigrationsRunner>.Instance).Run();
            Settings = new SettingsRepository(Db);
        }

        public Db Db { get; }
        public SettingsRepository Settings { get; }

        public SettingsController CreateController(AppOptions? options = null)
        {
            var controller = new SettingsController(
                Settings,
                OptionsFactory.Create(options ?? new AppOptions()),
                null!,
                null!,
                null!,
                null!,
                _cache,
                _configuration,
                NullLogger<SettingsController>.Instance);

            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            };
            controller.HttpContext.Request.Host = new HostString("localhost");
            controller.HttpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
            return controller;
        }

        public void Dispose()
        {
            _cache.Dispose();
            _workspace.Dispose();
        }
    }

    private static Db CreateDb(TestWorkspace workspace)
    {
        var options = OptionsFactory.Create(new AppOptions
        {
            DataDir = workspace.DataDir,
            DbFileName = "feedarr.db"
        });
        return new Db(options);
    }

    private sealed class TestWorkspace : IDisposable
    {
        public TestWorkspace()
        {
            RootDir = Path.Combine(Path.GetTempPath(), "feedarr-tests", Guid.NewGuid().ToString("N"));
            DataDir = Path.Combine(RootDir, "data");
            Directory.CreateDirectory(DataDir);
        }

        public string RootDir { get; }
        public string DataDir { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(RootDir))
                    Directory.Delete(RootDir, true);
            }
            catch
            {
            }
        }
    }
}
