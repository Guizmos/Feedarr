using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models.Settings;
using Feedarr.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Feedarr.Api.Controllers;

[ApiController]
[Route("api/settings/logging")]
public sealed class LoggingSettingsController(SettingsRepository settings, RuntimeLogLevel levels, TimeProvider? clock = null, Feedarr.Api.Services.Diagnostics.DiagnosticLogBuffer? buffer = null) : ControllerBase
{
    private static readonly object gate = new();
    private object Status(LoggingSettings value) => new { value.MinimumLevel, value.DiagnosticLevel, value.DiagnosticExpiresAt, diagnosticActive = levels.DiagnosticActive, remainingSeconds = levels.RemainingSeconds, diagnosticDropped = buffer?.Dropped ?? 0 };
    [HttpGet]
    public IActionResult Get() { lock (gate) return Ok(Status(settings.GetLogging())); }
    [HttpPut]
    public IActionResult Put([FromBody] LoggingSettings value)
    {
        if (!RuntimeLogLevel.IsConfigurable(value.MinimumLevel))
            return BadRequest(new { error = "invalid_minimum_log_level", allowed = LoggingSettings.Levels });
        lock (gate)
        {
            var current = settings.GetLogging();
            current.MinimumLevel = value.MinimumLevel;
            settings.SaveLogging(current); levels.Configure(current);
            return Ok(current);
        }
    }
    public sealed record DiagnosticRequest(string Level, int DurationMinutes);
    [HttpPost("diagnostic")]
    public IActionResult Start([FromBody] DiagnosticRequest request)
    {
        if (request.Level is not ("Debug" or "Trace") || request.DurationMinutes is not (15 or 30 or 60)) return BadRequest(new { error = "invalid_diagnostic_mode" });
        lock (gate)
        {
            var value = settings.GetLogging(); value.DiagnosticLevel = request.Level;
            value.DiagnosticExpiresAt = (clock ?? TimeProvider.System).GetUtcNow().AddMinutes(request.DurationMinutes);
            settings.SaveLogging(value); levels.Configure(value); return Ok(Status(value));
        }
    }
    [HttpDelete("diagnostic")]
    public IActionResult Stop()
    {
        lock (gate)
        {
            var value = settings.GetLogging(); value.DiagnosticLevel = null; value.DiagnosticExpiresAt = null;
            settings.SaveLogging(value); levels.Configure(value); return Ok(Status(value));
        }
    }
}
