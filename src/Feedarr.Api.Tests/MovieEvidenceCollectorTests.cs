using System.Text.Json;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Titles;
using Feedarr.Api.Services.Tmdb;

namespace Feedarr.Api.Tests;

public sealed class MovieEvidenceCollectorTests
{
    private static readonly TitleInterpretation Title = new("Alpha (2024).WEB.1080p");
    private static readonly CandidateRankingContext Context = new(
        [new("Alpha", 2024, CandidateYearEvidence.Parsed, SearchCandidateOrigin.Primary)], UnifiedCategory.Film, SearchMediaType.Movie);

    private static JsonElement History(string id, int firstYear, bool conflictingAlias = false, string? imdbId = null,
        bool invalidDates = false, string originalTitle = "Alpha", string alias = "Alpha alias") => JsonSerializer.SerializeToElement(new
    {
        id = int.Parse(id),
        status = "Released",
        release_date = "2024-12-01",
        original_title = originalTitle,
        imdb_id = imdbId,
        alternative_titles = new { id = conflictingAlias ? 99 : int.Parse(id), titles = new[] { new { title = alias } } },
        release_dates = new { results = new[]
        {
            new { iso_3166_1 = "US", release_dates = new[] { new { type = 3, release_date = invalidDates ? "invalid" : $"{firstYear}-05-01T00:00:00Z" } } },
            new { iso_3166_1 = "FR", release_dates = new[] { new { type = 3, release_date = "2024-12-01T00:00:00Z" } } }
        } }
    });

