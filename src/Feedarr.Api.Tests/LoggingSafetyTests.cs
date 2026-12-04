using System.Net;
using Dapper;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Middleware;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Categories;
using Feedarr.Api.Services.Security;
using Feedarr.Api.Services.Titles;
using Feedarr.Api.Services.Torznab;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Feedarr.Api.Tests;

public sealed class LoggingSafetyTests
{
    [Fact]
    public async Task TorznabDoesNotReadErrorBodyOrLogUpstreamSecrets()
    {
        var logger = new RecordingLogger<TorznabClient>();
        using var content = new PrivateContent();
        using var http = new HttpClient(new StubHandler(content));
        var context = new DefaultHttpContext();
        context.Items[CorrelationIdMiddleware.CorrelationIdKey] = "test-correlation";
        var client = new TorznabClient(http, new TorznabRssParser(), logger, httpContext: new HttpContextAccessor { HttpContext = context });

        var failure = await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.FetchCapsRawAsync("https://indexer.example/private-path?token=query-secret", "query", "test-api-secret", default));

        Assert.Equal(HttpStatusCode.BadGateway, failure.StatusCode);
        Assert.False(content.Read);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("502 operation=caps host=indexer.example correlationId=test-correlation", entry.Message);
        foreach (var secret in new[] { "private-path", "query-secret", "test-api-secret", "body-secret", "reason-secret" })
        {
            Assert.DoesNotContain(secret, entry.Message);
            Assert.DoesNotContain(secret, failure.Message);
        }
    }

    [Theory]
    [InlineData("Bearer")]
    [InlineData("Basic")]
    public void OperationalErrorsRedactAuthorizationAndUrlCredentials(string scheme)
    {
        var safe = ErrorMessageSanitizer.Sanitize(
            $"Authorization: {scheme} header-secret https://user-secret:pass-secret@example.test/a?token=query-secret");
        Assert.DoesNotContain("secret", safe);
        Assert.Contains("example.test", safe);
    }

    [Fact]
    public void FailingOrdinaryLogDoesNotFailBusinessWriteOrInvalidateBadgeButAuditStillFails()
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit);
        var signal = new BadgeSignal();
        var logger = new RecordingLogger<ActivityRepository>();
        var activity = new ActivityRepository(rig.Database, signal, logger: logger);
        var releases = new ReleaseRepository(rig.Database, new TitleParser(), new UnifiedCategoryResolver(), badgeSignal: signal);
        using var conn = rig.Database.Open();
        conn.Execute("""
            CREATE TABLE l1_business_test (id INTEGER);
            CREATE TRIGGER reject_test_logs BEFORE INSERT ON activity_log
            BEGIN SELECT RAISE(ABORT, 'sqlite-secret'); END;
            """);

        for (var i = 0; i < 10; i++)
        {
            conn.Execute("INSERT INTO l1_business_test VALUES (@i)", new { i });
            activity.Add(null, "error", "source", "message-secret");
        }

        Assert.Equal(10, conn.ExecuteScalar<int>("SELECT count(*) FROM l1_business_test"));
        Assert.Equal(0, signal.LogsRevision);
        var warning = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, warning.Level);
        Assert.Null(warning.Exception);
        Assert.DoesNotContain("secret", warning.Message);
        Assert.Throws<SqliteException>(() => releases.DeleteHistoryPosterIfUnreferenced("missing.jpg", () => { }, audit: true));
        Assert.Equal(0, signal.LogsRevision);

        conn.Execute("DROP TRIGGER reject_test_logs;");
        Assert.True(releases.DeleteHistoryPosterIfUnreferenced("missing.jpg", () => Assert.Equal(0, signal.LogsRevision), audit: true));
        Assert.Equal(1, signal.LogsRevision);
        Assert.Equal(1, activity.GetBadgeSummary(0, true, true, true).UnreadCount);
    }

    private sealed class StubHandler(HttpContent content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)
            {
                Content = content,
                ReasonPhrase = "reason-secret",
                RequestMessage = request
            });
    }

    private sealed class PrivateContent : HttpContent
    {
        public bool Read { get; private set; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            Read = true;
            return stream.WriteAsync("body-secret"u8.ToArray()).AsTask();
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}

internal sealed class RecordingLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, formatter(state, exception), exception));
}
