using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;
using Feedarr.Api.Services.Tmdb;

namespace Feedarr.Api.Services.Posters;

internal enum IsolatedMatchingEngine { V2, V3 }

public sealed partial class PosterFetchService
{
    // Only the isolated composition may opt into this method. No setting, DI
    // registration, controller or automatic worker enables this entry point.
    internal bool IsolatedV3Allowed { get; init; }
    internal sealed record IsolatedMatchingResult(string Status, SearchIdentity? Identity = null, string? PosterFile = null,
        int DecisionRequests = 0, int ArtworkReads = 0);

    internal Task<IsolatedMatchingResult> FetchIsolatedMatchingAsync(long id, CancellationToken ct,
        IsolatedMatchingEngine engine = IsolatedMatchingEngine.V2) =>
        _matchingOrchestrator.FetchIsolatedAsync(this, id, engine, ct);

    private sealed class AttemptBudget(int limit)
    {
        internal int Limit { get; set; } = limit;
        internal int Used { get; private set; }
        internal int ArtworkReads { get; private set; }
        internal Task<T> Read<T>(Func<Task<T>> read, int cost = 1)
        {
            if (cost > Limit - Used) throw new InvalidDataException("decision-budget-exhausted");
            Used += cost;
            return read();
        }

        // The existing budgets cap discovery and evidence calls. The selected
        // identity may use its mandatory detail and image operations once.
        internal Task<T> Artwork<T>(Func<Task<T>> read)
        {
            if (ArtworkReads >= 3) throw new InvalidDataException("artwork-budget-exhausted");
            ArtworkReads++;
            return read();
        }
    }

    private sealed record SelectedArtwork(SearchIdentity Identity, string? Path, TmdbClient.DetailsResult Details, AnimeEvidence? Anime = null);

    internal async Task<IsolatedMatchingResult> ExecuteIsolatedV3Async(long id, CancellationToken ct)
    {
        if (!IsolatedV3Allowed) return new("isolated-v3-required");
        ct.ThrowIfCancellationRequested();
        using var diagnostics = MatchingAttemptDiagnostics.Begin(id);
        diagnostics.SetStrategy("v3-isolated");
        var attempt = CaptureV3Publication(id);
        if (attempt?.Context is not { } context || context.Queries.Count == 0) return new("routing-or-protection-refused");
        if (context.Queries.Any(query => query.Title.Length is 0 or > 200 || query.Title.Any(char.IsControl)) ||
            Regex.IsMatch(attempt.RawTitle ?? "", @"(?i)(https?://|www\.|@|(?:api[_-]?key|token|passkey|password)\s*[=:]|bearer\s+\S+)"))
            return new("query-unsupported");

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        var token = deadline.Token;
        var budget = new AttemptBudget(context.ExpectedMediaType switch
        {
            SearchMediaType.Movie => VideoSearchCollector.MaximumPages,
            SearchMediaType.Series => TelevisionCandidates.NormalLogicalRequestLimit,
            SearchMediaType.Game => 6 * context.Queries.Select(q => q.Title).Distinct(StringComparer.Ordinal).Count(),
            SearchMediaType.Anime => JikanCandidateAdapter.LogicalRequestLimit,
            SearchMediaType.Audio => 3,
            _ => 2
        });

        IsolatedMatchingResult Result(string status, SearchIdentity? identity = null, string? file = null)
        {
            _logger.LogInformation("Matching V3 isolated releaseId={ReleaseId} result={Result} identity={Identity} decisionOperations={DecisionOperations} artworkReads={ArtworkReads} coverage={Coverage}",
                id, status, identity, budget.Used, budget.ArtworkReads, diagnostics.Coverage);
            return new(status, identity, file, budget.Used, budget.ArtworkReads);
        }

        try
        {
            var reuse = await TryReuseV3Async(attempt, token).ConfigureAwait(false);
            if (reuse.Status == "reused") return Result(reuse.Status, reuse.Identity, reuse.PosterFile);
            if (reuse.Repair is { } repair)
            {
                // Only ID-based materializers can recover a missing local
                // image. For other providers leave the known identity intact.
                if (repair.Identity.Provider is not ("tmdb" or "tvmaze"))
                    return Result(reuse.Status, repair.Identity);
                var fixedPoster = await PublishV3Async(attempt, repair,
                    (identity, cancellation) => MaterializeIsolatedV3Async(identity, null, budget, cancellation), token).ConfigureAwait(false);
                return Result(fixedPoster.Status == "committed" ? "reused-identity-repaired-poster" : fixedPoster.Status,
                    repair.Identity, fixedPoster.PosterFile);
            }
            if (reuse.Status != "no-qualified-donor") return Result(reuse.Status);

            var title = new TitleInterpretation(attempt.RawTitle);
            var reads = new Dictionary<EnrichmentRead, JsonElement?>();
            async Task<JsonElement?> Read(EnrichmentRead operation, CancellationToken cancellation)
            {
                if (reads.TryGetValue(operation, out var captured)) return captured;
                var value = await budget.Read(() => operation.Provider switch
                {
                    "tmdb" when operation.Path.StartsWith("movie/", StringComparison.Ordinal) =>
                        RunTmdbAsync(t => operation.Path.EndsWith("/alternative_titles", StringComparison.Ordinal)
                            ? _tmdb.GetMovieMatchingTitlesAsync(operation.Path.Split('/')[1], t)
                            : _tmdb.GetMoviePriorityEvidenceAsync(operation.Path.Split('?')[0].Split('/')[1], t), cancellation),
                    "tmdb" => RunTmdbAsync(t => _tmdb.GetTelevisionEvidenceAsync(operation.Path, t), cancellation),
                    "tvmaze" => RunTvMazeAsync(t => _tvmaze.GetMatchingEvidenceAsync(operation.Path, t), cancellation),
                    _ => throw new InvalidDataException("unsupported-evidence-provider")
                }).ConfigureAwait(false);
                diagnostics.Response(operation.Provider, value.HasValue ? "evidence_read" : "evidence_unavailable");
                reads.Add(operation, value);
                return value;
            }

            IsolatedPool pool;
            try { pool = await CollectIsolatedV3Async(attempt, title, context, budget, Read, token).ConfigureAwait(false); }
            catch (InvalidDataException e) when (e.Message != "decision-budget-exhausted")
            {
                return Result(e.Data["IgdbCoverageReason"] as string ?? "collection-invalid-or-incomplete");
            }
            catch (HttpRequestException) { return Result("collection-unavailable"); }
            catch (JsonException) { return Result("collection-invalid-or-incomplete"); }
            if (pool.Failure is not null) return Result(pool.Failure);
            diagnostics.Collection(context.ExpectedMediaType.ToString(), "complete", budget.Used);
            var (decision, reason) = pool.Admission is { } admitted ? (admitted, admitted.Reason) :
                await QualifiedV3Publication.AdjudicateAsync(attempt, pool.Rows, true, budget.Used,
                    reads, Read, token, pool.Premieres, pool.Histories).ConfigureAwait(false);
            if (decision is null) return Result(reason);
            var observedArtwork = pool.Artwork.Where(a => a.Identity == decision.Identity).Distinct().ToArray();
            if (observedArtwork.Length > 1) return Result("conflicting-artwork-observations");
            var published = await PublishV3Async(attempt, decision, (identity, cancellation) =>
                MaterializeIsolatedV3Async(identity, observedArtwork.SingleOrDefault(), budget, cancellation), token).ConfigureAwait(false);
            return Result(published.Status, decision.Identity, published.PosterFile);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Result("attempt-timeout"); }
        catch (InvalidDataException error) when (error.Message is "decision-budget-exhausted" or "artwork-budget-exhausted" or "conflicting-provider-records")
        {
            return Result(error.Message);
        }
    }