    [Theory]
    [InlineData(2024, false, "original-year-shared")]
    [InlineData(2023, false, "original-year-discriminates")]
    [InlineData(2024, true, "history-unavailable-or-new-rival")]
    public async Task CombinedReadsPreserveBothLocalesAndSeparatePrimaryAndOriginalYear(int rivalOriginal, bool missingYear, string outcome)
    {
        var requests = new List<(string Locale, int? Year)>();
        var loaded = new List<string>();
        var result = await MovieEvidenceCollector.CollectAsync(Title, Context, ["fr-FR", "en-US", "FR-fr"],
            (_, locale, _, year, _) =>
            {
                requests.Add((locale, year));
                TmdbClient.SearchResult[] rows = year == 2024 ? [
                    new(1, locale == "fr-FR" ? "Alpha FR" : "Alpha", "Alpha", null, "movie", 2024, "en"),
                    new(2, locale == "fr-FR" ? "Alpha" : "Alpha EN", "Alpha", null, "movie", missingYear ? null : 2024, "en")
                ] : [];
                return Task.FromResult<TmdbClient.VideoMatchingPage?>(new(rows, 1, rows.Length));
            },
            (id, _) =>
            {
                loaded.Add(id);
                return Task.FromResult<JsonElement?>(History(id, id == "2" ? rivalOriginal : 2024));
            }, (_, _) => throw new InvalidOperationException("Combined aliases should be reused"), default);

        Assert.Equal(6, requests.Count);
        Assert.Equal(["1", "2"], loaded);
        Assert.Equal(2, result.HistoryRequests);
        Assert.Equal(0, result.AliasRequests);
        Assert.Equal(outcome, result.EvidenceStatus);
        Assert.True(result.Complete);
        var rival = Assert.Single(result.Candidates, c => c.Identity.Id == "2");
        Assert.Equal(missingYear ? null : 2024, rival.Year);
        Assert.Contains(rival.OfficialTitles!, t => t.Title == "Alpha EN" && t.Language == "en-US");
        Assert.Contains(rival.OfficialTitles!, t => t.Title == "Alpha" && t.Language == "fr-FR");
        Assert.Contains(rival.OfficialTitles!, t => t.Title == "Alpha alias" && t.Identity == rival.Identity);
        var original = Assert.Single(result.Histories, h => h.Identity == rival.Identity);
        Assert.Equal(missingYear ? null : rivalOriginal, original.OriginalYear);
        Assert.Equal(ExactIdentityOutcome.Abstain, ExactIdentityPolicy.Evaluate(Title, Context, result.Candidates, result.Complete).Outcome);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConflictingAliasOrImdbOwnershipBlocksTheEvidence(bool conflictingAlias)
    {
        var result = await MovieEvidenceCollector.CollectAsync(Title, Context, ["en-US"],
            (_, _, _, year, _) =>
            {
                TmdbClient.SearchResult[] rows = year == 2024 ?
                    [new(1, "Alpha", "Alpha", null, "movie", 2024, "en"),
                     new(2, "Alpha", "Alpha", null, "movie", 2024, "en")] : [];
                return Task.FromResult<TmdbClient.VideoMatchingPage?>(new(rows, 1, rows.Length));
            },
            (id, _) => Task.FromResult<JsonElement?>(History(id, 2024, conflictingAlias, imdbId: "tt1234567")),
            (_, _) => throw new InvalidOperationException("Owner conflict cannot fall back"), default);

        Assert.False(result.Complete);
        Assert.Equal("conflicting-movie-evidence", result.EvidenceStatus);
        Assert.Equal(conflictingAlias ? 1 : 2, result.HistoryRequests);
        Assert.DoesNotContain(result.Candidates.SelectMany(c => c.OfficialTitles!), t => t.Title == "Alpha alias");
    }

    [Fact]
    public async Task OriginalYearAssessmentIgnoresRivalExcludedAfterAliasEnrichment()
    {
        var title = new TitleInterpretation("Alpha 2 (2024).WEB.1080p");
        var trusted = new SearchIdentity("tmdb", SearchMediaType.Movie, "1");
        var context = Context with { Queries = [Context.Queries[0] with { Title = "Alpha 2" }], TrustedIdentityHint = trusted };
        var result = await MovieEvidenceCollector.CollectAsync(title, context, ["en-US"],
            (_, _, _, _, _) => Page([
                new(1, "Alpha II", "Alpha II", null, "movie", 2024, "en"),
                new(2, "Alpha 2", "Alpha 2", null, "movie", 2024, "en")
            ]),
            (id, _) => Task.FromResult<JsonElement?>(History(id, 2024,
                originalTitle: id == "1" ? "Alpha II" : "Alpha 2", alias: "Alpha 2")),
            (_, _) => throw new InvalidOperationException("The combined aliases are available"), default);

        var exact = ExactIdentityPolicy.Evaluate(title, context, result.Candidates, result.Complete);
        Assert.Equal(trusted, exact.Identity);
        Assert.Contains(exact.Homonyms!.Identities, i => i.Identity.Id == "2" && i.Standing == HomonymStanding.Excluded);
        Assert.Equal(2, result.Histories.Count);
        Assert.Equal("original-year-discriminates", result.EvidenceStatus);
    }

    [Fact]
    public async Task TemporalFailureDoesNotHideAnImdbOwnershipCollision()
    {
        var result = await MovieEvidenceCollector.CollectAsync(Title, Context, ["en-US"], (_, _, _, year, _) => Page(year == 2024 ?
            [Film(1), Film(2)] : []),
            (id, _) => Task.FromResult<JsonElement?>(History(id, 2024, imdbId: "tt1234567", invalidDates: id == "1")),
            (_, _) => throw new InvalidOperationException("Conflicting identity cannot fall back"), default);

        Assert.Equal("conflicting-movie-evidence", result.EvidenceStatus);
        Assert.False(result.Complete);
        var first = Assert.Single(result.Histories, h => h.Identity.Id == "1");
        Assert.Null(first.OriginalYear);
        Assert.Equal("tt1234567", first.ImdbId);
    }

    [Theory]
    [InlineData("id", "99")]
    [InlineData("media_type", "\"tv\"")]
    [InlineData("original_title", "\"Other\"")]
    [InlineData("release_dates", """{"id":99}""")]
    [InlineData("imdb_id", "\"not-imdb\"")]
    public void InvalidChronologyDoesNotExcuseAnUnboundIdentity(string field, string value)
    {
        var id = new SearchIdentity("tmdb", SearchMediaType.Movie, "1");
        var movie = new ProviderSearchCandidate(id, "Alpha", 2024, OfficialTitles:
            [new("Alpha", id, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)]);
        var details = System.Text.Json.Nodes.JsonNode.Parse(History("1", 2024, imdbId: "tt1234567", invalidDates: true).GetRawText())!.AsObject();
        details[field] = System.Text.Json.Nodes.JsonNode.Parse(value);
        var (year, imdbId) = MovieExactYearPriority.ReadOriginalHistory(JsonSerializer.SerializeToElement(details), movie);
        Assert.Null(year);
        Assert.Null(imdbId);
    }

    [Fact]
    public async Task NewAliasRivalIsReportedWithoutImplicitlyStartingAnotherEvidenceRound()
    {
        var result = await MovieEvidenceCollector.CollectAsync(Title, Context, ["en-US"], (_, _, _, year, _) => Page(year == 2024 ?
            [Film(1), Film(2), new(3, "Unrelated", "Unrelated", null, "movie", 2024, "en")] : []),
            (id, _) => Task.FromResult<JsonElement?>(History(id, 2024)),
            (id, _) => Alias(id, "Alpha"), default);

        Assert.Equal(3, result.Search.Counters.SearchRequests);
        Assert.Equal(2, result.HistoryRequests);
        Assert.Equal(1, result.AliasRequests);
        Assert.DoesNotContain(result.Histories, h => h.Identity.Id == "3");
        Assert.Equal("history-unavailable-or-new-rival", result.EvidenceStatus);
        var exact = ExactIdentityPolicy.Evaluate(Title, Context, result.Candidates, result.Complete);
        Assert.Contains(exact.Contenders!, i => i.Id == "3");
        Assert.Equal(ExactIdentityOutcome.Abstain, exact.Outcome);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidCombinedAliasFallsBackOnlyWithinTwelveCalls(bool exhaustBudget)
    {
        var rows = new List<TmdbClient.SearchResult> { Film(1), Film(2) };
        if (exhaustBudget)
            rows.AddRange(Enumerable.Range(3, 4).Select(id => new TmdbClient.SearchResult(id, "Unrelated", "Unrelated", null, "movie", 2024, "en")));
        var calls = 0;
        var fallbackIds = new List<string>();
        var result = await MovieEvidenceCollector.CollectAsync(Title, Context, ["fr-FR", "en-US"], (_, _, _, year, _) =>
        {
            calls++;
            return Page(year == 2024 ? rows.ToArray() : []);
        }, (id, _) =>
        {
            calls++;
            return Task.FromResult<JsonElement?>(History(id, 2024, alias: id == "1" ? "" : "Alpha alias"));
        }, (id, _) =>
        {
            calls++;
            fallbackIds.Add(id);
            return Alias(id, "Recovered");
        }, default);

        Assert.Contains("1", fallbackIds);
        Assert.Equal(exhaustBudget ? 12 : 9, calls);
        Assert.Equal(exhaustBudget ? "missing-movie-aliases" : "original-year-shared", result.EvidenceStatus);
        Assert.Equal(!exhaustBudget, result.Complete);
        if (!exhaustBudget)
            Assert.Contains(result.Candidates.Single(c => c.Identity.Id == "1").OfficialTitles!, t => t.Title == "Recovered");
    }

    [Fact]
    public async Task ManualCorrectionMakesNoTransportCalls()
    {
        var result = await MovieEvidenceCollector.CollectAsync(Title, Context with { HasManualCorrection = true }, ["fr-FR"],
            (_, _, _, _, _) => throw new InvalidOperationException("Protected search"),
            (_, _) => throw new InvalidOperationException("Protected history"),
            (_, _) => throw new InvalidOperationException("Protected aliases"), default);
        Assert.Equal("protected", result.EvidenceStatus);
        Assert.Equal(0, result.Search.Counters.SearchRequests);
        Assert.Equal(0, result.HistoryRequests + result.AliasRequests);
    }

    private static TmdbClient.SearchResult Film(int id) => new(id, "Alpha", "Alpha", null, "movie", 2024, "en");

    private static Task<TmdbClient.VideoMatchingPage?> Page(TmdbClient.SearchResult[] rows) =>
        Task.FromResult<TmdbClient.VideoMatchingPage?>(new(rows, 1, rows.Length));

    private static Task<JsonElement?> Alias(string id, string name) =>
        Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { id = int.Parse(id), titles = new[] { new { title = name } } }));

