using System.Net;
using System.Threading.Channels;
using Feedarr.Api.Models;
using Feedarr.Api.Options;
using Feedarr.Api.Services.Posters;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Feedarr.Api.Tests;

public sealed class PosterJobDeadlineTests
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task SlowStagesShareGlobalBudgetAndNextFastJobStillSucceeds()
    {
        var clock = new JobClock();
        var searchStarted = NewSignal();
        var finishSearch = NewSignal();
        var downloadStarted = NewSignal();
        var slow = true;
        var active = 0;
        var cancelled = 0;
        var responses = 0;
        var disposed = 0;
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit, completeTmdbMetadata: true, tmdbResponse: async (request, ct) =>
        {
            Interlocked.Increment(ref active);
            try
            {
                if (request.RequestUri!.Host == "image.tmdb.org")
                {
                    if (slow)
                    {
                        downloadStarted.SetResult();
                        await Task.Delay(Timeout.Infinite, ct);
                    }

                    Interlocked.Increment(ref responses);
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new TrackedImage(() => Interlocked.Increment(ref disposed)) };
                }

                if (slow)
                {
                    searchStarted.TrySetResult();
                    await finishSearch.Task.WaitAsync(ct);
                }
                return null;
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref cancelled);
                throw;
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        });
        var queue = new PosterFetchQueue(NullLogger<PosterFetchQueue>.Instance);
        var processor = Processor(rig, queue, clock, request: 10, total: 1, attempts: 1);
        var id = Release(rig);
        var job = Job(id);
        await queue.EnqueueAsync(job, default, TimeSpan.FromSeconds(1));
        await queue.DequeueAsync(default);
        var processing = processor.ProcessJobAsync(job, 1, default);
        var deadline = await clock.TakeTimerAsync();
        await searchStarted.Task.WaitAsync(Watchdog);
        clock.Advance(TimeSpan.FromMilliseconds(700));
        finishSearch.SetResult();
        await downloadStarted.Task.WaitAsync(Watchdog);
        Assert.Equal(1, Volatile.Read(ref active));
        clock.Fire(deadline);
        var result = await processing.WaitAsync(Watchdog);

        Assert.Null(queue.Complete(job, result));
        Assert.False(result.Succeeded);
        Assert.Equal(1, cancelled);
        Assert.Equal(0, active);
        var failed = rig.Repository.GetForPoster(id)!;
        Assert.Equal("time budget exceeded", failed.PosterLastError);
        Assert.Equal(1, queue.GetSnapshot().JobsFailed);
        Assert.Equal(0, queue.GetSnapshot().InFlightCount);
        var attemptedAt = failed.PosterLastAttemptTs!.Value;
        Assert.DoesNotContain(id, await rig.Repository.GetReleaseIdsMissingPosterActionableAsync(10, attemptedAt));
        Assert.Contains(id, await rig.Repository.GetReleaseIdsMissingPosterActionableAsync(10, attemptedAt + 16 * 60));

        slow = false;
        var next = Job(Release(rig));
        await queue.EnqueueAsync(next, default, TimeSpan.FromSeconds(1));
        await queue.DequeueAsync(default);
        var fast = await processor.ProcessJobAsync(next, 1, default).WaitAsync(Watchdog);
        Assert.True(fast.Succeeded);
        Assert.Null(queue.Complete(next, fast));
        Assert.Equal(1, queue.GetSnapshot().JobsSucceeded);
        Assert.Equal(0, active);
        Assert.True(responses > 0);
        Assert.Equal(responses, disposed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GlobalDeadlineAlsoInterruptsRetryBackoffWithoutStartingAnotherAttempt(bool deadlineCallbackFirst)
    {
        var clock = new JobClock();
        var started = NewSignal();
        var calls = 0;
        var active = 0;
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit, completeTmdbMetadata: true, tmdbResponse: async (_, ct) =>
        {
            Interlocked.Increment(ref calls);
            Interlocked.Increment(ref active);
            started.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, ct); return null; }
            finally { Interlocked.Decrement(ref active); }
        });
        var queue = new PosterFetchQueue(NullLogger<PosterFetchQueue>.Instance);
        var processor = Processor(rig, queue, clock, request: 1, total: 2, attempts: 5);
        var id = Release(rig);
        using var stop = new CancellationTokenSource();
        var processing = processor.ProcessJobAsync(Job(id), 1, stop.Token);
        try
        {
            var deadline = await clock.TakeTimerAsync();
            var attempt = await clock.TakeTimerAsync();
            await started.Task.WaitAsync(Watchdog);
            clock.Fire(attempt);
            var backoff = await clock.TakeTimerAsync();
            Assert.Equal(0, Volatile.Read(ref active));
            Assert.Equal("timeout", rig.Repository.GetForPoster(id)!.PosterLastError);
            Assert.True(backoff.DueAt > deadline.DueAt);

            // Model a delayed deadline callback as well as normal timer ordering.
            clock.Fire(deadlineCallbackFirst ? deadline : backoff);
            var result = await processing.WaitAsync(Watchdog);
            Assert.False(result.Succeeded);
            Assert.Equal(1, calls);
            Assert.Equal(0, active);
            Assert.Equal("time budget exceeded", rig.Repository.GetForPoster(id)!.PosterLastError);
            Assert.Equal(1, queue.GetSnapshot().JobsRetried);
        }
        finally
        {
            stop.Cancel();
            await processing.WaitAsync(Watchdog);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationOrDeadlinePreservesValidPosterAndStopsOutstandingRequest(bool serviceCancellation)
    {
        var slow = false;
        var active = 0;
        var clock = new JobClock();
        var started = NewSignal();
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit, completeTmdbMetadata: true, tmdbResponse: async (_, ct) =>
        {
            Interlocked.Increment(ref active);
            try
            {
                if (slow)
                {
                    started.TrySetResult();
                    await Task.Delay(Timeout.Infinite, ct);
                }
                return null;
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        });
        var id = Release(rig);
        var initial = await rig.FetchAsync(id);
        Assert.True(initial.Ok, System.Text.Json.JsonSerializer.Serialize(initial.Body));
        var before = rig.GetReleaseForPoster(id)!;
        var file = Path.Combine(rig.Posters.PostersDirPath, before.PosterFile!);
        var bytes = await File.ReadAllBytesAsync(file);
        slow = true;
        var logger = new RecordingLogger<PosterFetchJobProcessor>();
        var processor = Processor(rig, new PosterFetchQueue(NullLogger<PosterFetchQueue>.Instance), clock, 10, 1, 3, logger);
        using var stop = new CancellationTokenSource();
        // Established identities no longer trigger network work. Cancel a pending job
        // while checking that the existing poster and metadata remain intact.
        var pending = rig.IngestRelease("Pending.Movie.1999.1080p.BluRay.x264-GRP", UnifiedCategory.Film);
        var task = processor.ProcessJobAsync(Job(pending), 1, stop.Token);
        var deadline = await clock.TakeTimerAsync();
        await started.Task.WaitAsync(Watchdog);
        if (serviceCancellation)
            stop.Cancel();
        else
            clock.Fire(deadline);
        Assert.False((await task.WaitAsync(Watchdog)).Succeeded);
        Assert.Equal(0, active);
        Assert.Equal(before.PosterFile, rig.GetReleaseForPoster(id)!.PosterFile);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(file));
        Assert.Equal(before.ExtOverview, rig.GetReleaseForPoster(id)!.ExtOverview);
        Assert.Empty(Directory.EnumerateFiles(rig.Posters.PostersDirPath, "*.tmp", SearchOption.AllDirectories));
        Assert.Contains(logger.Entries, entry => serviceCancellation
            ? entry.Level == LogLevel.Debug && entry.Message.Contains("job cancelled")
            : entry.Level == LogLevel.Warning && entry.Message.Contains("time budget exceeded"));
        Assert.DoesNotContain(logger.Entries, entry => entry.Level >= LogLevel.Error);
        Assert.Equal(serviceCancellation ? "v2:collection:cancellation:cancelled" : "time budget exceeded",
            rig.GetReleaseForPoster(pending)!.PosterLastError);
    }

    [Fact]
    public async Task PerAttemptTimeoutStillRetriesSuccessfullyWithinGlobalBudget()
    {
        var clock = new JobClock();
        var started = NewSignal();
        var calls = 0;
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit, completeTmdbMetadata: true, tmdbResponse: async (_, ct) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }
            return null;
        });
        var queue = new PosterFetchQueue(NullLogger<PosterFetchQueue>.Instance);
        var id = Release(rig);
        var logger = new RecordingLogger<PosterFetchJobProcessor>();
        var processor = Processor(rig, queue, clock, request: 1, total: 5, attempts: 2, logger: logger);
        var processing = processor.ProcessJobAsync(Job(id), 1, default);
        var deadline = await clock.TakeTimerAsync();
        var attempt = await clock.TakeTimerAsync();
        await started.Task.WaitAsync(Watchdog);
        clock.Fire(attempt);
        var backoff = await clock.TakeTimerAsync();
        Assert.True(backoff.DueAt < deadline.DueAt);
        clock.Fire(backoff);

        var result = await processing.WaitAsync(Watchdog);
        Assert.True(result.Succeeded);
        Assert.Equal(1, queue.GetSnapshot().JobsRetried);
        Assert.Null(rig.GetReleaseForPoster(id)!.PosterLastError);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Debug && entry.Message.Contains("attempt timed out"));
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Information && entry.Message.Contains("job success"));
        Assert.DoesNotContain(logger.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task PermanentUpstreamFailureIsReportedOnceAsError()
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit,
            completeTmdbMetadata: true, tmdbResponse: (request, _) => Task.FromResult<HttpResponseMessage?>(
                request.RequestUri!.Host == "image.tmdb.org" ? new HttpResponseMessage(HttpStatusCode.Unauthorized) : null));
        var queue = new PosterFetchQueue(NullLogger<PosterFetchQueue>.Instance);
        var logger = new RecordingLogger<PosterFetchJobProcessor>();
        var processor = Processor(rig, queue, new JobClock(), 1, 5, 2, logger);

        var result = await processor.ProcessJobAsync(Job(Release(rig)), 1, default).WaitAsync(Watchdog);

        Assert.False(result.Succeeded);
        Assert.Equal(0, queue.GetSnapshot().JobsRetried);
        var error = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Contains("ended without a poster", error.Message);
        Assert.Contains("status=422", error.Message);
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Time and callback delivery are controlled separately so timer order is testable.
    private sealed class JobClock : TimeProvider
    {
        private readonly Channel<JobTimer> _created = Channel.CreateUnbounded<JobTimer>();
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Volatile.Read(ref _ticks);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Assert.Equal(Timeout.InfiniteTimeSpan, period);
            var timer = new JobTimer(GetTimestamp() + dueTime.Ticks, () => callback(state));
            Assert.True(_created.Writer.TryWrite(timer));
            return timer;
        }

        public Task<JobTimer> TakeTimerAsync() => _created.Reader.ReadAsync().AsTask().WaitAsync(Watchdog);
        public void Advance(TimeSpan amount) => Interlocked.Add(ref _ticks, amount.Ticks);

        public void Fire(JobTimer timer)
        {
            Interlocked.Exchange(ref _ticks, Math.Max(GetTimestamp(), timer.DueAt));
            timer.Fire();
        }
    }

    private sealed class JobTimer(long dueAt, Action callback) : ITimer
    {
        private Action? _callback = callback;
        public long DueAt { get; } = dueAt;
        public void Fire()
        {
            var action = Interlocked.Exchange(ref _callback, null);
            Assert.NotNull(action);
            action();
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
        public void Dispose() => Interlocked.Exchange(ref _callback, null);
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class TrackedImage(Action onDispose) : ByteArrayContent(PosterTestImage.Create())
    {
        private int _disposed;
        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0) onDispose();
            base.Dispose(disposing);
        }
    }

    private static long Release(PosterMatchingContractTestRig rig) => rig.IngestRelease("The.Matrix.1999.1080p.BluRay.x264-GRP", UnifiedCategory.Film);
    private static PosterFetchJob Job(long id) => new(id, "The Matrix", 1999, UnifiedCategory.Film, true, 0, null, null);
    private static PosterFetchJobProcessor Processor(PosterMatchingContractTestRig rig, PosterFetchQueue queue, TimeProvider clock, int request, int total, int attempts, ILogger<PosterFetchJobProcessor>? logger = null) =>
        new(logger ?? NullLogger<PosterFetchJobProcessor>.Instance, queue, rig.Posters, rig.Repository, null!,
            OptionsFactory.Create(new PosterFetchOptions { RequestTimeoutSeconds = request, MaxItemDurationSeconds = total, MaxAttempts = attempts, RetryDelaysSeconds = [1] }), clock);
}
