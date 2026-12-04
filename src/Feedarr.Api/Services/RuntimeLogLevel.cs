using Feedarr.Api.Models.Settings;
using Feedarr.Api.Services.Diagnostics;

namespace Feedarr.Api.Services;

public sealed class RuntimeLogLevel(TimeProvider? clock = null)
{
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private LoggingCollectionPolicy policy = new(new LoggingSettings());

    internal LoggingCollectionPolicy Snapshot => Volatile.Read(ref policy);
    internal DateTimeOffset UtcNow => clock.GetUtcNow();
    public bool DiagnosticActive => Snapshot.IsDiagnosticActive(UtcNow);
    public int RemainingSeconds => Snapshot.RemainingSeconds(UtcNow);

    public void Configure(LoggingSettings value)
        => Volatile.Write(ref policy, new LoggingCollectionPolicy(value));

    // The global ILogger filters still govern console output, independent of collection preferences.
    public bool IsEnabled(LogLevel level, string category)
    {
        var current = Snapshot;
        var threshold = current.ExpiresAt.HasValue && DiagnosticEventCatalog.ConsoleDiagnosticCategories.Contains(category) &&
                        current.IsDiagnosticActive(UtcNow) ? current.DiagnosticMinimum : current.Minimum;
        return level != LogLevel.None && level >= threshold;
    }

    internal bool IsEnabledForProjection(LogLevel level)
    {
        var current = Snapshot;
        return level != LogLevel.None && level >=
            (current.ExpiresAt.HasValue && current.IsDiagnosticActive(UtcNow) ? current.DiagnosticMinimum : current.Minimum);
    }

    public string MinimumLevel => Snapshot.Minimum.ToString();
    public bool IsEnabled(LogLevel level) => level != LogLevel.None && level >= Snapshot.Minimum;

    public bool ShouldCollect(string eventId, LogLevel level)
    {
        var current = Snapshot;
        return current.ShouldCollect(eventId, level, current.ExpiresAt.HasValue && current.IsDiagnosticActive(UtcNow));
    }

    internal bool ShouldCollectDirect(string eventId, LogLevel level) => Snapshot.ShouldCollectDirect(eventId, level);

    internal DiagnosticEventCatalog.Entry? FindProjection(string category, string template, LogLevel level)
    {
        var current = Snapshot;
        return current.FindProjection(category, template, level, current.ExpiresAt.HasValue && current.IsDiagnosticActive(UtcNow));
    }

    public static LogLevel Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "trace" => LogLevel.Trace, "debug" => LogLevel.Debug,
        "information" or "info" => LogLevel.Information,
        "warning" or "warn" => LogLevel.Warning,
        "error" => LogLevel.Error, "critical" or "fatal" => LogLevel.Critical,
        _ => LogLevel.Information
    };

    public static bool IsConfigurable(string? value) => LoggingSettings.Levels.Contains(value, StringComparer.Ordinal);
}