    private sealed record IsolatedPool(ProviderSearchCandidate[] Rows, SelectedArtwork[] Artwork, string? Failure = null,
        IReadOnlyList<ExactPremiereEvidence>? Premieres = null, IReadOnlyList<MovieHistoryObservation>? Histories = null,
        QualifiedV3Publication? Admission = null);

    private async Task<IsolatedPool> CollectIsolatedV3Async(V3PublicationAttempt attempt, TitleInterpretation title,
        CandidateRankingContext context, AttemptBudget budget,
        Func<EnrichmentRead, CancellationToken, Task<JsonElement?>> read, CancellationToken ct)
    {
        IsolatedPool Failed(string reason) => new([], [], reason);
        switch (context.ExpectedMediaType)
        {
            case SearchMediaType.Movie:
            {
                var response = await MovieEvidenceCollector.CollectAsync(title, context, _tmdb.VideoMatchingLanguages,
                    (q, locale, page, year, t) => budget.Read(() => RunTmdbAsync(
                        inner => _tmdb.SearchVideoMatchingPageAsync(q, locale, page, "movie", inner, year), t)),
                    (id, t) => read(new("tmdb", $"movie/{id}?append_to_response=alternative_titles,release_dates"), t),
                    (id, t) => read(new("tmdb", $"movie/{id}/alternative_titles"), t), ct).ConfigureAwait(false);
                return response.Complete ? new(response.Candidates, [], Histories: response.Histories) :
                    Failed(response.Search.FailureReason ?? response.EvidenceStatus);
            }
            case SearchMediaType.Series:
            {
                var tvmaze = IsTvmazeEnabled();
                if (!_tmdb.MatchingConfigured && !tvmaze) return Failed("not_evaluable_no_tv_provider");
                ProviderSearchCandidate[] rows = [];
                if (_tmdb.MatchingConfigured)
                {
                    var search = await MovieYearSearchCollector.CollectAsync(context, _tmdb.VideoMatchingLanguages,
                        (q, locale, page, year, t) => budget.Read(() => RunTmdbAsync(inner =>
                            _tmdb.SearchVideoMatchingPageAsync(q, locale, page, "tv", inner, year), t)), ct).ConfigureAwait(false);
                    if (!search.Complete) return Failed(search.FailureReason!);
                    rows = TmdbShadowCandidateAdapter.Project(search.Observed, context);
                }
                var premieres = new List<ExactPremiereEvidence>();
                rows = await TelevisionCandidates.EnrichAsync(context.Queries, context.Category, title.Raw, rows,
                    (provider, path, t) => read(new(provider, path), t), tvmaze, ct, rankingContext: context,
                    configureRequestLimit: limit => budget.Limit = limit, interpretation: title, onPremiere: premieres.Add).ConfigureAwait(false);
                return new(rows, [], Premieres: premieres);
            }
            case SearchMediaType.Game:
            {
                if (!_igdb.MatchingEnabled) return Failed("igdb-not-configured");
                var rows = new List<GameObservation>();
                foreach (var query in context.Queries.Select(q => q.Title).Distinct(StringComparer.Ordinal))
                {
                    var result = await budget.Read(() => RunIgdbAsync(t =>
                        _igdb.ReadExactFirstMatchingCandidatesAsync(query, t), ct), 6).ConfigureAwait(false);
                    if (!result.Complete) return Failed(result.CoverageFailure!);
                    rows.AddRange(result.Candidates);
                }
                return new(rows.Select(r => r.Candidate).ToArray(),
                    rows.Select(r => new SelectedArtwork(r.Candidate.Identity, r.Image, r.Details)).ToArray());
            }
            case SearchMediaType.Anime:
            {
                var rows = await JikanCandidateAdapter.CollectAsync(title.Raw, context,
                    (path, t) => budget.Read(() => RunOthersAsync(inner => _jikan.ReadMatchingAsync(path, inner), t)), ct).ConfigureAwait(false);
                return new(rows.Select(r => r.Candidate).ToArray(), rows.Select(r => ReadAnimeArtwork(r)).ToArray());
            }
            case SearchMediaType.Audio:
            {
                if (string.IsNullOrWhiteSpace(context.AudioArtist) || !_theAudioDb.MatchingEnabled && !_musicBrainz.MatchingEnabled)
                    return Failed("audio-collection-unavailable");
                var rows = new List<AudioObservation>();
                var query = context.Queries[0].Title;
                if (_theAudioDb.MatchingEnabled) rows.AddRange(await budget.Read(() => RunOthersAsync(
                    t => _theAudioDb.CollectMatchingAsync(query, context.AudioArtist, t), ct), 2).ConfigureAwait(false));
                if (_musicBrainz.MatchingEnabled) rows.AddRange(await budget.Read(() => RunOthersAsync(
                    t => _musicBrainz.CollectMatchingAsync(query, context.AudioArtist, t), ct)).ConfigureAwait(false));
                return new(rows.Select(r => r.Candidate).ToArray(),
                    rows.Select(r => new SelectedArtwork(r.Candidate.Identity, r.Image, r.Details)).ToArray());
            }
            case SearchMediaType.Book or SearchMediaType.Comic:
            {
                var query = context.Queries[0].Title;
                var rows = new List<PrintObservation>();
                QualifiedV3Publication? admission = null;
                if (context.ExpectedMediaType == SearchMediaType.Comic)
                {
                    var body = await budget.Read(() => RunOthersAsync(t => _comicVine.ReadMatchingAsync(query, null, null, t), ct)).ConfigureAwait(false);
                    if (body is null) return Failed("print-collection-unavailable");
                    rows.AddRange(PrintCandidateAdapter.ComicVine(body.Value));
                }
                else
                {
                    var google = await budget.Read(() => RunOthersAsync(t =>
                        _googleBooks.ReadMatchingAsync(query, context.PrintIsbn, context.PrintAuthor, t), ct)).ConfigureAwait(false);
                    if (google is null) return Failed("print-collection-unavailable");
                    rows.AddRange(PrintCandidateAdapter.Google(google.Value));
                    (admission, _) = await QualifiedV3Publication.AdjudicateAsync(attempt, rows.Select(r => r.Candidate).ToArray(),
                        true, budget.Used, new Dictionary<EnrichmentRead, JsonElement?>(), null, ct, null, null).ConfigureAwait(false);
                    if (admission is null)
                    {
                        var library = await budget.Read(() => RunOthersAsync(t =>
                            _openLibrary.ReadMatchingAsync(query, context.PrintIsbn, context.PrintAuthor, t), ct)).ConfigureAwait(false);
                        if (library is null) return Failed("print-collection-unavailable");
                        rows.AddRange(PrintCandidateAdapter.OpenLibrary(library.Value, context.PrintIsbn is not null));
                    }
                }
                return new(rows.Select(r => r.Candidate).ToArray(),
                    rows.Select(r => new SelectedArtwork(r.Candidate.Identity, r.Image, r.Details)).ToArray(), Admission: admission);
            }
            default: return Failed("unsupported-family");
        }
    }
}
