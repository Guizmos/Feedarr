namespace Feedarr.Api.Dtos.Updates;

public sealed class UpdateCheckDto
{
    public string? Error { get; set; }
    public bool Enabled { get; set; }
    public string CurrentVersion { get; set; } = "";
    public bool IsUpdateAvailable { get; set; }
    public int CheckIntervalHours { get; set; }
    public string Channel { get; set; } = "stable";
    public string? LatestVersion { get; set; }
    public string? UpdateId { get; set; }
    public DateTimeOffset? LatestPublishedAt { get; set; }
    public DateTimeOffset? CheckedAt { get; set; }
    public string ChangelogChannel { get; set; } = "stable";
    public LatestReleaseDto? LatestRelease { get; set; }
    public IReadOnlyList<LatestReleaseDto> Releases { get; set; } = Array.Empty<LatestReleaseDto>();
}
