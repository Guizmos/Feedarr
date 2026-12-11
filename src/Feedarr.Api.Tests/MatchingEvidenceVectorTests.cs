using System.Text.Json;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Tests;

public sealed class MatchingEvidenceVectorTests
{
    private static SearchCandidate Query(int? year = null, CandidateYearEvidence yearEvidence = CandidateYearEvidence.None)
        => new("Alpha", year, yearEvidence, SearchCandidateOrigin.Primary);

    private static MatchingEvidenceVector Evaluate(string raw, CandidateRankingContext context,
        ProviderSearchCandidate[] rows, bool complete = true, ExactPremiereEvidence[]? premieres = null)
    {
        var title = new TitleInterpretation(raw);
        var evidence = new MatchingEvidenceVector();
        evidence.RecordInput(title, context, complete);
        var ranked = SearchCandidateRanker.RankRaw(context, rows, evidence: evidence);
        var exact = ExactIdentityPolicy.Evaluate(title, context, rows, complete, premieres: premieres);
        evidence.RecordOutcome(ranked, exact, premieres);
        return evidence;
    }

    [Fact]
    public void StructuredKeysMatchLegacyJsonDeduplicationAndOrder()
    {
        var options = new JsonSerializerOptions
        {
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        };
        var id = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        var other = id with { Id = "10" };
        var firstQuery = Query() with { Title = "Alpha \"été\"\\\n" };
        var secondQuery = firstQuery with { Year = 2024, YearEvidence = CandidateYearEvidence.Hypothesis };

        // Feed both implementations the same observations, including JSON number
        // prefixes where the next character in the legacy key affects ordering.
        var values = new object?[] { null, 1, 10, 100, -1, -10, 1.25, 1.0m, true, "é\\\"\n", id, new { Text = "\t", Value = 1 } };
        var observations =
            (from value in values
             from owner in new SearchIdentity?[] { null, id, other }
             from source in new[] { new EvidenceSource("catalogue", owner), new EvidenceSource("indexer") }
             from query in new[] { null, firstQuery, secondQuery }
             from state in new[] { EvidenceState.Concordant, EvidenceState.Contradictory }
             select (value, owner, source, query, state)).ToArray();
        var legacy = new SortedDictionary<string, MatchingEvidence>(StringComparer.Ordinal);
        var vector = new MatchingEvidenceVector();
        var add = typeof(MatchingEvidenceVector).GetMethod("Add", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .CreateDelegate<Action<EvidenceDimension, string, SearchIdentity?, EvidenceSource, string, EvidenceState, EvidenceReliability, object?, SearchCandidate?>>(vector);
        foreach (var (value, owner, source, query, state) in observations.Reverse().Concat(observations))
        {
            const string scope = "work";
            const string provenance = "ranker-title-comparison";
            var observation = new MatchingEvidence(EvidenceDimension.Title, scope, owner, source, provenance, state,
                EvidenceReliability.Qualified, JsonSerializer.SerializeToElement(value, options), query);
            legacy.TryAdd(JsonSerializer.Serialize(observation, options), observation);
            add(observation.Dimension, scope, owner, source, provenance, state, observation.Reliability, value, query);
        }

        Assert.Equal(legacy.Keys.ToArray(), vector.Read().Select(observation => JsonSerializer.Serialize(observation, options)).ToArray());
    }

    [Fact]
    public void SharedEvaluationMatchesDirectRankingAndExactChecksAcrossQueriesRowsAndPasses()
    {
        var id = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        var episodeQuery = Query() with { Title = "Alpha The Great Escape" };
        var programmeQuery = Query();
        var context = new CandidateRankingContext([episodeQuery, programmeQuery], UnifiedCategory.Serie, SearchMediaType.Series);
        var policy = new CandidateRankingPolicy(ContextualVideoDecision: true);
        var row = new ProviderSearchCandidate(id, "Alpha", 2024, OfficialTitles:
            [new("Alpha", id, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)]);
        var contradiction = row with { Year = 1990 };
        ProviderSearchCandidate[] rows = [row, contradiction];
        var title = new TitleInterpretation("Alpha");
        var evidence = new MatchingEvidenceVector();
        var directEvidence = new MatchingEvidenceVector();
        var evaluations = new OfflineCandidateEvaluations(context, policy, evidence);

        foreach (var candidate in rows)
        for (var index = 0; index < context.Queries.Count; index++)
        {
            var query = context.Queries[index];
            var cached = evaluations.Read(candidate, index);
            var direct = SearchCandidateRanker.Evaluate(context, query, index, candidate, policy, useRawScore: true);
            var legacy = SearchCandidateRanker.Evaluate(context, query, index, candidate, policy);
            Assert.Same(cached, evaluations.Read(candidate, index));
            Assert.Equal(JsonSerializer.Serialize(direct), JsonSerializer.Serialize(cached));
            Assert.Equal(legacy.PositiveReasons.ToArray(), cached.PositiveReasons.ToArray());
            Assert.Equal(legacy.Contradictions.ToArray(), cached.Contradictions.ToArray());
        }
        Assert.NotSame(evaluations.Read(row, 0), evaluations.Read(contradiction, 0));
        Assert.NotEqual(evaluations.Read(row, 0).Contradictions.Count, evaluations.Read(row, 1).Contradictions.Count);
        foreach (var pool in new[] { rows, rows.Reverse().ToArray() })
        {
            var direct = SearchCandidateRanker.RankRaw(context, pool, policy, directEvidence);
            var shared = SearchCandidateRanker.RankRaw(context, pool, policy, evidence, evaluations);
            Assert.Equal(JsonSerializer.Serialize(direct), JsonSerializer.Serialize(shared));
            Assert.Equal(JsonSerializer.Serialize(ExactIdentityPolicy.Evaluate(title, context, pool, true, policy)),
                JsonSerializer.Serialize(ExactIdentityPolicy.Evaluate(title, context, pool, true, policy, evaluations: evaluations)));
        }
        Assert.Equal(JsonSerializer.Serialize(directEvidence.Read()), JsonSerializer.Serialize(evidence.Read()));

        var next = context with { ConfirmedYear = 1990 };
        var nextEvaluation = new OfflineCandidateEvaluations(next, policy, new());
        Assert.Contains(nextEvaluation.Read(row, 1).Contradictions, c => c.IsStrong);
        Assert.DoesNotContain(evaluations.Read(row, 1).Contradictions, c => c.IsStrong);
    }

    [Fact]
    public void MissingContradictedAndConcordantPlatformFactsRemainDistinct()
    {
        var gameId = new SearchIdentity("igdb", SearchMediaType.Game, "1");
        var absentId = gameId with { Id = "2" };
        var wrongId = gameId with { Id = "3" };
        var context = new CandidateRankingContext([Query()], UnifiedCategory.JeuWindows, SearchMediaType.Game, GameEdition: "deluxe");
        var evidence = Evaluate("Alpha Deluxe Edition", context, [
            new(gameId, "Alpha", Game: new(gameId, true, "deluxe", [])),
            new(absentId, "Alpha"),
            new(wrongId, "Alpha", Game: new(wrongId, false, "ultimate", []))
        ], complete: false).Read();

        Assert.Equal(EvidenceState.Concordant, Assert.Single(evidence, e => e.Dimension == EvidenceDimension.Platform && e.Identity == gameId).State);
        Assert.Equal(EvidenceState.Absent, Assert.Single(evidence, e => e.Dimension == EvidenceDimension.Platform && e.Identity == absentId).State);
        Assert.Equal(EvidenceState.Contradictory, Assert.Single(evidence, e => e.Dimension == EvidenceDimension.Platform && e.Identity == wrongId).State);
        Assert.Equal(EvidenceState.Contradictory, Assert.Single(evidence, e => e.Provenance == "game-evidence-edition" && e.Identity == wrongId).State);
        Assert.Equal(EvidenceState.NotEvaluable, Assert.Single(evidence, e => e.Dimension == EvidenceDimension.Coverage).State);
        Assert.Contains(evidence, e => e.Dimension == EvidenceDimension.Contradiction && e.Identity == wrongId &&
            e.Value.GetProperty("Code").GetString() == "pc-platform-mismatch" && e.Value.GetProperty("IsStrong").GetBoolean());
    }

    [Fact]
    public void AliasesAndQueriesShareOneCatalogueRecordAndForeignTitlesAreNotOwned()
    {
        var id = new SearchIdentity("tmdb", SearchMediaType.Movie, "1");
        var foreign = id with { Id = "2" };
        var query = Query(2024, CandidateYearEvidence.Parsed);
        var context = new CandidateRankingContext([query], UnifiedCategory.Film, SearchMediaType.Movie);
        var row = new ProviderSearchCandidate(id, "Alfa", 2024, OfficialTitles: [
            new("Alpha", id, ProviderTitleKind.Alternative, ProviderTitleSource.AlternativeTitlesEndpoint),
            new("Alfa", id, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle),
            new("Foreign title", foreign, ProviderTitleKind.Alternative, ProviderTitleSource.AlternativeTitlesEndpoint)
        ]);
        var original = Evaluate("Alpha (2024)", context, [row]).Read();
        var copies = Evaluate("Alpha (2024)", context with { Queries = [query, query] },
            [row, row with { OfficialTitles = row.OfficialTitles!.Reverse().ToArray() }]).Read();
        Assert.Equal(JsonSerializer.Serialize(original), JsonSerializer.Serialize(copies));
        var titleFacts = original.Where(e => e.Dimension is EvidenceDimension.Title or EvidenceDimension.Similarity && e.Identity == id).ToArray();
        Assert.Single(titleFacts.Select(e => e.Source).Distinct());
        Assert.DoesNotContain(original, e => e.Value.GetRawText().Contains("Foreign title", StringComparison.Ordinal));
        Assert.Contains(titleFacts, e => e.Provenance == "AlternativeTitlesEndpoint" && e.Reliability == EvidenceReliability.Verified);
    }

    [Fact]
    public void DatedRemakeEvidenceIsQueryScopedOnBothSidesOfTheEditionCheck()
    {
        var id = new SearchIdentity("igdb", SearchMediaType.Game, "1");
        var dated = Query(2024, CandidateYearEvidence.Parsed);
        var undated = Query();
        var context = new CandidateRankingContext([undated, dated], UnifiedCategory.JeuWindows, SearchMediaType.Game);
        var remake = new ProviderSearchCandidate(id, "Alpha", 2024, Game: new(id, true, "remake", []));
        var evidence = Evaluate("Alpha", context, [remake]).Read();
        var edition = evidence.Where(e => e.Provenance == "game-evidence-edition").ToArray();
        Assert.Equal(EvidenceState.Contradictory, Assert.Single(edition, e => e.Query == undated).State);
        Assert.Equal(EvidenceState.Observed, Assert.Single(edition, e => e.Query == dated).State);
        Assert.Null(Assert.Single(evidence, e => e.Provenance == "game-evidence-pc").Query);
    }

    [Fact]
    public void HypotheticalYearAndVerifiedExternalLinkCarryDifferentScopeAndReliability()
    {
        var id = new SearchIdentity("tmdb", SearchMediaType.Series, "1");
        var witness = new SearchIdentity("tvmaze", SearchMediaType.Series, "2");
        var claimed = new SearchIdentity("imdb", SearchMediaType.Series, "tt1234567");
        var context = new CandidateRankingContext([Query(2022, CandidateYearEvidence.Hypothesis)], UnifiedCategory.Serie, SearchMediaType.Series);
        var row = new ProviderSearchCandidate(id, "Alpha", 2022, OfficialTitles: [
            new("Alpha", id, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)
        ], KnownExternalIdentities: [witness, claimed, witness], Television: new(id, null, null, CorroboratingIdentity: witness));
        var view = Evaluate("Alpha.2022.INTEGRALE.VFF.1080p.WEBRip", context, [row, row],
            premieres: [new(id, witness, 2022), new(id, witness, 2022)]).Read();
        var year = Assert.Single(view, e => e.Provenance == "candidate-year-comparison");
        Assert.Equal(EvidenceState.NotEvaluable, year.State);
        Assert.Equal(EvidenceReliability.Hypothetical, year.Reliability);
        Assert.Contains(view, e => e.Provenance == "title-interpretation" && e.Dimension == EvidenceDimension.Temporal &&
            e.Value.GetProperty("Interpretations").EnumerateArray().Any(i => i.GetProperty("Role").GetString() == "WorkYearHypothesis"));
        var external = view.Where(e => e.Provenance == "candidate-external-link").ToArray();
        Assert.Equal(2, external.Length);
        Assert.Single(external, e => e.Reliability == EvidenceReliability.Verified);
        var corroboration = Assert.Single(view, e => e.Provenance == "verified-catalogue-link");
        Assert.Equal(new EvidenceSource("catalogue", witness), corroboration.Source);
        Assert.Equal(corroboration.Source, Assert.Single(view, e => e.Provenance == "captured-premiere").Source);
        Assert.Equal(id, corroboration.Identity);
    }

    [Fact]
    public void RssProofIsSeparateFromCatalogueEvidenceAndDoesNotExposeSynopsis()
    {
        const string plot = "A young cartographer leaves a remote harbour to trace forgotten railways, returning years later with evidence that the valley's disputed borders conceal a network of abandoned stations and a village erased from the official maps.";
        var id = new SearchIdentity("tmdb", SearchMediaType.Movie, "1");
        var context = new CandidateRankingContext([Query()], UnifiedCategory.Film, SearchMediaType.Movie,
            RssEvidence: new(1, 1, null, null, plot));
        var row = new ProviderSearchCandidate(id, "Alpha", OfficialOverviews: [plot, plot]);

        var valid = Evaluate("Alpha", context, [row, row]).Read();
        var rss = Assert.Single(valid, e => e.Provenance == "rss-id-and-synopsis");
        Assert.Equal(new EvidenceSource("indexer"), rss.Source);
        Assert.Equal(EvidenceState.Concordant, rss.State);
        Assert.Equal(EvidenceReliability.Verified, rss.Reliability);
        Assert.DoesNotContain(plot, JsonSerializer.Serialize(valid));
        Assert.Contains(Evaluate("Alpha", context, [row with { OfficialOverviews = [] }]).Read(),
            e => e.Provenance == rss.Provenance && e.State == EvidenceState.NotEvaluable);
    }

    [Fact]
    public void StableVectorKeepsSeparateHomonymsAndTheirCollision()
    {
        var a = new SearchIdentity("tmdb", SearchMediaType.Movie, "1");
        var b = a with { Id = "2" };
        var context = new CandidateRankingContext([Query(2024, CandidateYearEvidence.Parsed)], UnifiedCategory.Film, SearchMediaType.Movie);
        ProviderSearchCandidate Movie(SearchIdentity identity, int? year) =>
            new(identity, "Alpha", year, OfficialTitles: [new("Alpha", identity, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)]);
        var rows = new[] { Movie(a, 2024), Movie(b, null) };
        var one = Evaluate("Alpha (2024)", context, rows).Read();
        var two = Evaluate("Alpha (2024)", context, rows.Reverse().ToArray()).Read();
        Assert.Equal(JsonSerializer.Serialize(one), JsonSerializer.Serialize(two));
        Assert.Contains(one, e => e.Identity == a && e.Provenance == "candidate-year-comparison" && e.State == EvidenceState.Concordant);
        Assert.Contains(one, e => e.Identity == b && e.Provenance == "candidate-year-comparison" && e.State == EvidenceState.Absent);
        Assert.Equal(EvidenceState.Contradictory, Assert.Single(one, e => e.Provenance == "exact-outcome").State);
    }

    [Fact]
    public void SpecializedEvidenceStaysScopedToItsRecordAndFamily()
    {
        var music = new SearchIdentity("musicbrainz", SearchMediaType.Audio, "a");
        var comic = new SearchIdentity("openlibrary", SearchMediaType.Comic, "b");
        var anime = new SearchIdentity("jikan", SearchMediaType.Anime, "3");
        var audio = Evaluate("Alpha", new([Query()], UnifiedCategory.Audio, SearchMediaType.Audio, AudioArtist: "Artist", AudioKind: "album"),
            [new(music, "Alpha", Audio: new(music, "Artist", "album", null))]).Read();
        var print = Evaluate("Alpha", new([Query()], UnifiedCategory.Comic, SearchMediaType.Comic, PrintScope: "edition", PrintIsbn: "123"),
            [new(comic, "Alpha", Print: new(comic, "edition", ["Author"], ["123"], null, null, null, null, null))]).Read();
        var animation = Evaluate("Alpha", new([Query()], UnifiedCategory.Anime, SearchMediaType.Anime, AnimeFormat: "TV"),
            [new(anime, "Alpha", Anime: new(anime, "Movie", 1, null, null, false, []))]).Read();
        Assert.Contains(audio, e => e.Provenance == "audio-evidence-artist" && e.State == EvidenceState.Concordant && e.Identity == music);
        Assert.Contains(print, e => e.Provenance == "print-evidence-isbn" && e.State == EvidenceState.Concordant && e.Identity == comic);
        Assert.Contains(animation, e => e.Provenance == "anime-evidence-format" && e.State == EvidenceState.Contradictory && e.Identity == anime);
    }
}
