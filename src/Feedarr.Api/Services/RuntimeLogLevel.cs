using Feedarr.Api.Models.Settings;

namespace Feedarr.Api.Services;

// Shared by Feedarr ILogger categories and persisted activity producers. No DB read per log.
public sealed class RuntimeLogLevel
{
    private readonly TimeProvider clock;
    private sealed record DiagnosticMode(string? Level, DateTimeOffset? ExpiresAt);
    private DiagnosticMode mode = new(null, null);
    public RuntimeLogLevel(TimeProvider? clock = null) => this.clock = clock ?? TimeProvider.System;
    private bool Active(DiagnosticMode value) => value.Level is "Debug" or "Trace" && value.ExpiresAt > clock.GetUtcNow();
    public bool DiagnosticActive => Active(Volatile.Read(ref mode));
    public int RemainingSeconds
    {
        get { var value = Volatile.Read(ref mode); return Active(value) ? Math.Max(0, (int)Math.Ceiling((value.ExpiresAt!.Value - clock.GetUtcNow()).TotalSeconds)) : 0; }
    }
    public void Configure(LoggingSettings value)
    {
        Apply(value.MinimumLevel);
        Volatile.Write(ref mode, new(value.DiagnosticLevel, value.DiagnosticExpiresAt));
    }
    public bool IsEnabled(LogLevel level, string category)
    {
        var value = Volatile.Read(ref mode);
        var threshold = Volatile.Read(ref minimum);
        if (Active(value) && Diagnostics.DiagnosticEventCatalog.Categories.Contains(category)) threshold = Math.Min((int)Parse(value.Level), threshold);
        return level != LogLevel.None && (int)level >= threshold;
    }
    private int minimum = (int)LogLevel.Information;
    public string MinimumLevel => ((LogLevel)Volatile.Read(ref minimum)).ToString();
    public bool IsEnabled(LogLevel level) => level != LogLevel.None && (int)level >= Volatile.Read(ref minimum);
    public void Apply(string level) => Volatile.Write(ref minimum, (int)Parse(level));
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
