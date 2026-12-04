namespace Feedarr.Api.Models.Settings;

public sealed class LoggingSettings
{
    public const string DefaultMinimumLevel = "Information";
    public static readonly string[] Levels = ["Error", "Warning", "Information", "Debug", "Trace"];
    public string? DiagnosticLevel { get; set; }
    public DateTimeOffset? DiagnosticExpiresAt { get; set; }
    public string MinimumLevel { get; set; } = DefaultMinimumLevel;
    public bool IncludesOptInEvents { get; set; }
    public long Version { get; set; }
    public Dictionary<string, bool> Families { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, bool> Events { get; set; } = new(StringComparer.Ordinal);
}
