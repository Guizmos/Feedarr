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
