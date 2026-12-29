using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Feedarr.Api.Services.Matching;

namespace Feedarr.Api.Tests;

public sealed class IgdbExactFirstTests
{
    private static HttpResponseMessage Reply(string rows, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(rows, Encoding.UTF8, "application/json") };

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CommercialEditionNeedsCoveredParentAndNoSecondPlausiblePcEdition(bool rival, bool missingParent)
    {
        const string parent = """{"id":11,"name":"Alpha","platforms":[6],"game_type":{"type":"Main Game"},"first_release_date":1420070400}""";
        const string edition = """{"id":22,"name":"Alpha: Definitive Edition","platforms":[6],"game_type":{"type":"Bundle"},"version_parent":11,"first_release_date":1640995200,"cover":{"url":"//images.igdb.com/igdb/image/upload/t_thumb/example.jpg"}}""";
        const string competitor = """{"id":33,"name":"Alpha Definitive Edition","game_type":{"type":"Bundle"}}""";
        var requests = new List<string>();
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.GameIgdbHit,
            igdbResponse: async (req, ct) =>
            {
                if (req.RequestUri!.Host != "api.igdb.com") return null;
                var body = await req.Content!.ReadAsStringAsync(ct);
                requests.Add(body);
                if (body.StartsWith("where id = (11)", StringComparison.Ordinal))
                    return Reply(missingParent ? "[]" : $"[{parent}]");
                if (!body.StartsWith("where name", StringComparison.Ordinal) || !body.EndsWith("offset 0;", StringComparison.Ordinal))
                    return Reply("[]");
                Assert.Contains("Alpha: Definitive Edition", body);
                return Reply(rival ? $"[{edition},{competitor}]" : $"[{edition}]");
            });
        var context = GameCandidateAdapter.Context("Alpha.Definitive.Edition.(2015)");
        var result = await rig.Igdb.ReadExactFirstMatchingCandidatesAsync("Alpha", default, _ => true, context, allowEditionScope: true);

