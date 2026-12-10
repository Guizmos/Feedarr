using Feedarr.Api.Models;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Services.Posters;

public sealed record PosterFetchRoutingContext(
    long ReleaseId, UnifiedCategory UnifiedCategory, bool TvmazeEnabled, bool ForceRefresh, long? SourceId)
{
    internal TitleInterpretation? TitleInterpretation { get; init; }
    internal string? VideoType { get; init; }
}
