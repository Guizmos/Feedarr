using System.Text.Json;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class AdaptiveEnrichmentExecutorTests
{
    private static readonly TitleInterpretation TelevisionTitle = new("Alpha.2024.INTEGRALE.VFF.1080p.WEBRip");
    private static readonly CandidateRankingContext TelevisionContext = new(
        [new("Alpha", 2024, CandidateYearEvidence.Hypothesis, SearchCandidateOrigin.Primary)], UnifiedCategory.Serie, SearchMediaType.Series);
    private static readonly IReadOnlyDictionary<EnrichmentRead, JsonElement?> NoCaptures = new Dictionary<EnrichmentRead, JsonElement?>();

    private static ProviderSearchCandidate Television(string id, int? year, string? witness)
    {
        var identity = new SearchIdentity("tmdb", SearchMediaType.Series, id);
        var other = witness is null ? null : new SearchIdentity("tvmaze", SearchMediaType.Series, witness);
        return new(identity, "Alpha", year, OfficialTitles:
            [new("Alpha", identity, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)],
            KnownExternalIdentities: other is null ? [] : [other], Television: new(identity, null, null, CorroboratingIdentity: other));
    }

    private static JsonElement Show(int id, int year) => JsonSerializer.SerializeToElement(new { id, premiered = $"{year}-01-01" });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CachedPremieresAreReusedAtZeroBudgetAndUnknownRivalRemains(bool unknownRival)
    {
        var first = Television("1", 2024, "31");
        var second = Television("2", 2023, "32");
        ProviderSearchCandidate[] rows = unknownRival ? [first, second, Television("3", null, null)] : [first, second];
        Dictionary<EnrichmentRead, JsonElement?> captures = new()
        {
            [new("tvmaze", "shows/31")] = Show(31, 2024),
            [new("tvmaze", "shows/32")] = Show(32, 2023)
        };
        var result = await AdaptiveEnrichmentExecutor.ExecuteAsync(TelevisionTitle, TelevisionContext, rows, true, 30,
            captures, (_, _) => throw new InvalidOperationException("No transport"), default);
        Assert.Equal(0, result.AdditionalRequests);
        Assert.Equal(2, result.ReusedResponses);
        Assert.Equal(2, result.Premieres.Count);
        Assert.Equal(unknownRival ? CandidateDecision.Ambiguous : CandidateDecision.Accept, result.Decision.Decision);
        Assert.Equal(unknownRival ? null : first.Identity, result.Decision.Identity);
        var inverse = await AdaptiveEnrichmentExecutor.ExecuteAsync(TelevisionTitle, TelevisionContext, rows.Reverse().ToArray(),
            true, 30, captures, null, default);
        Assert.Equal(result.StopReason, inverse.StopReason);
        Assert.Equal(result.Decision.Identity, inverse.Decision.Identity);
        Assert.Equal(result.Attempts, inverse.Attempts);
    }

    [Fact]
    public async Task IncorrectLinkAndContradictoryWitnessCannotSupportAnIdentity()
    {
        var row = Television("1", 2024, "31");
        var witness = row.Television!.CorroboratingIdentity!;
        var unlinked = row with { KnownExternalIdentities = [] };
        Dictionary<EnrichmentRead, JsonElement?> captures = new() { [new("tvmaze", "shows/31")] = Show(99, 2024) };
        var ignored = await AdaptiveEnrichmentExecutor.ExecuteAsync(TelevisionTitle, TelevisionContext, [unlinked], true, 0,
            captures, null, default, premieres: [new(row.Identity, witness, 2024)]);
        Assert.Empty(ignored.Premieres);
        Assert.Equal(0, ignored.ReusedResponses);
        Assert.Equal(CandidateDecision.Ambiguous, ignored.Decision.Decision);

        var contradicted = await AdaptiveEnrichmentExecutor.ExecuteAsync(TelevisionTitle, TelevisionContext, [row], true, 0,
            captures, null, default);
        Assert.Equal("conflicting-provider-records", contradicted.StopReason);
        Assert.Equal(EnrichmentAttemptOutcome.Contradictory, Assert.Single(contradicted.Attempts).Outcome);
        Assert.Empty(contradicted.Premieres);
    }

    [Fact]
    public async Task FailedOperationConsumesOneSlotAndIsNotRepeated()
    {
        var rows = new[] { Television("1", 2024, "31") };
        var calls = 0;
        Task<JsonElement?> Read(EnrichmentRead _, CancellationToken __) { calls++; return Task.FromResult<JsonElement?>(null); }

        var exhausted = await AdaptiveEnrichmentExecutor.ExecuteAsync(TelevisionTitle, TelevisionContext, rows, true, 30,
            NoCaptures, Read, default);
        Assert.Equal("existing-budget-insufficient", exhausted.StopReason);
        Assert.Equal(0, calls);
        var failed = await AdaptiveEnrichmentExecutor.ExecuteAsync(TelevisionTitle, TelevisionContext, rows, true, 29,
            NoCaptures, Read, default);
        Assert.Equal(1, calls);
        Assert.Equal(1, failed.AdditionalRequests);
        Assert.Equal(EnrichmentAttemptOutcome.Unavailable, Assert.Single(failed.Attempts).Outcome);
        var repeated = await AdaptiveEnrichmentExecutor.ExecuteAsync(TelevisionTitle, TelevisionContext, rows, true, 29,
            NoCaptures, Read, default, priorAttempts: failed.Attempts);
        Assert.Equal(0, repeated.AdditionalRequests);
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CoverageAndManualProtectionStopBeforeAccessingAnyResponse(bool manual)
    {
        var row = Television("1", 2024, "31");
        var result = await AdaptiveEnrichmentExecutor.ExecuteAsync(TelevisionTitle, TelevisionContext with { HasManualCorrection = manual },
            [row], manual, 0, NoCaptures, (_, _) => throw new InvalidOperationException("No transport"), default);
        Assert.Equal(manual ? EnrichmentDisposition.Protected : EnrichmentDisposition.CoverageInsufficient, result.Plan.Disposition);
        Assert.Empty(result.Attempts);
    }

    [Fact]
    public async Task AliasDiscoveryReevaluatesTheNewRivalWithinTheOriginalBudget()
    {
        var context = new CandidateRankingContext([new("Alpha", 2024, CandidateYearEvidence.Parsed, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Film, SearchMediaType.Movie);
        var title = new TitleInterpretation("Alpha (2024).WEB.1080p");
        var first = Film("1", "Alpha");
        var second = Film("2", "Unrelated");
        var third = Film("3", "Alpha");
        var alias = new OfficialProviderTitle("Alpha", second.Identity, ProviderTitleKind.Alternative,
            ProviderTitleSource.AlternativeTitlesEndpoint);
        // Initial M5-C history work covered 1 and 3. Its alias response exposed
        // candidate 2, which still needs an original-year history.
        var requested = new List<string>();
        var continuation = await AdaptiveEnrichmentExecutor.ExecuteAsync(title, context,
            [first, third, second with { OfficialTitles = [.. second.OfficialTitles!, alias] }], true, 11,
            NoCaptures, (operation, _) =>
            {
                requested.Add(operation.Path);
                return Task.FromResult<JsonElement?>(History(2, "Unrelated", 2023));
            }, default, movieHistories: [new(first.Identity, 2024, null), new(third.Identity, 2022, null)]);
        Assert.Equal("movie/2?append_to_response=alternative_titles,release_dates", Assert.Single(requested));
        Assert.Equal(1, continuation.AdditionalRequests);
        Assert.Equal(first.Identity, continuation.Decision.Identity);
        Assert.Equal("identity-already-resolved", continuation.StopReason);
    }

    [Fact]
    public async Task CachedCombinedMovieResponseCanSupplyAnAliasWithoutTransport()
    {
        var context = new CandidateRankingContext([new("Alpha", 2024, CandidateYearEvidence.Parsed, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Film, SearchMediaType.Movie);
        var candidate = Film("1", "Unrelated");
        Dictionary<EnrichmentRead, JsonElement?> captures = new()
        {
            [new("tmdb", "movie/1?append_to_response=alternative_titles,release_dates")] = History(1, "Unrelated", 2024)
        };
        var result = await AdaptiveEnrichmentExecutor.ExecuteAsync(new("Alpha (2024).WEB.1080p"), context, [candidate], true, 12,
            captures, (_, _) => throw new InvalidOperationException("The richer response is already captured"), default);
        Assert.Equal(1, result.ReusedResponses);
        Assert.Equal(0, result.AdditionalRequests);
        Assert.Equal(2024, Assert.Single(result.MovieHistories).OriginalYear);
        Assert.Equal(candidate.Identity, result.Decision.Identity);
    }

    [Theory]
    [InlineData(2023, false)]
    [InlineData(2024, true)]
    public async Task OriginalYearCannotBeBypassedByFuzzyScoring(int originalYear, bool accepts)
    {
        const string official = "The Very Distinct Original Film";
        const string query = official + " Extra";
        var title = new TitleInterpretation(query + " (2024).WEB.1080p");
        var context = new CandidateRankingContext([new(query, 2024, CandidateYearEvidence.Parsed, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Film, SearchMediaType.Movie);
        var candidate = Film("1", official);
        var policy = new CandidateRankingPolicy(ContextualVideoDecision: true);
        var history = new MovieHistoryObservation(candidate.Identity, originalYear, null);
        Assert.Equal(ExactIdentityOutcome.ScoringAllowed,
            ExactIdentityPolicy.Evaluate(title, context, [candidate], true, policy, movieHistories: [history]).Outcome);
        Assert.Equal(CandidateDecision.Accept, SearchCandidateRanker.RankRaw(context, [candidate], policy).Decision);

        var result = await AdaptiveEnrichmentExecutor.ExecuteAsync(title, context, [candidate], true, 12,
            NoCaptures, null, default, movieHistories: [history], policy: policy);
        Assert.Equal(accepts ? CandidateDecision.Accept : CandidateDecision.Ambiguous, result.Decision.Decision);
        Assert.Equal(accepts ? candidate.Identity : null, result.Decision.Identity);
    }

    [Fact]
    public async Task MinimalBudgetRequestsOneCombinedOperationForTheRemainingMovie()
    {
        var title = new TitleInterpretation("Alpha (2024).WEB.1080p");
        var context = new CandidateRankingContext([new("Alpha", 2024, CandidateYearEvidence.Parsed, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Film, SearchMediaType.Movie);
        var first = Film("1", "Alpha");
        var rival = Film("2", "Alpha");
        var paths = new List<string>();
        var result = await AdaptiveEnrichmentExecutor.ExecuteAsync(title, context, [first, rival], true, 11,
            NoCaptures, (operation, _) =>
            {
                paths.Add(operation.Path);
                return Task.FromResult<JsonElement?>(History(2, "Alpha", 2023));
            }, default, movieHistories: [new(first.Identity, 2024, null)]);
        Assert.Equal("movie/2?append_to_response=alternative_titles,release_dates", Assert.Single(paths));
        Assert.Contains(result.Attempts, a => a.Key.Identity == rival.Identity && a.Key.Capability == EnrichmentCapability.MovieAliases);
        Assert.Contains(result.Attempts, a => a.Key.Identity == rival.Identity && a.Key.Capability == EnrichmentCapability.MovieReleaseHistory);
        Assert.Equal(first.Identity, result.Decision.Identity);
        Assert.Equal(0, result.Plan.Budget.KnownRemainingLogicalRequests);
    }

    [Theory]
    [InlineData(2023, true)]
    [InlineData(2024, false)]
    public async Task UndatedMovieRivalCanBeQualifiedWithOneRemainingRequest(int originalYear, bool accepts)
    {
        var title = new TitleInterpretation("Alpha (2024).WEB.1080p");
        var context = new CandidateRankingContext([new("Alpha", 2024, CandidateYearEvidence.Parsed, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Film, SearchMediaType.Movie);
        var first = Film("1", "Alpha");
        var rival = Film("2", "Alpha") with { Year = null };
        var paths = new List<string>();
        var result = await AdaptiveEnrichmentExecutor.ExecuteAsync(title, context, [first, rival], true, 11,
            NoCaptures, (operation, _) =>
            {
                paths.Add(operation.Path);
                return Task.FromResult<JsonElement?>(History(2, "Alpha", originalYear));
            }, default, movieHistories: [new(first.Identity, 2024, null)]);

        Assert.Equal("movie/2?append_to_response=alternative_titles,release_dates", Assert.Single(paths));
        Assert.Equal(1, result.AdditionalRequests);
        Assert.Equal(originalYear, Assert.Single(result.MovieHistories, history => history.Identity == rival.Identity).OriginalYear);
        Assert.Equal(accepts ? CandidateDecision.Accept : CandidateDecision.Ambiguous, result.Decision.Decision);
        Assert.Equal(accepts ? first.Identity : null, result.Decision.Identity);
        Assert.Null(Assert.Single(result.Candidates, candidate => candidate.Identity == rival.Identity).Year);
    }

    [Theory]
    [InlineData(2023, 2, "Alpha", "2024-06-01", "tt1234567", null)]
    [InlineData(null, 99, "Alpha", "2024-06-01", "tt1234567", null)]
    [InlineData(null, 2, "Unrelated", "2024-06-01", "tt1234567", null)]
    [InlineData(null, 2, "Alpha", "invalid", "tt1234567", "tt1234567")]
    [InlineData(null, 2, "Alpha", "2024-06-01", "invalid", null)]
    public void MovieOriginalHistoryRejectsInvalidEvidence(int? searchYear, int id, string name, string primaryDate,
        string imdb, string? expectedImdb)
    {
        var rival = Film("2", "Alpha") with { Year = searchYear };

        var history = MovieExactYearPriority.ReadOriginalHistory(History(id, name, 2023, imdb, primaryDate), rival);

        Assert.Null(history.OriginalYear);
        Assert.Equal(expectedImdb, history.ImdbId);
    }

    [Theory]
    [InlineData("http")]
    [InlineData("io")]
    [InlineData("json")]
    [InlineData("timeout")]
    [InlineData("task-canceled")]
    public async Task ProviderFailureStopsAfterOneAttempt(string failure)
    {
        var row = Television("1", 2024, "31");
        var calls = 0;
        var result = await AdaptiveEnrichmentExecutor.ExecuteAsync(TelevisionTitle, TelevisionContext, [row], true, 20,
            NoCaptures, (_, _) =>
            {
                calls++;
                throw failure switch
                {
                    "http" => new HttpRequestException(),
                    "io" => new IOException(),
                    "json" => new JsonException(),
                    "timeout" => new TimeoutException(),
                    _ => new TaskCanceledException()
                };
            }, default);
        Assert.Equal(1, calls);
        Assert.Equal(1, result.AdditionalRequests);
        Assert.Equal("provider-response-unavailable", result.StopReason);
        Assert.Equal(EnrichmentAttemptOutcome.Unavailable, Assert.Single(result.Attempts).Outcome);
        Assert.Null(result.Decision.Identity);
    }

    [Fact]
    public async Task CallerCancellationIsNotAProviderFailure()
    {
        using var token = new CancellationTokenSource();
        var row = Television("1", 2024, "31");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AdaptiveEnrichmentExecutor.ExecuteAsync(TelevisionTitle, TelevisionContext, [row], true, 20,
                NoCaptures, (_, ct) =>
                {
                    token.Cancel();
                    return Task.FromCanceled<JsonElement?>(ct);
                }, token.Token));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public async Task MovieHistoryMustAgreeWithPreviouslyAttachedImdb(bool fetched, bool sharedOwner, bool agrees)
    {
        var title = new TitleInterpretation("Alpha (2024).WEB.1080p");
        var context = new CandidateRankingContext([new("Alpha", 2024, CandidateYearEvidence.Parsed, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Film, SearchMediaType.Movie);
        var first = Film("1", "Alpha");
        var rival = Film("2", "Alpha");
        var known = new SearchIdentity("imdb", SearchMediaType.Movie, sharedOwner || agrees ? "tt1234567" : "tt7654321");
        if (sharedOwner) first = first with { KnownExternalIdentities = [known] };
        else rival = rival with { KnownExternalIdentities = [known] };
        var histories = fetched ? new MovieHistoryObservation[] { new(first.Identity, 2024, null) } :
            [new(first.Identity, 2024, null), new(rival.Identity, 2023, "tt1234567")];

        var result = await AdaptiveEnrichmentExecutor.ExecuteAsync(title, context, [first, rival], true, 11,
            NoCaptures, (_, _) => Task.FromResult<JsonElement?>(History(2, "Alpha", 2023, "tt1234567")), default,
            movieHistories: histories);
        Assert.Equal(fetched ? 1 : 0, result.AdditionalRequests);
        Assert.Equal(agrees ? "identity-already-resolved" : "conflicting-provider-records", result.StopReason);
        Assert.Equal(agrees ? first.Identity : null, result.Decision.Identity);
    }

    [Theory]
    [InlineData("sortie française 2024")]
    [InlineData("ressortie 2024")]
    public async Task LocalOrEditionYearDoesNotBecomeAWorkYearVeto(string suffix)
    {
        const string official = "The Very Distinct Original Film";
        var query = official + " Extra";
        var candidate = Film("1", official);
        var title = new TitleInterpretation(query + " " + suffix);
        var context = new CandidateRankingContext([new(query, 2024, CandidateYearEvidence.Hypothesis, SearchCandidateOrigin.Primary)],
            UnifiedCategory.Film, SearchMediaType.Movie, TrustedIdentityHint: candidate.Identity);
        Assert.Null(ExactIdentityPolicy.SingleWorkYear(title.Read(context.Category).Temporal));

        var result = await AdaptiveEnrichmentExecutor.ExecuteAsync(title, context, [candidate], true, 12,
            NoCaptures, null, default, movieHistories: [new(candidate.Identity, 2023, null)]);
        Assert.Equal(candidate.Identity, result.Decision.Identity);
        Assert.DoesNotContain(result.Decision.Checks, c => c.Requirement == "verified-original-year");
    }

    private static ProviderSearchCandidate Film(string id, string name)
    {
        var identity = new SearchIdentity("tmdb", SearchMediaType.Movie, id);
        return new(identity, name, 2024, OfficialTitles:
            [new(name, identity, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)]);
    }

    private static JsonElement History(int id, string title, int year, string? imdb = null, string primaryDate = "2024-06-01") => JsonSerializer.SerializeToElement(new
    {
        id, original_title = title, status = "Released", release_date = primaryDate, imdb_id = imdb,
        alternative_titles = new { titles = new[] { new { title = "Alpha" } } },
        release_dates = new { results = new[]
        {
            new { iso_3166_1 = "US", release_dates = new[] { new { type = 3, release_date = $"{year}-01-01T00:00:00Z" } } },
            new { iso_3166_1 = "FR", release_dates = new[] { new { type = 3, release_date = "2024-06-01T00:00:00Z" } } }
        } }
    });
}