        Assert.Equal(1, requests.Count(body => body.StartsWith("where id", StringComparison.Ordinal)));
        if (rival || missingParent)
        {
            Assert.Contains(requests, body => body.StartsWith("search", StringComparison.Ordinal));
            if (missingParent) Assert.Equal("related_identity_not_covered", result.CoverageFailure);
            else Assert.Contains(result.Candidates, row => row.Candidate.Identity.Id == "33");
        }
        else
        {
            Assert.Equal(4, requests.Count);
            var winner = Assert.Single(result.Candidates).Candidate;
            Assert.Equal("22", winner.Identity.Id);
            Assert.Equal(2022, winner.Year);
            Assert.Equal(2015, winner.Game?.CommercialOriginalYear);
            Assert.Equal(2015, GameRivalScope.YearForComparison(context, winner, 2015));
            Assert.Equal(2022, GameRivalScope.YearForComparison(context, winner, 2022));
            Assert.Equal(2022, GameRivalScope.YearForComparison(context with { ConfirmedYear = 2015 }, winner, 2015));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RelevanceRecheckAllowsOnlyPermutationsOfUnchangedRecords(bool unchanged)
    {
        const string first = """{"id":1,"name":"Alpha","platforms":[6]}""";
        const string second = """{"id":2,"name":"Beta","platforms":[6]}""";
        var count = 0;
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.GameIgdbHit,
            igdbResponse: (req, _) => Task.FromResult<HttpResponseMessage?>(req.RequestUri!.Host != "api.igdb.com" ? null :
                ++count switch
                {
                    1 => Reply($"[{first},{second}]"),
                    2 => Reply("[]"),
                    _ => Reply($"[{(unchanged ? second : second.Replace("[6]", "[48]", StringComparison.Ordinal))},{first}]")
                }));

        if (unchanged)
            Assert.Equal(2, (await rig.Igdb.ReadMatchingCandidatesAsync("Alpha", default)).GetArrayLength());
        else
            Assert.Equal("window_changed", (await Assert.ThrowsAsync<InvalidDataException>(() =>
                rig.Igdb.ReadMatchingCandidatesAsync("Alpha", default))).Data["IgdbCoverageReason"]);
        Assert.Equal(3, count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task UnclosedRelevanceWindowNeedsClosedObservedSpellingWithoutRivals(bool rival, bool consoleOnly)
    {
        var item = $$$"""{"id":1,"name":"Who Goes There?","platforms":[{{{(consoleOnly ? 48 : 6)}}}],"game_type":{"type":"Main Game"},"cover":{"url":"//images.igdb.com/igdb/image/upload/t_thumb/example.jpg"}}""";
        const string second = """{"id":2,"name":"Who Goes There","platforms":[6],"game_type":{"type":"Main Game"}}""";
        var requests = 0;
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.GameIgdbHit,
            igdbResponse: async (req, ct) =>
            {
                if (req.RequestUri!.Host != "api.igdb.com") return null;
                requests++;
                var body = await req.Content!.ReadAsStringAsync(ct);
                if (body.StartsWith("search", StringComparison.Ordinal))
                    return Reply(rival ? $"[{item},{second}]" : $"[{item}]");
                if (body.Contains("Who Goes There?", StringComparison.Ordinal) && body.EndsWith("offset 0;", StringComparison.Ordinal))
                    return Reply($"[{item}]");
                return Reply("[]");
            });
        var result = await rig.Igdb.ReadExactFirstMatchingCandidatesAsync("Who Goes There", default, _ => true,
            GameCandidateAdapter.Context("Who Goes There"));

        if (rival || consoleOnly)
        {
            Assert.Equal("terminal_probe_nonempty", result.CoverageFailure);
            Assert.Empty(result.Candidates);
            Assert.Equal(3, requests);
        }
        else
        {
            Assert.True(result.Complete);
            Assert.Equal("1", Assert.Single(result.Candidates).Candidate.Identity.Id);
            Assert.Equal(6, requests);
        }
    }

    [Fact]
    public async Task SuppliedApostropheVariantsShareOneExactWindowAndCache()
    {
        const string real = """{"id":289433,"name":"Don't Fret","platforms":[6]}""";
        var requests = new List<string>();
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.GameIgdbHit,
            igdbResponse: async (request, ct) =>
            {
                if (request.RequestUri!.Host != "api.igdb.com") return null;
                var body = await request.Content!.ReadAsStringAsync(ct);
                requests.Add(body);
                if (body.Contains("""name ~ "Dont Fret" """.TrimEnd(), StringComparison.Ordinal)) return Reply("[]");
                Assert.Contains("""name ~ "Don't Fret" | alternative_names.name ~ "Don't Fret" """.TrimEnd(), body);
                Assert.Contains("""name ~ "Don’t Fret" | alternative_names.name ~ "Don’t Fret" """.TrimEnd(), body);
                return Reply(body.Contains("offset 0;", StringComparison.Ordinal) ? $"[{real}]" : "[]");
            });

        Assert.Equal(1, (await rig.Igdb.ReadExactMatchingCandidatesAsync("Don’t Fret", default)).GetArrayLength());
        Assert.Equal(1, (await rig.Igdb.ReadExactMatchingCandidatesAsync("Don't Fret", default)).GetArrayLength());
        Assert.Equal(3, requests.Count);
        Assert.Equal(0, (await rig.Igdb.ReadExactMatchingCandidatesAsync("Dont Fret", default)).GetArrayLength());
        Assert.Equal(4, requests.Count);
        Assert.DoesNotContain("'", requests[^1]);
        Assert.DoesNotContain("’", requests[^1]);
    }

    [Fact]
    public async Task QuotedApostropheVariantsPreserveEscapingAndDoNotWarmTheV2BroadCache()
    {
        const string title = """Don't "Look" \ Back""";
        const string variant = """Don’t "Look" \ Back""";
        const string escaped = """Don't \"Look\" \\ Back""";
        const string escapedVariant = """Don’t \"Look\" \\ Back""";
        var requests = new List<string>();
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.GameIgdbHit,
            igdbResponse: async (request, ct) =>
            {
                if (request.RequestUri!.Host != "api.igdb.com") return null;
                var body = await request.Content!.ReadAsStringAsync(ct);
                requests.Add(body);
                return Reply(body.Contains("offset 0;", StringComparison.Ordinal) ? """[{"id":1,"name":"Alpha"}]""" : "[]");
            });

