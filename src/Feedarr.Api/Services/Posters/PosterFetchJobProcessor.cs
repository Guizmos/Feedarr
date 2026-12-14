using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models;
using Feedarr.Api.Options;
using Feedarr.Api.Services.Categories;
using Microsoft.Extensions.Options;

namespace Feedarr.Api.Services.Posters;

public interface IPosterFetchJobProcessor
{
    Task<PosterFetchProcessResult> ProcessJobAsync(PosterFetchJob job, int workerId, CancellationToken stoppingToken);
}

public sealed class PosterFetchJobProcessor : IPosterFetchJobProcessor
{
    private readonly ILogger<PosterFetchJobProcessor> _log;
    private readonly IPosterFetchQueue _queue;
    private readonly PosterFetchService _posters;
    private readonly ReleaseRepository _releases;
    private readonly RetroFetchLogService _retroLogs;
    private readonly PosterFetchOptions _opt;
    private readonly TimeProvider _clock;

    public PosterFetchJobProcessor(
        ILogger<PosterFetchJobProcessor> log,
        IPosterFetchQueue queue,
        PosterFetchService posters,
        ReleaseRepository releases,
        RetroFetchLogService retroLogs,
        IOptions<PosterFetchOptions> opt,
        TimeProvider? clock = null)
    {
        _log = log;
        _queue = queue;
        _posters = posters;
        _releases = releases;
        _retroLogs = retroLogs;
        _opt = opt.Value;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<PosterFetchProcessResult> ProcessJobAsync(PosterFetchJob job, int workerId, CancellationToken stoppingToken)
    {
        if (stoppingToken.IsCancellationRequested) return new PosterFetchProcessResult(false);
        using var diagnostic = MatchingAttemptDiagnostics.Begin(job.ItemId);
        var budget = TimeSpan.FromSeconds(Math.Max(1, _opt.MaxItemDurationSeconds));
        var started = _clock.GetTimestamp();
        using var budgetCts = new CancellationTokenSource(budget, _clock);
        using var jobCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, budgetCts.Token);
        var jobToken = jobCts.Token;

        // A ready continuation can run before the deadline timer's callback.
        bool BudgetExpired() => budgetCts.IsCancellationRequested || _clock.GetElapsedTime(started) >= budget;

        _log.LogDebug(
            "Poster worker {WorkerId} job start {ItemId} year={Year} category={Category} force={Force} attempt={Attempt}",
            workerId,
            job.ItemId,
            job.Year,
            job.Category,
            job.ForceRefresh,
            job.AttemptCount + 1);

        var release = _releases.GetForPoster(job.ItemId);
        if (release is null)
        {
            _log.LogInformation("Poster worker {WorkerId} job skipped (release missing) {ItemId}", workerId, job.ItemId);
            return new PosterFetchProcessResult(true);
        }

        var maxAttempts = Math.Max(1, _opt.MaxAttempts);
        var requestTimeout = TimeSpan.FromSeconds(Math.Max(1, _opt.RequestTimeoutSeconds));

        if (stoppingToken.IsCancellationRequested) return new PosterFetchProcessResult(false);
        if (BudgetExpired()) return TimeBudgetExceeded(job, workerId);

        if (!job.ForceRefresh && ShouldSkipByTtl(release))
        {
            _log.LogInformation("Poster worker {WorkerId} job skipped by TTL {ItemId}", workerId, job.ItemId);
            return new PosterFetchProcessResult(true);
        }

        var attempt = job.AttemptCount;
        while (attempt < maxAttempts)
        {
            if (stoppingToken.IsCancellationRequested) return new PosterFetchProcessResult(false);
            if (BudgetExpired()) return TimeBudgetExceeded(job, workerId);
            using var attemptDiagnostic = MatchingAttemptDiagnostics.Begin(job.ItemId);
            attempt++;
            string? lastFailureOverride = null;
            var failureStatus = 0;
            LogLevel? failureLevel = null;

            try
            {
                // Each attempt keeps its own cap, but all stages/retries share the
                // job deadline. Never detach work with WaitAsync on an uncancelled task.
                using var attemptCts = new CancellationTokenSource(requestTimeout, _clock);
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(jobToken, attemptCts.Token);

                var res = await _posters.FetchPosterAsync(
                    job.ItemId,
                    linkedCts.Token,
                    logSingle: false,
                    skipIfExists: !job.ForceRefresh).ConfigureAwait(false);
                if (!res.PublicationCommitted)
                {
                    stoppingToken.ThrowIfCancellationRequested();
                    if (BudgetExpired()) return TimeBudgetExceeded(job, workerId);
                    linkedCts.Token.ThrowIfCancellationRequested();
                }

                if (res.Ok)
                {
                    _log.LogInformation(
                        "Poster worker {WorkerId} job success {ItemId} status={Status}",
                        workerId,
                        job.ItemId,
                        res.StatusCode);
                    return new PosterFetchProcessResult(true);
                }

                failureStatus = res.StatusCode;
                failureLevel = res.FailureLogLevel;
                if (!res.Retryable || !ShouldRetry(res.StatusCode))
                {
                    _log.Log(failureLevel ?? ResultLevel(failureStatus),
                        "Poster worker {WorkerId} job ended without a poster {ItemId} status={Status}",
                        workerId, job.ItemId, failureStatus);
                    LogRetroFailure(job, lastFailureOverride);
                    return new PosterFetchProcessResult(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _log.LogDebug("Poster worker {WorkerId} job cancelled {ItemId}", workerId, job.ItemId);
                return new PosterFetchProcessResult(false);
            }
            catch (OperationCanceledException) when (BudgetExpired())
            {
                return TimeBudgetExceeded(job, workerId);
            }
            catch (OperationCanceledException)
            {
                failureStatus = 408;
                _log.LogDebug("Poster worker {WorkerId} job attempt timed out {ItemId} attempt={Attempt}", workerId, job.ItemId, attempt);
                PosterAudit.UpdateAttemptFailure(_releases, job.ItemId, null, null, null, null, "timeout");
                lastFailureOverride = "timeout";
            }
            catch (Exception ex)
            {
                _log.LogDebug("Poster worker {WorkerId} job attempt failed {ItemId} attempt={Attempt} exceptionType={ExceptionType}", workerId, job.ItemId, attempt, ex.GetType().Name);
                var error = $"exception: {ex.GetType().Name}";
                if (error.Length > 200)
                    error = error[..200];
                PosterAudit.UpdateAttemptFailure(_releases, job.ItemId, null, null, null, null, error);
                lastFailureOverride = error;
            }

            if (stoppingToken.IsCancellationRequested) return new PosterFetchProcessResult(false);
            if (BudgetExpired()) return TimeBudgetExceeded(job, workerId);

            if (attempt >= maxAttempts)
            {
                _log.Log(failureLevel ?? ResultLevel(failureStatus),
                    "Poster worker {WorkerId} job exhausted attempts {ItemId} status={Status}",
                    workerId, job.ItemId, failureStatus);
                LogRetroFailure(job, lastFailureOverride);
                return new PosterFetchProcessResult(false);
            }

            var delay = GetBackoffDelay(attempt);
            _log.LogDebug(
                "Poster worker {WorkerId} job retrying {ItemId} attempt={NextAttempt} delayMs={DelayMs}",
                workerId,
                job.ItemId,
                attempt + 1,
                delay.TotalMilliseconds);

            _queue.RecordRetry();
            try
            {
                await Task.Delay(delay, _clock, jobToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _log.LogDebug("Poster worker {WorkerId} job cancelled during retry delay {ItemId}", workerId, job.ItemId);
                return new PosterFetchProcessResult(false);
            }
            catch (OperationCanceledException)
            {
                return TimeBudgetExceeded(job, workerId);
            }
        }

        return new PosterFetchProcessResult(false);
    }

    private PosterFetchProcessResult TimeBudgetExceeded(PosterFetchJob job, int workerId)
    {
        _log.LogWarning("Poster worker {WorkerId} job time budget exceeded {ItemId}", workerId, job.ItemId);
        PosterAudit.UpdateAttemptFailure(_releases, job.ItemId, null, null, null, null, "time budget exceeded");
        LogRetroFailure(job, "time budget exceeded");
        return new PosterFetchProcessResult(false);
    }

    private void LogRetroFailure(PosterFetchJob job, string? reasonOverride)
    {
        if (string.IsNullOrWhiteSpace(job.RetroLogFile)) return;

        var release = _releases.GetForPoster(job.ItemId);
        if (release is null) return;

        var category = release.CategoryName;
        if (string.IsNullOrWhiteSpace(category))
            category = release.UnifiedCategory;
        if (string.IsNullOrWhiteSpace(category))
            category = "unknown";

        var mediaType = release.MediaType;
        if (string.IsNullOrWhiteSpace(mediaType))
        {
            var unifiedValue = release.UnifiedCategory;
            UnifiedCategoryMappings.TryParse(unifiedValue, out var unifiedCategory);
            mediaType = UnifiedCategoryMappings.ToMediaType(unifiedCategory);
        }
        if (string.IsNullOrWhiteSpace(mediaType))
            mediaType = "unknown";

        var diagnostic = MatchingAttemptDiagnostics.Current;
        var provider = diagnostic?.Providers ?? "not_recorded";
        var reason = reasonOverride ?? (diagnostic?.Reason == "stale" ? "v3:publication:stale" : release.PosterLastError);
        if (string.IsNullOrWhiteSpace(reason))
            reason = "unknown";

        var query = job.Title;
        if (job.Year.HasValue)
            query = $"{query} ({job.Year.Value})";

        _retroLogs.AppendFailure(job.RetroLogFile!, new RetroFetchLogEntry(
            category,
            mediaType,
            provider,
            query,
            reason,
            ReleaseId: job.ItemId,
            AttemptedAtUtc: diagnostic?.StartedAtUtc ?? DateTimeOffset.UtcNow,
            Strategy: diagnostic?.Strategy,
            Coverage: diagnostic?.Coverage,
            Stage: diagnostic?.Stage,
            Ranking: diagnostic?.Ranking));
    }

    private bool ShouldSkipByTtl(ReleaseForPoster release)
    {
        var posterFile = release.PosterFile;
        if (string.IsNullOrWhiteSpace(posterFile)) return false;

        if (release.PosterLastAttemptTs is null) return false;

        var lastAttemptTs = release.PosterLastAttemptTs.Value;
        var lastAttemptAt = DateTimeOffset.FromUnixTimeSeconds(lastAttemptTs);
        var refreshTtl = TimeSpan.FromDays(Math.Max(1, _opt.RefreshTtlDays));
        var threshold = DateTimeOffset.UtcNow - refreshTtl;
        if (lastAttemptAt >= threshold) return false;

        var posterPath = Path.Combine(_posters.PostersDirPath, posterFile);
        return System.IO.File.Exists(posterPath);
    }

    private static LogLevel ResultLevel(int statusCode) => statusCode switch
    {
        404 or 409 or 422 => LogLevel.Information, // Missing release, protected identity or matching abstention.
        408 or 429 or 502 or 503 or 504 => LogLevel.Warning,
        _ => LogLevel.Error
    };

    private static bool ShouldRetry(int statusCode)
    {
        if (statusCode >= 500) return true;
        if (statusCode == 408 || statusCode == 429 || statusCode == 0) return true;
        return false;
    }

    private TimeSpan GetBackoffDelay(int attempt)
    {
        var delays = _opt.RetryDelaysSeconds;
        if (delays is null || delays.Length == 0)
            delays = [2, 5, 15];
        var index = Math.Clamp(attempt - 1, 0, delays.Length - 1);
        var baseSeconds = Math.Max(1, delays[index]);
        var jitterMs = Random.Shared.Next(200, 800);
        return TimeSpan.FromSeconds(baseSeconds) + TimeSpan.FromMilliseconds(jitterMs);
    }
}
