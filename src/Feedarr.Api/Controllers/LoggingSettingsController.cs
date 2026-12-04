using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models.Settings;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Feedarr.Api.Controllers;

[ApiController]
[Route("api/settings/logging")]
public sealed class LoggingSettingsController(SettingsRepository settings, RuntimeLogLevel levels,
    TimeProvider? clock = null, DiagnosticLogBuffer? buffer = null) : ControllerBase
{
    // Serializes persistence and in-process publication for both level and diagnostic endpoints.
    private static readonly object gate = new();

    [HttpGet]
    public IActionResult Get([FromQuery] bool includePolicy = false)
    {
        lock (gate) return Ok(Status(settings.GetLogging(), includePolicy));
    }

    [HttpGet("catalog")]
    public IActionResult Catalog() => Ok(new
    {
        families = DiagnosticEventCatalog.ReadFamilies(),
        events = DiagnosticEventCatalog.ReadCatalog()
    });

    public sealed record LoggingUpdate
    {
        public string? MinimumLevel { get; init; }
        public long? Version { get; init; }
        public Dictionary<string, bool>? Families { get; init; }
        public Dictionary<string, bool>? Events { get; init; }
        public bool ResetToDefaults { get; init; }
    }

    [HttpPut]
    public IActionResult Put([FromBody] LoggingUpdate request)
    {
        if (request.MinimumLevel is not null && !RuntimeLogLevel.IsConfigurable(request.MinimumLevel))
            return BadRequest(new { error = "invalid_minimum_log_level", allowed = LoggingSettings.Levels });

        var hasOverrides = request.Families is not null || request.Events is not null;
        var editsPolicy = hasOverrides || request.ResetToDefaults;
        if (request.MinimumLevel is null && !editsPolicy)
            return BadRequest(new { error = "empty_logging_update" });
        if (request.Version is < 0)
            return BadRequest(new { error = "invalid_logging_version" });
        if (editsPolicy && request.Version is null)
            return BadRequest(new { error = "logging_version_required" });
        if (request.ResetToDefaults && (hasOverrides || request.MinimumLevel is not null))
            return BadRequest(new { error = "logging_reset_cannot_be_combined" });

        foreach (var id in request.Families?.Keys.AsEnumerable() ?? [])
        {
            if (!LoggingCollectionPolicy.ConfigurableFamilies.Contains(id))
                return BadRequest(new { error = "logging_family_not_configurable", id });
        }
        foreach (var id in request.Events?.Keys.AsEnumerable() ?? [])
        {
            if (!LoggingCollectionPolicy.Catalog.TryGetValue(id, out var item))
                return BadRequest(new { error = "unknown_logging_event", id });
            if (!LoggingCollectionPolicy.CanConfigure(item))
                return BadRequest(new { error = "logging_event_not_configurable", id, reason = LockReason(item) });
        }

        return Save(request.Version, current =>
        {
            if (request.ResetToDefaults)
            {
                current.MinimumLevel = LoggingSettings.DefaultMinimumLevel;
                current.Families.Clear();
                current.Events.Clear();
            }
            else
            {
                if (request.MinimumLevel is not null) current.MinimumLevel = request.MinimumLevel;
                if (request.Families is not null) current.Families = request.Families;
                if (request.Events is not null) current.Events = request.Events;
            }
        }, editsPolicy);
    }

    public sealed record DiagnosticRequest(string Level, int DurationMinutes);

    [HttpPost("diagnostic")]
    public IActionResult Start([FromBody] DiagnosticRequest request)
    {
        if (request.Level is not ("Debug" or "Trace") || request.DurationMinutes is not (15 or 30 or 60))
            return BadRequest(new { error = "invalid_diagnostic_mode" });

        return Save(null, value =>
        {
            value.DiagnosticLevel = request.Level;
            value.DiagnosticExpiresAt = (clock?.GetUtcNow() ?? levels.UtcNow).AddMinutes(request.DurationMinutes);
        });
    }

    [HttpDelete("diagnostic")]
    public IActionResult Stop() => Save(null, value =>
    {
        value.DiagnosticLevel = null;
        value.DiagnosticExpiresAt = null;
    });

    private IActionResult Save(long? version, Action<LoggingSettings> change, bool includePolicy = false)
    {
        lock (gate)
        {
            var result = settings.UpdateLogging(version, change);
            if (!result.Saved)
                return Conflict(new { error = "logging_version_conflict", version = result.Settings.Version });

            levels.Configure(result.Settings);
            return Ok(Status(result.Settings, includePolicy));
        }
    }

    private object Status(LoggingSettings value, bool includePolicy)
    {
        var policy = levels.Snapshot;
        var remaining = policy.RemainingSeconds(levels.UtcNow);
        return new
        {
            value.MinimumLevel,
            value.DiagnosticLevel,
            value.DiagnosticExpiresAt,
            value.Version,
            value.Families,
            value.Events,
            diagnosticActive = remaining > 0,
            remainingSeconds = remaining,
            diagnosticDropped = buffer?.Dropped ?? 0,
            policy = includePolicy ? DescribePolicy(policy, remaining > 0) : null
        };
    }

    private static object DescribePolicy(LoggingCollectionPolicy policy, bool active)
    {
        var events = policy.Events.OrderBy(item => item.Metadata.Id, StringComparer.Ordinal).ToArray();
        return new
        {
            policy.Version,
            events = events.Select(item => new
            {
                item.Metadata.Id,
                item.Metadata.Family,
                item.Enabled,
                effectiveLevels = item.Metadata.Levels.Where(level => LoggingCollectionPolicy.Includes(
                    active ? item.Temporary : item.Permanent, RuntimeLogLevel.Parse(level))).ToArray(),
                enforced = true,
                lockReason = LockReason(item.Metadata)
            }).ToArray(),
            families = DiagnosticEventCatalog.ReadFamilies().Select(family =>
            {
                var inFamily = events.Where(item => item.Metadata.Family == family.Id).ToArray();
                var collectable = inFamily.Count(item => item.Metadata.CollectableInLogs);
                var enabled = inFamily.Count(item => item.Enabled);
                return new
                {
                    family.Id,
                    total = inFamily.Length,
                    collectable,
                    enabled,
                    configurable = inFamily.Count(item => LoggingCollectionPolicy.CanConfigure(item.Metadata)),
                    locked = inFamily.Count(item => LockReason(item.Metadata) is not null),
                    state = enabled == 0 ? "disabled" : enabled == collectable ? "enabled" : "partial"
                };
            }).ToArray()
        };
    }

    private static string? LockReason(LoggingEventMetadata item)
        => item.DefaultActivation switch
        {
            "transactional-audit" => "transactional_audit",
            "history" => "history_independent",
            _ when item.Required => "protected_console",
            _ when !item.CollectableInLogs => "not_collectable",
            _ => null
        };
}
