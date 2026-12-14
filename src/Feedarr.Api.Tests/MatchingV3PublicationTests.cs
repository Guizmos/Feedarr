using System.Security.Cryptography;
using Dapper;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Titles;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace Feedarr.Api.Tests;

public sealed class MatchingV3PublicationTests
{
    private const string Raw = "Alpha (2024).1080p.WEB";
    private static readonly SearchIdentity Movie = new("tmdb", SearchMediaType.Movie, "100");
    private static PosterMatchingContractTestRig Rig() => new(PosterContractScenario.MovieTmdbHit);
    private static long Release(PosterMatchingContractTestRig rig) => rig.CreateRelease(Raw, "Alpha", 2024, UnifiedCategory.Film, "movie");

    private static Task<PosterFetchService.QualifiedV3Publication?> Decide(PosterFetchService.V3PublicationAttempt attempt,
        bool complete = true, int? year = 2024) =>
        PosterFetchService.QualifiedV3Publication.EvaluateAsync(attempt,
            [new(Movie, "Alpha", year, OfficialTitles:
                [new("Alpha", Movie, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)])], complete, default);

    private static PosterFetchService.V3PosterMaterial Material() =>
        new(Movie, new("Alpha", "Official synopsis", null, null, "2024-01-01", null, null, null, null, null, null),
            "/alpha.jpg", PosterTestImage.Create());

    private static Task<PosterFetchService.V3PosterMaterial?> Load(SearchIdentity _, CancellationToken __) =>
        Task.FromResult<PosterFetchService.V3PosterMaterial?>(Material());

    private static Task<PosterFetchService.V3PosterMaterial?> NoLoad(SearchIdentity _, CancellationToken __) =>
        throw new InvalidOperationException("No materialization expected.");

    private static string[] Files(PosterMatchingContractTestRig rig) => Directory.Exists(rig.PostersDirectory)
        ? Directory.GetFiles(rig.PostersDirectory, "*", SearchOption.AllDirectories) : [];

