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

    private static readonly TitleInterpretation AliasTitle = new("Alpha (2024) FRENCH WEB 1080p x264-GRP (A different title).FRENCH");
    private static readonly CandidateRankingPolicy Policy = new(ContextualVideoDecision: true);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ReadsProviderAliasOnlyWhenCoveredMovieStillNeedsTitleEvidence(bool alreadyExact, bool sharedAlias)
    {
        var aliases = new List<string>();
        var first = Film(1) with
        {
            Title = alreadyExact ? "Alpha" : "Unrelated name",
            OriginalTitle = alreadyExact ? "Alpha" : "Unrelated name"
        };
        var rows = sharedAlias
            ? new[] { first, Film(2) with { Title = "Second name", OriginalTitle = "Second name" } }
            : [first];
        var result = await MovieEvidenceCollector.CollectAsync(Title, Context, ["en-US"],
            (_, _, _, year, _) => Page(year == 2024 ? rows : []),
            (_, _) => throw new InvalidOperationException("No rival history required"), default,
            (id, _) =>
            {
                aliases.Add(id);
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new
                {
                    id = int.Parse(id),
                    titles = new[] { new { title = "Alpha" } }
                }));
            });

        Assert.Null(result.Failure);
        Assert.Equal(alreadyExact ? Array.Empty<string>() : sharedAlias ? ["1", "2"] : ["1"], aliases);
        Assert.Equal(alreadyExact ? 1 : 4, result.Search.Counters.SearchRequests);
        var decision = ExactIdentityPolicy.Evaluate(Title, Context, result.Candidates, true, Policy);
        if (sharedAlias) Assert.Equal("plausible-identity-collision", decision.Reason);
        else Assert.Equal("1", decision.Identity?.Id);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task OnlyAnExclusiveReleaseAliasCanResolveCoveredSameYearRivals(bool shared, bool incomplete)
    {
        var requests = new List<int?>();
        var loaded = new List<string>();
        var result = await MovieEvidenceCollector.CollectAsync(AliasTitle, Context, ["fr-FR", "en-US", "FR-fr"],
            (_, locale, _, year, _) =>
            {
                requests.Add(year);
                return Page([Film(1), Film(2) with { Title = locale == "fr-FR" ? "Alpha FR" : "Alpha EN" }]);
            },
            (id, _) =>
            {
                loaded.Add(id);
                return Task.FromResult<JsonElement?>(incomplete && id == "2" ? null :
                    History(id, 2024, alias: id == "1" || shared ? "A different title" : "Other title"));
            }, default);

        Assert.Equal([2024, 2024], requests);
        Assert.Equal(["1", "2"], loaded);
        Assert.Equal(2, result.Candidates.Length);
        Assert.Equal(incomplete ? "missing-movie-aliases" : null, result.Failure);
        var decision = ExactIdentityPolicy.Evaluate(AliasTitle, Context, result.Candidates, result.Failure is null,
            Policy, movieHistories: result.Histories);
        Assert.Equal(shared || incomplete ? ExactIdentityOutcome.Abstain : ExactIdentityOutcome.Admissible, decision.Outcome);
        if (!shared && !incomplete)
        {
            Assert.Equal("1", decision.Identity!.Id);
            Assert.Contains(decision.Homonyms!.Identities, i => i.Identity.Id == "2" && i.Standing == HomonymStanding.Excluded);
        }
    }

    [Fact]
    public async Task OriginalYearConflictingWithTheExclusiveAliasCannotSelectEitherRival()
    {
        var result = await MovieEvidenceCollector.CollectAsync(AliasTitle, Context, ["en-US"],
            (_, _, _, _, _) => Page([Film(1), Film(2)]),
            (id, _) => Task.FromResult<JsonElement?>(id == "1"
                ? History(id, 2023, alias: "A different title") : History(id, 2024)), default);

        var decision = ExactIdentityPolicy.Evaluate(AliasTitle, Context, result.Candidates, result.Failure is null,
            Policy, movieHistories: result.Histories);
        Assert.Equal("plausible-identity-collision", decision.Reason);
        Assert.Null(decision.Identity);
    }

    [Fact]
    public void NumericTitleWithAnExactOfficialTitleAndQualifiedYearNeedsNoOtherProof()
    {
        const string raw = "65 (2023) MULTi WEBRip 2160p x265-GRP";
        var title = new TitleInterpretation(raw);
        var context = new CandidateRankingContext(SearchCandidateGenerator.Generate(new(raw, UnifiedCategory.Film), title),
            UnifiedCategory.Film, SearchMediaType.Movie);
        var identity = new SearchIdentity("tmdb", SearchMediaType.Movie, "1");
        var movie = new ProviderSearchCandidate(identity, "65", 2023,
            OfficialTitles: [new("65", identity, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)]);
        Assert.Equal(identity, ExactIdentityPolicy.Evaluate(title, context, [movie], true, Policy).Identity);
        Assert.Null(ExactIdentityPolicy.Evaluate(title, context, [movie with { Year = null }], true, Policy).Identity);
    }

    [Fact]
    public async Task MissingWorkYearUsesGeneralCoverageWithoutInventingAFilterOrProof()
    {
        var title = new TitleInterpretation("Alpha MULTi WEB 1080p x264-GRP");
        var context = Context with { Queries = [Context.Queries[0] with { Year = null, YearEvidence = CandidateYearEvidence.None }] };
        var result = await MovieEvidenceCollector.CollectAsync(title, context, ["fr-FR", "en-US"],
            (_, _, _, year, _) =>
            {
                Assert.Null(year);
                return Page([Film(1)]);
            }, (_, _) => throw new InvalidOperationException("No release evidence to justify a detail read"), default);
        Assert.Equal(2, result.Search.Counters.SearchRequests);
        Assert.Null(ExactIdentityPolicy.Evaluate(title, context, result.Candidates, result.Failure is null, Policy).Identity);
    }

    [Theory]
    [InlineData("Alpha (A different title) (2024).WEB.1080p.x264-GRP")]
    [InlineData("Alpha (2024) (A different title).FRENCH")]
    public void ParenthesesWithoutATechnicalPrefixDoNotBecomeReleaseAliases(string raw) =>
        Assert.Null(MovieTitleCandidates.ReleaseAlias(new TitleInterpretation(raw), UnifiedCategory.Film));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConflictingAliasOrImdbOwnershipBlocksTheEvidence(bool conflictingAlias)
    {
        var result = await MovieEvidenceCollector.CollectAsync(AliasTitle, Context, ["en-US"],
            (_, _, _, _, _) => Page([Film(1), Film(2)]),
            (id, _) => Task.FromResult<JsonElement?>(History(id, 2024, conflictingAlias, imdbId: "tt1234567",
                invalidDates: id == "1")), default);

        Assert.Equal("conflicting-provider-records", result.Failure);
        Assert.DoesNotContain(result.Candidates.SelectMany(c => c.OfficialTitles!), t => t.Title == "Alpha alias");
        if (!conflictingAlias) Assert.Null(Assert.Single(result.Histories).OriginalYear);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(2023)]
    [InlineData(1975)]
    public async Task ExactRivalOutsideTheTargetedYearInvalidatesTheWindow(int? year)
    {
        var result = await MovieEvidenceCollector.CollectAsync(Title, Context, ["fr-FR", "en-US"],
            (_, _, _, _, _) => Page([Film(1), Film(2) with { Year = year }]),
            (_, _) => throw new InvalidOperationException("Inconsistent window cannot enrich"), default);

        Assert.Equal("conflicting-provider-records", result.Failure);
        Assert.Equal(2, result.Search.Counters.SearchRequests);
        Assert.Equal(2, result.Candidates.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithoutAnExactTitleExpansionReusesItsObservationsAndBudget(bool foundInAdjacent)
    {
        var requests = new List<int?>();
        var result = await MovieEvidenceCollector.CollectAsync(Title, Context, ["en-US"],
            (_, _, _, year, _) =>
            {
                requests.Add(year);
                return Page(year switch
                {
                    2024 => [Film(3) with { Title = "Other", OriginalTitle = "Other" }],
                    2023 when foundInAdjacent => [Film(2) with { Year = 2023 }],
                    null => [Film(1), Film(2) with { Year = 2023 }, Film(4) with { Year = null }],
                    _ => []
                });
            }, (_, _) => throw new InvalidOperationException("Year and alias coverage are not established"), default);

        Assert.Equal(foundInAdjacent ? new int?[] { 2024, 2023, 2025 } : [2024, 2023, 2025, null], requests);
        Assert.Equal(foundInAdjacent ? null : "plausible-identity-collision", result.Failure);
        Assert.Contains(result.Candidates, row => row.Identity.Id == "3");
        Assert.Equal(requests.Count, result.Search.Counters.SearchRequests);
        var exact = ExactIdentityPolicy.Evaluate(Title, Context, result.Candidates, true, Policy);
        Assert.Equal(foundInAdjacent ? ExactIdentityOutcome.Admissible : ExactIdentityOutcome.Abstain, exact.Outcome);
        if (foundInAdjacent) Assert.Equal("qualified-near-year-exact-identity", exact.Reason);
        else Assert.Contains(exact.Contenders!, id => id.Id == "2");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CoveredExactTitleStopsAfterTwoLocalesWithoutReleaseDiscriminator(bool collision)
    {
        var result = await MovieEvidenceCollector.CollectAsync(Title, Context, ["fr-FR", "en-US"],
            (_, _, _, year, _) =>
            {
                Assert.Equal(2024, year);
                return Page(collision ? [Film(1), Film(2)] : [Film(1)]);
            }, (_, _) => throw new InvalidOperationException("No release evidence to justify a detail read"), default);

        Assert.Equal(collision ? "plausible-identity-collision" : null, result.Failure);
        Assert.Equal(2, result.Search.Counters.SearchRequests);
        var exact = ExactIdentityPolicy.Evaluate(Title, Context, result.Candidates, true, Policy);
        Assert.Equal(collision ? ExactIdentityOutcome.Abstain : ExactIdentityOutcome.Admissible, exact.Outcome);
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
    public async Task ManualCorrectionMakesNoTransportCalls()
    {
        var result = await MovieEvidenceCollector.CollectAsync(Title, Context with { HasManualCorrection = true }, ["fr-FR"],
            (_, _, _, _, _) => throw new InvalidOperationException("Protected search"),
            (_, _) => throw new InvalidOperationException("Protected history"),
            default);
        Assert.Equal("protected", result.Failure);
        Assert.Equal(0, result.Search.Counters.SearchRequests);
        Assert.Empty(result.Histories);
    }

    private static TmdbClient.SearchResult Film(int id) => new(id, "Alpha", "Alpha", null, "movie", 2024, "en");

    private static Task<TmdbClient.VideoMatchingPage?> Page(TmdbClient.SearchResult[] rows) =>
        Task.FromResult<TmdbClient.VideoMatchingPage?>(new(rows, 1, rows.Length));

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
                var count = missingPage ? 21 : 241;
                var rows = Enumerable.Range(1, Math.Min(20, count))
                    .Select(id => new TmdbClient.SearchResult(id, "Alpha", "Alpha", null, "movie", year, "en")).ToArray();
                return Task.FromResult<TmdbClient.VideoMatchingPage?>(new(rows, Math.Max(1, (count+19)/20), count));
            },
            (_, _) => throw new InvalidOperationException("Incomplete search cannot enrich"), default);

        Assert.InRange(requests, 1, 12);
        Assert.Equal(reason, result.Failure);
        Assert.Empty(result.Candidates);
    }
}
