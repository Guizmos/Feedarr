namespace Feedarr.Api.Services.Titles;

public sealed class ParsedTitle
{
    internal ParsedTitle Copy() => (ParsedTitle)MemberwiseClone();

    public string TitleClean { get; set; } = "";
    internal string? AlternateTitle { get; set; }
    public string? Edition { get; set; }
    public string? EpisodeSubject { get; set; }
    // Only the existing broadcast-separator evidence participates in V2 query planning.
    internal string? BroadcastQuerySubject { get; set; }
    public int? BroadcastYear { get; set; }
    public int? Year { get; set; }
    public int? Season { get; set; }
    public int? Episode { get; set; }
    public string? AirDate { get; set; }
    public string? Resolution { get; set; }
    public string? Source { get; set; }
    public string? Codec { get; set; }
    public string? ReleaseGroup { get; set; }
    public string MediaType { get; set; } = "unknown";
}