    [Theory]
    [InlineData(false, "not_evaluable_search_budget")]
    [InlineData(true, "not_evaluable_provider_coverage")]
    public async Task IncompletePaginationCannotTradeCoverageForEnrichment(bool missingPage, string reason)
    {
        var requests = 0;
        var result = await MovieEvidenceCollector.CollectAsync(Title, Context, ["fr-FR", "en-US"],
            (_, _, page, year, _) =>
            {
                requests++;
                if (missingPage && page == 2) return Task.FromResult<TmdbClient.VideoMatchingPage?>(null);
                var count = missingPage ? year == 2024 ? 21 : 0 : 41;
                var rows = Enumerable.Range(1, Math.Min(20, count))
                    .Select(id => new TmdbClient.SearchResult(id, "Alpha", "Alpha", null, "movie", year, "en")).ToArray();
                return Task.FromResult<TmdbClient.VideoMatchingPage?>(new(rows, Math.Max(1, (count+19)/20), count));
            },
            (_, _) => throw new InvalidOperationException("Incomplete search cannot enrich"),
            (_, _) => throw new InvalidOperationException("Incomplete search cannot enrich"), default);

        Assert.InRange(requests, 1, 12);
        Assert.False(result.Complete);
        Assert.Equal(reason, result.Search.FailureReason);
        Assert.Empty(result.Candidates);
    }
}
