using System.Text.Json;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Titles;

internal sealed record AdaptiveCapture(EnrichmentRead Read, JsonElement? Response);
internal sealed record AdaptiveReplayInput(ExactReplayInput Input, int RequestsUsed, AdaptiveCapture[] Captures,
    MovieHistoryObservation[]? Histories = null, ExactPremiereEvidence[]? Premieres = null);

internal static class AdaptiveComparison
{
    internal static async Task<object> EvaluateAsync(AdaptiveReplayInput replay, CancellationToken ct)
    {
        var input = replay.Input;
        var captures = replay.Captures.ToDictionary(item => item.Read, item => item.Response);
        var execution = await AdaptiveEnrichmentExecutor.ExecuteAsync(new TitleInterpretation(input.Raw),
            input.Context, input.Candidates, input.Complete, replay.RequestsUsed, captures, null, ct,
            premieres: replay.Premieres ?? input.Premieres, movieHistories: replay.Histories, priorAttempts: input.EnrichmentState?.Attempts,
            policy: input.Policy, routing: input.Routing).ConfigureAwait(false);
        return new { input.Id, Baseline = ExactComparison.Evaluate(input), Execution = execution };
    }
}
