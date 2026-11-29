namespace Feedarr.Api.Models.Settings;

public sealed class LoggingSettings
{
    public static readonly string[] Levels = ["Error", "Warning", "Information", "Debug", "Trace"];
    public string? DiagnosticLevel { get; set; }
    public DateTimeOffset? DiagnosticExpiresAt { get; set; }
    public string MinimumLevel { get; set; } = "Information";
}
