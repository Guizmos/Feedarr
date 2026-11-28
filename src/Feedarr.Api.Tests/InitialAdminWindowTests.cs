using System.Text.Json;
using Dapper;
using Feedarr.Api.Controllers;
using Feedarr.Api.Data;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models.Settings;
using Feedarr.Api.Options;
using Feedarr.Api.Services.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Feedarr.Api.Tests;

public sealed class InitialAdminWindowTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "feedarr-window-" + Guid.NewGuid().ToString("N"));
    private readonly Clock clock = new();
    private readonly MemoryCache cache = new(new MemoryCacheOptions());
    private readonly IConfiguration config = new ConfigurationBuilder().Build();
    private readonly Db db;
    private readonly SettingsRepository settings;
    private InitialAdminWindow window;
    private static readonly AuthController.CreateAdminRequest Credentials = new("admin", "Window-Password42!", "Window-Password42!");

    public InitialAdminWindowTests()
    {
        db = new(OptionsFactory.Create(new AppOptions { DataDir = directory }));
        new MigrationsRunner(db, NullLogger<MigrationsRunner>.Instance).Run();
        settings = new(db);
        window = new(clock, clock.GetTimestamp());
    }

    private AuthController Controller()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new("feedarr.test");
        context.Request.Headers.Origin = "https://feedarr.test";
        return new(settings, new WebSessionService(db, clock, settings, config),
            new AuthThrottleService(OptionsFactory.Create(new BasicAuthThrottleOptions()), clock), window)
            { ControllerContext = new() { HttpContext = context } };
    }

    private JsonElement State() => JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(Controller().Session()).Value);

    [Fact]
    public void RefreshAndRequestsNeverExtendDeadline_ExactExpiryRejectsCreation()
    {
        Assert.Equal(300, State().GetProperty("initializationRemainingSeconds").GetInt32());
        clock.Advance(299);
        for (var i = 0; i < 5; i++) Assert.Equal(1, State().GetProperty("initializationRemainingSeconds").GetInt32());
        clock.Advance(1);
        var denied = Assert.IsType<ObjectResult>(Controller().CreateAdmin(Credentials, config, cache));
        Assert.Equal(403, denied.StatusCode);
        Assert.Equal("initialization_expired", Assert.IsType<ProblemDetails>(denied.Value).Title);
        Assert.True(settings.RequiresInitialAdministrator());
        Assert.Equal(0, State().GetProperty("initializationRemainingSeconds").GetInt32());
        clock.Advance(600);
        Assert.Equal(0, State().GetProperty("initializationRemainingSeconds").GetInt32());
    }

    [Fact]
    public void RestartOpensNewWindow_ExistingAdministratorRemainsClosedAfterExpiryAndRestart()
    {
        clock.Advance(300);
        Assert.False(window.IsOpen);
        window = new(clock, clock.GetTimestamp());
        Assert.IsType<OkObjectResult>(Controller().CreateAdmin(Credentials, config, cache));
        clock.Advance(301);
        window = new(clock, clock.GetTimestamp());
        Assert.False(State().GetProperty("initialAdminRequired").GetBoolean());
        Assert.Equal(0, State().GetProperty("initializationRemainingSeconds").GetInt32());
        Assert.Equal(409, Assert.IsType<ObjectResult>(Controller().CreateAdmin(Credentials, config, cache)).StatusCode);
    }

    [Fact]
    public void DeadlineIsCheckedInsideCreationTransaction()
    {
        var (hash, salt) = CredentialValidator.HashPassword(Credentials.Password!);
        Assert.False(settings.TryCreateInitialAdministrator(new SecuritySettings
        { Username = "admin", PasswordHash = hash, PasswordSalt = salt }, () => { clock.Advance(300); return window.IsOpen; }));
        Assert.True(settings.RequiresInitialAdministrator());
        using var connection = db.Open();
        Assert.Equal(0, connection.ExecuteScalar<int>("SELECT count(*) FROM app_settings WHERE key='security'"));
    }

    public void Dispose()
    {
        cache.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(directory, true);
    }

    private sealed class Clock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(ticks);
        public void Advance(int seconds) => ticks += TimeSpan.FromSeconds(seconds).Ticks;
    }
}