        await rig.Igdb.ReadExactMatchingCandidatesAsync(title, default);
        await rig.Igdb.ReadExactMatchingCandidatesAsync(variant, default);
        Assert.Equal(3, requests.Count);
        Assert.All(requests, body =>
        {
            Assert.StartsWith($"where name ~ \"{escaped}\" | alternative_names.name ~ \"{escaped}\" | name ~ \"{escapedVariant}\" | alternative_names.name ~ \"{escapedVariant}\"; sort id asc;", body);
            Assert.Contains("limit 101;", body);
        });

        await rig.Igdb.ReadMatchingCandidatesAsync($" {title} ", default);
        await rig.Igdb.ReadMatchingCandidatesAsync(title, default);
        Assert.Equal(6, requests.Count);
        Assert.All(requests.Skip(3), body =>
        {
            Assert.StartsWith($"search \"{escaped}\";", body);
            Assert.DoesNotContain(escapedVariant, body);
            Assert.Contains("limit 101;", body);
        });
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task ExactWindowNeedsStableBroaderCoverage(bool incomplete, bool conflicting, bool missingRelation)
    {
        const string main = """{"id":1,"name":"Alpha","platforms":[6]}""";
        var edition = missingRelation ? """{"id":2,"name":"Alpha Deluxe Edition","platforms":[6],"version_parent":3}""" :
            """{"id":2,"name":"Alpha Deluxe Edition","platforms":[6],"version_parent":1}""";
        const string altered = """{"id":1,"name":"Alpha","platforms":[48]}""";
        var requests = new List<string>();
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.GameIgdbHit,
            igdbResponse: async (request, ct) =>
            {
                if (request.RequestUri!.Host != "api.igdb.com") return null;
                var body = await request.Content!.ReadAsStringAsync(ct);
                requests.Add(body);
                Assert.Contains("limit 101;", body);
                var offset = int.Parse(Regex.Match(body, @"offset (\d+)").Groups[1].Value);
                if (body.StartsWith("where", StringComparison.Ordinal))
                {
                    Assert.StartsWith("""where name ~ "Alpha" | alternative_names.name ~ "Alpha"; sort id asc;""", body);
                    return Reply(offset == 0 ? $"[{main}]" : "[]");
                }
                Assert.StartsWith("""search "Alpha";""", body);
                return Reply(offset == 0 ? $"[{(conflicting ? altered : main)},{edition}]" :
                    incomplete ? $"[{edition}]" : "[]");
            });

        var result = await rig.Igdb.ReadExactFirstMatchingCandidatesAsync("Alpha", default);
        Assert.Equal(1, result.ExactWindow.GetArrayLength());
        Assert.Equal(incomplete ? 5 : 6, requests.Count);
        Assert.Equal(!incomplete && !conflicting && !missingRelation, result.Complete);
        if (result.Complete)
        {
            Assert.Equal(["1", "2"], result.Candidates.Select(row => row.Candidate.Identity.Id).ToArray());
            Assert.Equal("1", Assert.Single(result.Candidates[1].Candidate.Game!.RelatedIdentities).Id);
        }
        else
        {
            Assert.Empty(result.Candidates);
            Assert.Equal(incomplete ? "terminal_probe_nonempty" :
                conflicting ? "conflicting-provider-records" : "related_identity_not_covered", result.CoverageFailure);
        }
        Assert.Empty(rig.RawgSearchRequests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReturnalRequiresAClosedWindowThatIncludesAscension(bool terminalHasMore)
    {
        const string main = """{"id":134584,"name":"Returnal","platforms":[6,167],"game_type":{"type":"Main Game"}}""";
        const string update = """{"id":194788,"name":"Returnal: Ascension","platforms":[6,167],"game_type":{"type":"Update"}}""";
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.GameIgdbHit,
            igdbResponse: async (request, ct) =>
            {
                if (request.RequestUri!.Host != "api.igdb.com") return null;
                var body = await request.Content!.ReadAsStringAsync(ct);
                var offset = int.Parse(Regex.Match(body, @"offset (\d+)").Groups[1].Value);
                if (body.StartsWith("where", StringComparison.Ordinal))
                    return Reply(offset == 0 ? $"[{main}]" : "[]");
                return Reply(offset == 0 ? $"[{main},{update}]" : terminalHasMore ? $"[{update}]" : "[]");
            });

        var result = await rig.Igdb.ReadExactFirstMatchingCandidatesAsync("Returnal", default);
        const string raw = "Returnal-Mephisto";
        var context = GameCandidateAdapter.Context(raw);
        var title = new Feedarr.Api.Services.Titles.TitleInterpretation(raw);
        var evidence = new MatchingEvidenceVector();
        evidence.RecordInput(title, context, result.Complete);
        var rows = result.Candidates.Select(row => row.Candidate).ToArray();
        var ranked = SearchCandidateRanker.RankRaw(context, rows, evidence: evidence);
        var exact = ExactIdentityPolicy.Evaluate(title, context, rows, result.Complete);
        var family = MatchingFamilyPolicy.Decide(title, context, ranked, exact, evidence.Read());

        if (terminalHasMore)
        {
            Assert.Equal("terminal_probe_nonempty", result.CoverageFailure);
            Assert.Equal(CandidateDecision.Ambiguous, family.Decision);
            Assert.Null(family.Identity);
        }
        else
        {
            Assert.Contains(rows, candidate => candidate.Identity.Id == "194788");
            Assert.Equal(CandidateDecision.Accept, family.Decision);
            Assert.Equal("134584", family.Identity?.Id);
        }
    }

