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