    private static void AssertUnpublished(PosterMatchingContractTestRig rig, long id)
    {
        Assert.Empty(Files(rig));
        var release = rig.GetReleaseForPoster(id)!;
        Assert.Null(release.TmdbId);
        Assert.Null(release.ExtProviderId);
        Assert.Null(release.PosterFile);
        Assert.Null(release.PosterHash);
        using var conn = rig.Database.Open();
        Assert.Equal(0, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM poster_store_refs"));
    }

    [Fact]
    public async Task VerifiedDecisionPublishesOnceAndKeepsItsOwnershipAndDigest()
    {
        using var rig = Rig();
        var id = Release(rig);
        var attempt = rig.Posters.CaptureV3Publication(id)!;
        var decision = await Decide(attempt);
        Assert.NotNull(decision);
        var committed = await rig.Posters.PublishV3Async(attempt, decision, Load, default);
        Assert.Equal("committed", committed.Status);
        Assert.StartsWith("matching-v3-", committed.PosterFile);
        var row = rig.GetReleaseForPoster(id)!;
        Assert.Equal(100, row.TmdbId);
        Assert.Equal("movie", row.TmdbMediaType);
        Assert.Equal(1, row.ExtSnapshotVersion);
        Assert.Equal("Official synopsis", row.ExtOverview);
        Assert.Equal("tmdb", row.PosterProvider);
        Assert.Equal("100", row.PosterProviderId);
        Assert.Equal(committed.PosterFile, row.PosterFile);
        var file = Assert.Single(Files(rig));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))), row.PosterHash, ignoreCase: true);
        Assert.Equal(committed with { Status = "already-committed" },
            await rig.Posters.PublishV3Async(attempt, decision, NoLoad, default));
        Assert.Equal("inadmissible", (await rig.Posters.PublishV3Async(rig.Posters.CaptureV3Publication(id)!, decision, NoLoad, default)).Status);
        File.WriteAllBytes(file, [1]);
        Assert.Equal("stale", (await rig.Posters.PublishV3Async(attempt, decision, NoLoad, default)).Status);
        Assert.Single(Files(rig));
    }

    [Fact]
    public async Task IncompatibleSiblingDoesNotPreventIndependentPublication()
    {
        using var rig = Rig();
        var id = Release(rig);
        var sibling = rig.CreateRelease("Alpha (2005).1080p.WEB", "Alpha", 2005, UnifiedCategory.Film, "movie");
        using var conn = rig.Database.Open();
        var entity = conn.ExecuteScalar<long>("""
            INSERT INTO media_entities(unified_category,title_clean,year,created_at_ts,updated_at_ts)
            VALUES('Film','Alpha',2024,unixepoch(),unixepoch());
            UPDATE releases SET entity_id=last_insert_rowid() WHERE id IN (@id,@sibling);
            SELECT entity_id FROM releases WHERE id=@id;
            """, new { id, sibling });
        var attempt = rig.Posters.CaptureV3Publication(id)!;
        Assert.Equal("no-qualified-donor", (await rig.Posters.TryReuseV3Async(attempt, default)).Status);
        Assert.Equal("committed", (await rig.Posters.PublishV3Async(attempt, await Decide(attempt), Load, default)).Status);
        Assert.Null(rig.GetReleaseForPoster(id)!.EntityId);
        Assert.Equal(100, rig.GetReleaseForPoster(id)!.TmdbId);
        Assert.Equal(entity, rig.GetReleaseForPoster(sibling)!.EntityId);
        Assert.Null(rig.GetReleaseForPoster(sibling)!.TmdbId);
        Assert.Null(rig.GetReleaseForPoster(sibling)!.PosterFile);
    }

    [Fact]
    public async Task IncompleteBlockedOrOutOfScopeDecisionCannotRequestArtwork()
    {
        using var rig = Rig();
        var id = Release(rig);
        var attempt = rig.Posters.CaptureV3Publication(id)!;
        foreach (var refused in new[] { await Decide(attempt, complete: false), await Decide(attempt, year: null) })
        {
            Assert.Null(refused);
            Assert.Equal("inadmissible", (await rig.Posters.PublishV3Async(attempt, refused, NoLoad, default)).Status);
        }
        AssertUnpublished(rig, id);
    }

    [Theory]
    [InlineData("manual")]
    [InlineData("title")]
    [InlineData("delete")]
    [InlineData("reuse-id")]
    [InlineData("sibling")]
    [InlineData("source-disabled")]
    [InlineData("rss-evidence")]
    [InlineData("category-ids")]
    [InlineData("media-type")]
    [InlineData("manual-title")]
    public async Task ChangesDuringRetrievalInvalidateTheSnapshot(string change)
    {
        using var rig = Rig();
        var id = Release(rig);
        if (change == "sibling")
        {
            using var conn = rig.Database.Open();
            conn.Execute("""
                INSERT INTO media_entities(unified_category,title_clean,year,created_at_ts,updated_at_ts)
                VALUES('Film','Alpha',2024,unixepoch(),unixepoch());
                UPDATE releases SET entity_id=last_insert_rowid() WHERE id=@id;
                """, new { id });
        }
        var attempt = rig.Posters.CaptureV3Publication(id)!;
        var result = await rig.Posters.PublishV3Async(attempt, await Decide(attempt), (_, _) =>
        {
            if (change == "manual") rig.Repository.SetManualMatch(id, "tmdb", "movie", "999");
            else
            {
                var sibling = change == "sibling" ? Release(rig) : 0;
                using var conn = rig.Database.Open();
                conn.Execute(change switch
                {
                    "title" => "UPDATE releases SET title_clean='Corrected',year=2023 WHERE id=@id",
                    "delete" => "DELETE FROM releases WHERE id=@id",
                    "reuse-id" => "UPDATE releases SET guid='replacement' WHERE id=@id",
                    "source-disabled" => "UPDATE sources SET enabled=0 WHERE id=(SELECT source_id FROM releases WHERE id=@id)",
                    "rss-evidence" => """UPDATE releases SET raw_json='{"imdbid":"tt1234567"}' WHERE id=@id""",
                    "category-ids" => "UPDATE releases SET category_ids='2040,5040' WHERE id=@id",
                    "media-type" => "UPDATE releases SET media_type='series' WHERE id=@id",
                    "manual-title" => "UPDATE releases SET title_manual_override=1 WHERE id=@id",
                    _ => "UPDATE releases SET entity_id=(SELECT entity_id FROM releases WHERE id=@id) WHERE id=@sibling"
                }, new { id, sibling });
            }
            return Task.FromResult<PosterFetchService.V3PosterMaterial?>(Material());
        }, default);
        Assert.Equal("stale", result.Status);
        Assert.Empty(Files(rig));
        if (change == "manual")
        {
            var current = rig.GetReleaseForPoster(id)!;
            Assert.Equal(999, current.TmdbId);
            Assert.Equal("999", current.ManualMatchId);
            Assert.NotNull(current.MatchRevision);
        }
        else if (change == "delete") Assert.Null(rig.GetReleaseForPoster(id));
        else AssertUnpublished(rig, id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentPublishersCommitOnlyOnePhysicalFile(bool sameAttempt)
    {
        using var rig = Rig();
        var id = Release(rig);
        var first = rig.Posters.CaptureV3Publication(id)!;
        var second = sameAttempt ? first : rig.Posters.CaptureV3Publication(id)!;
        var arrived = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<PosterFetchService.V3PosterMaterial?> Materialize(SearchIdentity _, CancellationToken ct)
        {
            if (Interlocked.Increment(ref arrived) == 2) both.TrySetResult();
            await both.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            return Material();
        }

        var firstDecision = await Decide(first);
        var secondDecision = sameAttempt ? firstDecision : await Decide(second);
        var results = await Task.WhenAll(rig.Posters.PublishV3Async(first, firstDecision, Materialize, default),
            rig.Posters.PublishV3Async(second, secondDecision, Materialize, default));
        var winner = Assert.Single(results, r => r.Status == "committed");
        Assert.Single(results, r => r.Status == (sameAttempt ? "already-committed" : "stale"));
        Assert.Equal(winner.PosterFile, Path.GetFileName(Assert.Single(Files(rig))));
    }

    [Fact]
    public async Task MissingForeignAndFailedArtworkLeaveReleaseUnchanged()
    {
        using var rig = Rig();
        var id = Release(rig);
        var attempt = rig.Posters.CaptureV3Publication(id)!;
        var decision = await Decide(attempt);
        foreach (var material in new[] { null, Material() with { Identity = Movie with { Id = "101" } } })
            Assert.Equal("material-unavailable", (await rig.Posters.PublishV3Async(attempt, decision,
                (_, _) => Task.FromResult(material), default)).Status);
        await Assert.ThrowsAsync<HttpRequestException>(() => rig.Posters.PublishV3Async(attempt, decision,
            (_, _) => throw new HttpRequestException(), default));
        Assert.Equal("artwork-format-rejected", (await rig.Posters.PublishV3Async(attempt, decision,
            (_, _) => Task.FromResult<PosterFetchService.V3PosterMaterial?>(Material() with { Bytes = [0, 1, 2] }), default)).Status);
        AssertUnpublished(rig, id);
    }

    [Fact]
    public async Task StorageAndSQLiteFailuresAreRetryableWithoutPartialState()
    {
        using var rig = Rig();
        var id = Release(rig);
        var attempt = rig.Posters.CaptureV3Publication(id)!;
        var decision = await Decide(attempt);
        if (Directory.Exists(rig.PostersDirectory)) Directory.Delete(rig.PostersDirectory, recursive: true);
        File.WriteAllText(rig.PostersDirectory, "storage fault");
        await Assert.ThrowsAnyAsync<IOException>(() => rig.Posters.PublishV3Async(attempt, decision, Load, default));
        File.Delete(rig.PostersDirectory);
        AssertUnpublished(rig, id);

        using var conn = rig.Database.Open();
        conn.Execute("""
            CREATE TRIGGER reject_v3 BEFORE UPDATE OF poster_hash ON releases
            WHEN NEW.poster_hash IS NOT NULL BEGIN SELECT RAISE(ABORT,'test rollback'); END;
            """);
        await Assert.ThrowsAsync<SqliteException>(() => rig.Posters.PublishV3Async(attempt, decision, Load, default));
        AssertUnpublished(rig, id);
        conn.Execute("DROP TRIGGER reject_v3");
        Assert.Equal("committed", (await rig.Posters.PublishV3Async(attempt, decision, Load, default)).Status);
    }

    [Fact]
    public async Task CancellationBeforeAndDuringPublicationLeavesNoVisibleWrite()
    {
        using var rig = Rig();
        var id = Release(rig);
        var attempt = rig.Posters.CaptureV3Publication(id)!;
        var decision = await Decide(attempt);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rig.Posters.PublishV3Async(attempt, decision, NoLoad, new(true)));

        using var ct = new CancellationTokenSource();
        using var db = rig.Database.Open();
        using var blocker = db.BeginTransaction(deferred: false);
        var publishing = Task.Run(() => rig.Posters.PublishV3Async(attempt, decision, Load, ct.Token));
        await WaitForStagedFile(rig, publishing);
        Assert.Null(rig.Repository.PosterLifecycle.TryEnterCollection());
        ct.Cancel();
        blocker.Rollback();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => publishing);
        AssertUnpublished(rig, id);
    }

    [Fact]
    public async Task CacheResetCannotRemoveAStagedPosterBeforeCommit()
    {
        using var rig = Rig();
        var id = Release(rig);
        var attempt = rig.Posters.CaptureV3Publication(id)!;
        using var conn = rig.Database.Open();
        using var writer = conn.BeginTransaction(deferred: false);
        var decision = await Decide(attempt);
        var publishing = Task.Run(() => rig.Posters.PublishV3Async(attempt, decision, Load, default));
        await WaitForStagedFile(rig, publishing);
        var resetStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reset = Task.Run(() =>
        {
            resetStarted.SetResult();
            return rig.Posters.ClearPosterCache();
        });
        await resetStarted.Task;
        Assert.Single(Files(rig)); // The committed filename is staged but still protected from reset.
        writer.Rollback();
        Assert.Equal("committed", (await publishing).Status);
        Assert.Equal(1, await reset);
        Assert.Empty(Files(rig));
        var row = rig.GetReleaseForPoster(id)!;
        Assert.Equal(100, row.TmdbId);
        Assert.Null(row.PosterFile);
    }

    [Fact]
    public async Task RetentionKeepsAgedReferencesFromDisabledSourcesAndReclaimsOnlyOwnedOrphans()
    {
        using var rig = Rig();
        var id = Release(rig);
        using var conn = rig.Database.Open();
        conn.Execute("""
            INSERT INTO media_entities(unified_category,title_clean,year,created_at_ts,updated_at_ts,match_revision)
            VALUES('Film','Alpha',2024,unixepoch(),unixepoch(),'prior-revision');
            UPDATE releases SET entity_id=last_insert_rowid() WHERE id=@id;
            """, new { id });
        var attempt = rig.Posters.CaptureV3Publication(id)!;
        var receipt = await rig.Posters.PublishV3Async(attempt, await Decide(attempt), Load, default);
        Assert.Equal("committed", receipt.Status);
        Assert.Equal("prior-revision", rig.GetReleaseForPoster(id)!.MatchRevision);
        Assert.Equal(receipt.PosterFile, conn.ExecuteScalar<string>("SELECT poster_file FROM media_entities"));
        var referenced = Path.Combine(rig.PostersDirectory, receipt.PosterFile!);
        var orphan = Path.Combine(rig.PostersDirectory, $"matching-v3-{Guid.NewGuid():N}-{Guid.NewGuid():N}.jpg");
        var unknown = Path.Combine(rig.PostersDirectory, "matching-v3-unknown.jpg");
        File.Copy(referenced, orphan);
        File.Copy(referenced, unknown);
        foreach (var file in new[] { referenced, orphan, unknown })
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-60));
        conn.Execute("UPDATE sources SET enabled=0");

        var retention = new RetentionService(rig.Repository, rig.Posters, new PosterFileStore(),
            NullLogger<RetentionService>.Instance, settings: rig.Settings);
        using (await rig.Repository.PosterLifecycle.EnterPublicationAsync(default))
        {
            var busy = retention.CleanupLegacyPosters();
            Assert.True(busy.PublicationBusy);
            Assert.True(File.Exists(orphan));
        }
        var cleanup = retention.CleanupLegacyPosters();
        Assert.Equal(1, cleanup.PostersDeleted);
        Assert.False(File.Exists(orphan));
        Assert.True(File.Exists(referenced));
        Assert.True(File.Exists(unknown));
    }

    [Fact]
    public async Task ForeignDecisionDoesNotReachMaterializationEvenInTheSameFamily()
    {
        using var rig = Rig();
        var id = Release(rig);
        var origin = rig.Posters.CaptureV3Publication(id)!;
        var other = rig.CreateRelease("Beta (2024).1080p.WEB", "Beta", 2024, UnifiedCategory.Film, "movie");
        var target = rig.Posters.CaptureV3Publication(other)!;
        var decision = await Decide(origin);
        Assert.NotNull(decision);
        Assert.Null(await Decide(target)); // Alpha is not a candidate for the captured Beta context.
        Assert.Equal("inadmissible", (await rig.Posters.PublishV3Async(target, decision, NoLoad, default)).Status);
        AssertUnpublished(rig, other);
    }

    [Fact]
    public async Task AScoringProposalWithMissingFamilyProofCannotIssueACommitCapability()
    {
        using var rig = Rig();
        const string raw = "Alpha (2024)";
        var id = rig.CreateRelease(raw, "Alpha", 2024, UnifiedCategory.Book, "book");
        var attempt = rig.Posters.CaptureV3Publication(id)!;
        var context = Assert.IsType<CandidateRankingContext>(attempt.Context);
        var name = context.Queries[0].Title;
        var book = new SearchIdentity("openlibrary", SearchMediaType.Book, "/works/OL1W");
        ProviderSearchCandidate[] rows = [new(book, name, 2024,
            OfficialTitles: [new(name, book, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)],
            Print: new(book, "work", ["Author"], [], null, null, null, null, null))];
        Assert.Equal(CandidateDecision.Accept, SearchCandidateRanker.RankRaw(context, rows).Decision);
        var qualified = await PosterFetchService.QualifiedV3Publication.EvaluateAsync(attempt, rows, true, default);
        Assert.Null(qualified);
        Assert.Equal("inadmissible", (await rig.Posters.PublishV3Async(attempt, qualified, NoLoad, default)).Status);
        AssertUnpublished(rig, id);
    }

    [Theory]
    [InlineData(UnifiedCategory.Spectacle, "Comedy.Class.Par.Eric.Et.Ramzy.S02.VFF.1080p.WEB.EAC3.5.1.H265-TFA", "2020,102080", "movie", "tv")]
    [InlineData(UnifiedCategory.Spectacle, "Jamel.Comedy.Club.S15.VFF.2160p.WEB.EAC3.2.0.H265-UKDTV", "2020,102080", "movie", "tv")]
    [InlineData(UnifiedCategory.Spectacle, "Kokoriko.2023.VFF.1080p.WEB.EAC3.2.0.x264-MELLOWMAN", "2020", "movie", "movie")]
    [InlineData(UnifiedCategory.Emission, "Journal.2025.11.14.1080p.WEB", "5040", "series", "tv")]
    [InlineData(UnifiedCategory.Spectacle, "Gala.S02", "2020", "movie", null)]
    [InlineData(UnifiedCategory.Spectacle, "Gala.S02.VFF.1080p.WEB.x265-TEAM", "2020,5020", "movie", null)]
    public async Task PublicationUsesTheM2DRouteAndRequiresAnAdmissibleDecision(
        UnifiedCategory category, string raw, string categoryIds, string mediaType, string? expected)
    {
        using var rig = Rig();
        var id = rig.CreateRelease(raw, "Fixture", null, category, mediaType);
        using (var conn = rig.Database.Open())
            conn.Execute("UPDATE releases SET category_ids=@categoryIds WHERE id=@id", new { id, categoryIds });
        var row = rig.GetReleaseForPoster(id)!;
        Assert.Equal(expected, PosterFetchService.ResolveVideoType(row, category));
        var attempt = rig.Posters.CaptureV3Publication(id)!;
        Assert.Equal(expected, attempt.Route!.ProviderSearchType);
        if (expected is null)
        {
            Assert.Null(attempt.Context);
            Assert.Equal("inadmissible", (await rig.Posters.PublishV3Async(attempt,
                await PosterFetchService.QualifiedV3Publication.EvaluateAsync(attempt, [], true, default), NoLoad, default)).Status);
            return;
        }

        var context = Assert.IsType<CandidateRankingContext>(attempt.Context);
        var query = context.Queries[0];
        var identity = Movie with { MediaType = context.ExpectedMediaType };
        var television = expected == "tv" ? new TelevisionEvidence(identity, context.Season.HasValue ? true : null, null,
            context.AirDate, AirDates: context.AirDate is { } date ? [new(identity, date)] : []) : null;
        ProviderSearchCandidate[] pool = [new(identity, query.Title, query.Year,
            Season: context.Season, OfficialTitles: [new(query.Title, identity, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)],
            Television: television)];
        var decision = await PosterFetchService.QualifiedV3Publication.EvaluateAsync(attempt, pool, true, default);
        Assert.NotNull(decision);
        var result = await rig.Posters.PublishV3Async(attempt, decision,
            (_, _) => Task.FromResult<PosterFetchService.V3PosterMaterial?>(Material() with { Identity = identity }), default);
        Assert.Equal("committed", result.Status);
        Assert.Equal(expected, rig.GetReleaseForPoster(id)!.TmdbMediaType);
    }

    [Fact]
    public async Task ReceiptWaitsForFlatResetAndChecksCurrentReferences()
    {
        using var rig = Rig();
        var id = Release(rig);
        var attempt = rig.Posters.CaptureV3Publication(id)!;
        var decision = await Decide(attempt);
        Assert.Equal("committed", (await rig.Posters.PublishV3Async(attempt, decision, Load, default)).Status);
        Task<PosterFetchService.V3PublicationResult> repeat;
        using (await rig.Repository.PosterLifecycle.EnterFlatCacheAsync(default))
        {
            repeat = rig.Posters.PublishV3Async(attempt, decision, NoLoad, default);
            Assert.False(repeat.IsCompleted);
            rig.Repository.ClearAllPosterReferences();
        }
        Assert.Equal("stale", (await repeat).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReceiptRevalidatesAfterReadingTheDigest(bool manual)
    {
        var store = new ReceiptFileStore();
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit, posterFileStore: store);
        var id = Release(rig);
        var attempt = rig.Posters.CaptureV3Publication(id)!;
        var decision = await Decide(attempt);
        Assert.Equal("committed", (await rig.Posters.PublishV3Async(attempt, decision, Load, default)).Status);
        store.OnExists = () =>
        {
            if (manual) rig.Repository.SetManualMatch(id, "tmdb", "movie", "999");
            else
            {
                using var conn = rig.Database.Open();
                conn.Execute("UPDATE releases SET poster_file=NULL WHERE id=@id", new { id });
            }
        };
        Assert.Equal("stale", (await rig.Posters.PublishV3Async(attempt, decision, NoLoad, default)).Status);
        Assert.Null(store.OnExists);
    }

    private sealed class ReceiptFileStore : IPosterFileStore
    {
        internal Action? OnExists { get; set; }
        public bool Exists(string fullPath)
        {
            var action = OnExists;
            OnExists = null;
            action?.Invoke();
            return File.Exists(fullPath);
        }

        public void Delete(string fullPath) => File.Delete(fullPath);
    }

    [Fact]
    public void RetentionRemovesOnlyAgedOwnedInterruptedTemporaryFiles()
    {
        using var rig = Rig();
        Directory.CreateDirectory(rig.PostersDirectory);
        string CreateTemp(string name, bool old)
        {
            var path = Path.Combine(rig.PostersDirectory, name);
            File.WriteAllBytes(path, []);
            if (old) File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-60));
            return path;
        }
        var owned = $"matching-v3-{Guid.NewGuid():N}-{Guid.NewGuid():N}.jpg.tmp";
        var orphan = CreateTemp(owned, true);
        var recent = CreateTemp($"matching-v3-{Guid.NewGuid():N}-{Guid.NewGuid():N}.png.tmp", false);
        var unknown = CreateTemp("unknown.jpg.tmp", true);
        var retention = new RetentionService(rig.Repository, rig.Posters, new PosterFileStore(),
            NullLogger<RetentionService>.Instance, settings: rig.Settings);
        using (rig.Repository.PosterLifecycle.EnterPublication())
        {
            Assert.True(retention.CleanupLegacyPosters().PublicationBusy);
            Assert.True(File.Exists(orphan));
        }
        Assert.Equal(1, retention.CleanupLegacyPosters().PostersDeleted);
        Assert.False(File.Exists(orphan));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(unknown));
    }

    private static async Task WaitForStagedFile(PosterMatchingContractTestRig rig, Task publishing)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!Files(rig).Any(path => !path.EndsWith(".tmp", StringComparison.Ordinal)))
        {
            if (publishing.IsCompleted) await publishing;
            await Task.Delay(10, deadline.Token);
        }
    }
}