    [Theory]
    [InlineData("Cyberpunk 2077", 3)]
    [InlineData("Cyberpunk 2077 Alternate", 6)]
    public async Task IsolatedMainGameRequiresItsPrimaryTitleToStopAfterTheExactWindow(string query, int requestCount)
    {
        const string main = """[{"id":1877,"name":"Cyberpunk 2077","alternative_names":[{"name":"Cyberpunk 2077 Alternate"}],"platforms":[6],"game_type":{"type":"Main Game"},"cover":{"url":"//images.igdb.com/igdb/image/upload/t_thumb/coaih8.jpg"}}]""";
        var requests = new List<string>();
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.GameIgdbHit,
            igdbResponse: async (req, ct) =>
            {
                if (req.RequestUri!.Host != "api.igdb.com") return null;
                var body = await req.Content!.ReadAsStringAsync(ct);
                requests.Add(body);
                return Reply(body.Contains("offset 0;", StringComparison.Ordinal) ? main : "[]");
            });

        var result = await rig.Igdb.ReadExactFirstMatchingCandidatesAsync(query, default, _ => true,
            GameCandidateAdapter.Context(query));

        Assert.True(result.Complete);
        Assert.Equal("1877", Assert.Single(result.Candidates).Candidate.Identity.Id);
        Assert.Equal(requestCount, requests.Count);
        Assert.Equal(3, requests.Count(body => body.StartsWith("where", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task NativeSlugSearchOnlyRunsForValidEmptyWindows()
    {
        var requests = new List<string>();
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.GameIgdbHit,
            igdbResponse: async (req, token) =>
            {
                if (req.RequestUri!.Host != "api.igdb.com") return null;
                var body = await req.Content!.ReadAsStringAsync(token);
                requests.Add(body);
                return Reply(body.StartsWith("where slug = \"dont-fret\";", StringComparison.Ordinal) &&
                    body.EndsWith("offset 0;", StringComparison.Ordinal)
                    ? """[{"id":289433,"name":"Don't Fret","platforms":[6],"game_type":{"type":"Main Game"}}]"""
                    : "[]");
            });
        var result = await rig.Igdb.ReadExactFirstMatchingCandidatesAsync("Dont Fret", default, _ => true);
        Assert.True(result.Complete);
        Assert.Equal("289433", Assert.Single(result.Candidates).Candidate.Identity.Id);
        Assert.Equal(5, requests.Count);
        Assert.StartsWith("where slug", requests[2]);
    }

    [Fact]
    public async Task ExactProviderErrorDoesNotBecomeAnEmptyWindowOrSpendFallbackBudget()
    {
        var requests = 0;
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.GameIgdbHit,
            igdbResponse: (request, _) =>
            {
                if (request.RequestUri!.Host != "api.igdb.com") return Task.FromResult<HttpResponseMessage?>(null);
                requests++;
                return Task.FromResult<HttpResponseMessage?>(Reply("[]", HttpStatusCode.TooManyRequests));
            });
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            rig.Igdb.ReadExactFirstMatchingCandidatesAsync("Alpha", default));
        Assert.Equal("igdb_http_rate_limited", error.Data["IgdbHttpReason"]);
        Assert.Equal(1, requests);
        Assert.Empty(rig.RawgSearchRequests);
    }
}
