namespace Feedarr.Api.Options;

public sealed class UpdatesOptions
{
    public bool Enabled { get; set; } = true;
    public string RepoOwner { get; set; } = "Guizmos";
    public string RepoName { get; set; } = "Feedarr";
    public int CheckIntervalHours { get; set; } = 1;
    public int TimeoutSeconds { get; set; } = 10;
    public string GitHubApiBaseUrl { get; set; } = "https://api.github.com";
    public string? GitHubToken { get; set; }
}
