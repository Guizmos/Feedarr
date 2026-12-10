using System.Text.Json;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Tmdb;
using Feedarr.Api.Services.TvMaze;

internal sealed record CaptureHit(ProviderSearchCandidate Hit, bool HasPoster, string? Released = null,
    long? FirstReleaseUnix = null, int? TvdbId = null);
internal sealed record CaptureBatch(string Provider, string RequestKey, List<CaptureHit> Hits, int PageSize);
internal sealed record HistoricalProviderDecision(string Decision, SearchIdentity? SelectedIdentity,
    double? Confidence, IReadOnlyList<string> Reasons, JsonElement? Assessments = null);
internal sealed record CaptureReplayInput(string Id, UnifiedCategory Category, string HistoricalTitle,
    int? HistoricalYear, int? HistoricalSeason, int? HistoricalEpisode, bool Protected, bool Manual,
    IReadOnlyList<SearchCandidate> Queries, IReadOnlyList<CaptureBatch> HistoricalBatches,
    IReadOnlyList<CaptureBatch> V2Batches, JsonElement Parsed, JsonElement ExistingObservation);

internal static class CaptureComparison
{
    internal static object Evaluate(CaptureReplayInput input, JsonSerializerOptions options)
    {
        var media = input.Category == UnifiedCategory.JeuWindows ? SearchMediaType.Game :
            input.Category is UnifiedCategory.Serie or UnifiedCategory.Emission ? SearchMediaType.Series : SearchMediaType.Movie;
        var historical = new HistoricalProviderDecision("NotEvaluable", null, null, ["historical_engine_unavailable"]);
        int? Number(string name) => input.Parsed.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
        var context = new CandidateRankingContext(input.Queries, input.Category, media, Season: Number("Season"), Episode: Number("Episode"));
        var hits = input.V2Batches.SelectMany(b => b.Hits).Select(h => h.Hit)
            .DistinctBy(h => JsonSerializer.Serialize(h, options)).ToArray();
        var sufficient = hits.Length <= new CandidateRankingPolicy().MaximumResults;
        var modern = sufficient ? SearchCandidateRanker.Rank(context, hits) : null;
        // Diagnostic ranking is separate from the active guard. Existing IDs are
        // never injected as truth/hints, and no persisted identity can be replaced.
        var active = input.Protected || input.Manual ? SearchCandidateRanker.Rank(
            context with { IsLocked = input.Protected, HasManualCorrection = input.Manual }, Array.Empty<ProviderSearchCandidate>()) : modern;
        return new { input.Id, ProtectedDiagnosticOnly = input.Protected || input.Manual,
            Sufficient = sufficient, Historical = historical, V2 = modern, ActiveGuard = active,
            LimitReason = sufficient ? null : "ranking-input-limit-exceeded",
            HistoricalQueries = input.HistoricalBatches.Count, V2Queries = input.V2Batches.Count,
            HistoricalStage = "historical_engine_unavailable" };
    }

}
