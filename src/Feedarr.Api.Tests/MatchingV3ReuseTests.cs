using Dapper;
using System.Text.Json;
using Feedarr.Api.Models;
using Feedarr.Api.Services;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Tmdb;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit.Abstractions;

namespace Feedarr.Api.Tests;

public sealed class MatchingV3ReuseTests(ITestOutputHelper output)
{
    private const string Raw = "The.Matrix.(1999).1080p.BluRay";
    private static readonly SearchIdentity Movie = new("tmdb", SearchMediaType.Movie, "100");

    private static long Release(PosterMatchingContractTestRig rig, string raw = Raw, int year = 1999,
        UnifiedCategory category = UnifiedCategory.Film, string media = "movie") =>
        rig.CreateRelease(raw, "The Matrix", year, category, media);

    private static long Attach(PosterMatchingContractTestRig rig, long id)
    {
        using var conn = rig.Database.Open();
        return conn.ExecuteScalar<long>("""
            INSERT INTO media_entities(unified_category,title_clean,year,created_at_ts,updated_at_ts,retention_origin)
            VALUES('Film',@key,1999,unixepoch(),unixepoch(),'automatic');
            UPDATE releases SET entity_id=last_insert_rowid() WHERE id=@id;
            SELECT entity_id FROM releases WHERE id=@id;
            """, new { id, key = $"entity-{id}" });
    }

    private static async Task<(long Id, string File)> Root(PosterMatchingContractTestRig rig,
        CorroboratedVideoIds? ids = null, RssMatchingEvidence? claims = null)
    {
        var id = Release(rig);
        Attach(rig, id);
        if (claims is not null) WriteClaims(rig, id, claims);
        var attempt = rig.Posters.CaptureV3Publication(id)!;
        ProviderSearchCandidate[] rows = [new(Movie, "The Matrix", 1999, OfficialTitles:
            [new("The Matrix", Movie, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)],
            OfficialOverviews: claims?.Synopsis is { } synopsis ? [synopsis] : null)];
        var proof = await PosterFetchService.QualifiedV3Publication.EvaluateAsync(attempt, rows, true, default);
        Assert.NotNull(proof);
        var result = await rig.Posters.PublishV3Async(attempt, proof, (_, _) =>
            Task.FromResult<PosterFetchService.V3PosterMaterial?>(new(Movie,
                new TmdbClient.DetailsResult("The Matrix", "Synopsis", null, null, "1999-03-31", null, null, null, null, null, null)
                    { ExternalIds = ids },
                "/matrix.jpg", PosterTestImage.Create())), default);
        Assert.Equal("committed", result.Status);
        return (id, result.PosterFile!);
    }

    private static void WriteClaims(PosterMatchingContractTestRig rig, long id, RssMatchingEvidence claims)
    {
        using var conn = rig.Database.Open();
        conn.Execute("UPDATE releases SET raw_json=@raw WHERE id=@id", new { id, raw = JsonSerializer.Serialize(claims) });
    }

    [Theory]
    [InlineData("imdb")]
    [InlineData("tvdb")]
    [InlineData("release-tvdb")]
    [InlineData("rss-unverified")]
    [InlineData("unclaimed-imdb")]
    [InlineData("unclaimed-tvdb")]
    public async Task ExternalIdentityDriftOrUnverifiedRssClaimsRefuseReuse(string change)
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit);
        var claims = new RssMatchingEvidence(1, 100, 550, "tt1234567",
            "A young cartographer leaves a remote harbour to trace forgotten railways, returning years later with evidence that the valley's disputed borders conceal a network of abandoned stations and a village erased from the official maps.");
        var withClaims = !change.StartsWith("unclaimed-", StringComparison.Ordinal);
        var donor = await Root(rig, change == "rss-unverified" ? null : new("tt1234567", 550), withClaims ? claims : null);
        var target = Release(rig);
        if (withClaims) WriteClaims(rig, target, claims);
        using var conn = rig.Database.Open();
        if (change != "rss-unverified")
        {
            conn.Execute(change switch
            {
                "imdb" or "unclaimed-imdb" => "UPDATE media_entities SET imdb_id='tt7654321' WHERE id=(SELECT entity_id FROM releases WHERE id=@id)",
                "tvdb" or "unclaimed-tvdb" => """
                    UPDATE media_entities SET tvdb_id=551 WHERE id=(SELECT entity_id FROM releases WHERE id=@id);
                    UPDATE releases SET tvdb_id=551 WHERE id=@id;
                    """,
                _ => "UPDATE releases SET tvdb_id=551 WHERE id=@id"
            }, new { id = donor.Id });
        }
        Assert.Equal(100, rig.GetReleaseForPoster(donor.Id)!.TmdbId);
        Assert.Equal("no-qualified-donor", (await Reuse(rig, target)).Status);
        Assert.Null(rig.GetReleaseForPoster(target)!.PosterFile);
    }

    [Fact]
    public async Task DifferentVideoReleaseTitlesReuseOnlyWithTheSameTorrentAndScope()
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit);
        var donor = await Root(rig);
        var target = Release(rig, "The.Matrix.(1999).2160p.BluRay");
        var incompatible = Release(rig, "The.Matrix.(1999).Extended.2160p.BluRay");
        using (var conn = rig.Database.Open())
            conn.Execute("UPDATE releases SET info_hash=@hash WHERE id IN (@donor,@target,@incompatible)",
                new { hash = new string('a', 40), donor = donor.Id, target, incompatible });

        Assert.Equal("no-qualified-donor", (await Reuse(rig, incompatible)).Status);
        var reused = await Reuse(rig, target);
        Assert.Equal("reused", reused.Status);
        Assert.Equal(donor.File, reused.PosterFile);
        Assert.Empty(rig.TmdbSearchRequests);
        Assert.Null(rig.GetReleaseForPoster(incompatible)!.PosterFile);
    }

    [Theory]
    [InlineData("Alpha.(2024).S01E02.1080p.WEB", true)]
    [InlineData("Alpha.(2008).S01E02.1080p.WEB", false)]
    [InlineData("Alpha.2025.S01E02.1080p.WEB", true)]
    public void VariantReuseDistinguishesAnExplicitPremiereFromAHypothesis(string raw, bool compatible)
    {
        var target = new ReleaseForPoster { Title = raw };
        var donor = new ReleaseForPoster { Title = "Alpha.S01E02.2160p.WEB", ExtTitle = "Alpha", ExtReleaseDate = "2024-01-01" };
        Assert.Equal(compatible, LocalIdentityReuse.CorroboratesVariant(target, donor, "tv", raw, donor.Title!));
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task DifferentTorrentCanReuseCorroboratedHistoricalArtwork(bool corroborated, bool extended, bool corrupt)
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit);
        var donor = await Root(rig, new("tt1234567", null));
        var target = Release(rig, extended ? "The.Matrix.(1999).Extended.2160p.BluRay" : "The.Matrix.(1999).2160p.BluRay");
        WriteClaims(rig, target, new(1, 100, null, corroborated ? "tt1234567" : "tt7654321", null));
        using var conn = rig.Database.Open();
        conn.Execute("""
            UPDATE releases SET matching_v3_proof=NULL, info_hash=@donorHash,
                poster_key='tmdb:movie:100',poster_store_dir='tmdb-movie-100' WHERE id=@donor;
            UPDATE media_entities SET poster_key='tmdb:movie:100',poster_store_dir='tmdb-movie-100'
                WHERE id=(SELECT entity_id FROM releases WHERE id=@donor);
            UPDATE releases SET info_hash=@targetHash WHERE id=@target;
            """, new { donor = donor.Id, target, donorHash = new string('a', 40), targetHash = new string('b', 40) });
        if (corrupt) File.WriteAllBytes(Path.Combine(rig.PostersDirectory, donor.File), [1]);

        var result = await Reuse(rig, target);
        if (!corroborated || extended)
            Assert.Equal("no-qualified-donor", result.Status);
        else if (corrupt)
            Assert.Equal("qualified-identity-poster-unavailable", result.Status);
        else
        {
            Assert.Equal("reused", result.Status);
            Assert.Equal(donor.File, result.PosterFile);
            Assert.Equal("matching_v3_corroborated_history", conn.ExecuteScalar<string>(
                "SELECT evidence FROM local_identity_reuse WHERE release_id=@target", new { target }));
        }
        Assert.Empty(rig.TmdbSearchRequests);
    }

    [Fact]
    public async Task CorroboratedRssClaimsAllowReuseWithoutCopyingSecondaryIds()
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit);
        var claims = new RssMatchingEvidence(1, 100, 550, "tt1234567",
            "A young cartographer leaves a remote harbour to trace forgotten railways, returning years later with evidence that the valley's disputed borders conceal a network of abandoned stations and a village erased from the official maps.");
        await Root(rig, new("tt1234567", 550), claims);
        var target = Release(rig);
        Attach(rig, target);
        WriteClaims(rig, target, claims);
        Assert.Equal("reused", (await Reuse(rig, target)).Status);
        var row = rig.Repository.GetForV3Publication(target)!;
        Assert.Null(row.PublicationEntityImdbId);
        Assert.Null(row.TvdbId);
    }

    private static Task<PosterFetchService.V3ReuseResult> Reuse(PosterMatchingContractTestRig rig, long id) =>
        rig.Posters.TryReuseV3Async(rig.Posters.CaptureV3Publication(id)!, default);

    [Fact]
    public async Task ReusesOnePhysicalFileWithNoSimulatedProviderTraffic()
    {
        var baselineCalls = 0;
        var baselineSearches = 0;
        using (var baseline = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit, completeTmdbMetadata: true,
            tmdbResponse: (_, _) => { baselineCalls++; return Task.FromResult<HttpResponseMessage?>(null); }))
        {
            var id = Release(baseline);
            Assert.True((await baseline.FetchAsync(id)).Ok);
            Assert.NotEmpty(baseline.TmdbSearchRequests);
            baselineSearches = baseline.TmdbSearchRequests.Count;
        }

        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit,
            tmdbResponse: (_, _) => throw new InvalidOperationException("V3 reuse must not reach transport."));
        var donor = await Root(rig);
        var mtime = File.GetLastWriteTimeUtc(Path.Combine(rig.PostersDirectory, donor.File));
        var idTarget = Release(rig);
        var entity = Attach(rig, idTarget);
        var result = await Reuse(rig, idTarget);
        Assert.Equal("reused", result.Status);
        Assert.Equal(Movie, result.Identity);
        Assert.Equal(donor.File, result.PosterFile);
        var target = rig.GetReleaseForPoster(idTarget)!;
        Assert.Equal(entity, target.EntityId);
        Assert.Equal("Synopsis", target.ExtOverview);
        Assert.Equal(donor.File, Path.GetFileName(Assert.Single(Directory.GetFiles(rig.PostersDirectory))));
        Assert.Equal(mtime, File.GetLastWriteTimeUtc(Path.Combine(rig.PostersDirectory, donor.File)));
        Assert.Empty(rig.TmdbSearchRequests);
        Assert.True(baselineCalls > 0);
        using var conn = rig.Database.Open();
        Assert.Equal(donor.Id, conn.ExecuteScalar<long>("SELECT donor_release_id FROM local_identity_reuse WHERE release_id=@idTarget", new { idTarget }));
        Assert.Equal(0, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM poster_store_refs"));
        output.WriteLine($"Fresh V2 fixture: {baselineSearches} TMDB searches, {baselineCalls} TMDB transport calls. V3 local reuse: 0 searches, 0 transport calls.");
    }

    [Fact]
    public async Task VerifiedDatedFilmVariantReusesAcrossDifferentReleaseTitles()
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit,
            tmdbResponse: (_, _) => throw new InvalidOperationException("V3 reuse must not reach transport."));
        var donor = await Root(rig);
        var target = Release(rig, "The.Matrix.(1999).1080p.BluRay", 1999, UnifiedCategory.Film, "movie");
        Assert.Equal("reused", (await Reuse(rig, target)).Status);
        Assert.Equal(donor.File, rig.GetReleaseForPoster(target)!.PosterFile);
        Assert.Empty(rig.TmdbSearchRequests);
    }

    [Theory]
    [InlineData("The.Matrix.(2003).1080p.BluRay", 2003, UnifiedCategory.Film, "movie")]
    [InlineData(Raw, 2003, UnifiedCategory.Film, "movie")]
    [InlineData("The.Matrix.(1999).Extended.Edition.1080p.BluRay", 1999, UnifiedCategory.Film, "movie")]
    [InlineData("The.Matrix.S02E10.1080p.WEB", 1999, UnifiedCategory.Serie, "series")]
    public async Task SameCleanTitleDoesNotBridgeHomonymsEditionsOrStructures(string raw, int year, UnifiedCategory category, string media)
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit);
        await Root(rig);
        var target = Release(rig, raw, year, category, media);
        Assert.Equal("no-qualified-donor", (await Reuse(rig, target)).Status);
        Assert.Null(rig.GetReleaseForPoster(target)!.PosterFile);
    }

    [Theory]
    [InlineData("legacy")]
    [InlineData("version")]
    [InlineData("revision")]
    [InlineData("routing")]
    [InlineData("type")]
    [InlineData("metadata")]
    [InlineData("conflicting")]
    public async Task UnqualifiedOrInvalidatedHistoryCannotAuthoriseReuse(string reason)
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit);
        var donor = await Root(rig);
        var target = Release(rig);
        using var conn = rig.Database.Open();
        if (reason == "legacy")
            conn.Execute("""
                INSERT INTO poster_matches(fingerprint,media_type,normalized_title,year,ids_json,confidence,
                    match_source,poster_file,created_ts,last_seen_ts)
                VALUES('historical','movie','the matrix',1999,'{"TmdbId":100}',1,'tmdb',@file,unixepoch(),unixepoch());
                """, new { file = donor.File });
        if (reason == "conflicting")
        {
            var historical = Release(rig);
            conn.Execute("UPDATE releases SET tmdb_id=999,tmdb_media_type='movie' WHERE id=@historical", new { historical });
        }
        else conn.Execute(reason switch
        {
            "legacy" => "UPDATE releases SET matching_v3_proof=NULL WHERE id=@id",
            "version" => "UPDATE releases SET matching_v3_proof=json_set(matching_v3_proof,'$.Version',0) WHERE id=@id",
            "revision" => "UPDATE media_entities SET match_revision='user-revision' WHERE id=(SELECT entity_id FROM releases WHERE id=@id)",
            "routing" => "UPDATE releases SET category_ids='5040' WHERE id=@id",
            "type" => """
                UPDATE releases SET tmdb_media_type='tv' WHERE id=@id;
                UPDATE media_entities SET tmdb_media_type='tv' WHERE id=(SELECT entity_id FROM releases WHERE id=@id);
                """,
            _ => "UPDATE media_entities SET ext_title='Unrelated' WHERE id=(SELECT entity_id FROM releases WHERE id=@id)"
        }, new { id = donor.Id });
        Assert.Equal("no-qualified-donor", (await Reuse(rig, target)).Status);
        Assert.Null(rig.GetReleaseForPoster(target)!.TmdbId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingOrCorruptFileDoesNotInvalidateIdentityOrPublishReference(bool missing)
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit);
        var donor = await Root(rig);
        var file = Path.Combine(rig.PostersDirectory, donor.File);
        if (missing) File.Delete(file); else File.WriteAllBytes(file, [1]);
        var target = Release(rig);
        var result = await Reuse(rig, target);
        Assert.Equal("qualified-identity-poster-unavailable", result.Status);
        Assert.Equal(Movie, result.Identity);
        Assert.Null(result.PosterFile);
        Assert.Null(rig.GetReleaseForPoster(target)!.TmdbId);
    }

    [Fact]
    public async Task ChangedArtworkLocatorIsNotCopiedEvenWhenTheFileDigestMatches()
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit);
        var donor = await Root(rig);
        using var conn = rig.Database.Open();
        conn.Execute("UPDATE releases SET poster_path='/other-work.jpg' WHERE id=@id", new { id = donor.Id });
        var target = Release(rig);
        Assert.Equal("qualified-identity-poster-unavailable", (await Reuse(rig, target)).Status);
        Assert.Null(rig.GetReleaseForPoster(target)!.PosterPath);
    }

    [Fact]
    public async Task EpisodeProofTransfersOnlyForTheSameEpisode()
    {
        const string episode = "Alpha.S01E02.1080p.WEB";
        long Episode(PosterMatchingContractTestRig rig, string raw) =>
            rig.CreateRelease(raw, "Alpha", null, UnifiedCategory.Serie, "series");
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.SeriesTvmazeHit);
        var donor = Episode(rig, episode);
        Attach(rig, donor);
        var identity = Movie with { MediaType = SearchMediaType.Series };
        var attempt = rig.Posters.CaptureV3Publication(donor)!;
        ProviderSearchCandidate[] rows = [new(identity, "Alpha", 2024, Season: 1, Episode: 2,
            OfficialTitles: [new("Alpha", identity, ProviderTitleKind.Original, ProviderTitleSource.SearchOriginalTitle)],
            Television: new(identity, true, true, EpisodeIdentity: new(identity, 23, 1, 2)))];
        var decision = await PosterFetchService.QualifiedV3Publication.EvaluateAsync(attempt, rows, true, default);
        Assert.NotNull(decision);
        Assert.Equal("committed", (await rig.Posters.PublishV3Async(attempt, decision, (_, _) =>
            Task.FromResult<PosterFetchService.V3PosterMaterial?>(new(identity,
                new("Alpha", null, null, null, null, null, null, null, null, null, null),
                "/alpha.jpg", PosterTestImage.Create())), default)).Status);
        Assert.Equal("reused", (await Reuse(rig, Episode(rig, episode))).Status);
        Assert.Equal("no-qualified-donor", (await Reuse(rig, Episode(rig, "Alpha.S01E03.1080p.WEB"))).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CorrectionDuringFileCheckWinsOnEitherSide(bool correctDonor)
    {
        var store = new ReuseFileStore();
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit, posterFileStore: store);
        var donor = await Root(rig);
        var target = Release(rig);
        store.OnExists = () => rig.Repository.SetManualMatch(correctDonor ? donor.Id : target, "tmdb", "movie", "999");
        Assert.Equal(correctDonor ? "no-qualified-donor" : "stale", (await Reuse(rig, target)).Status);
        Assert.Null(rig.GetReleaseForPoster(target)!.PosterFile);
        Assert.Equal(999, rig.GetReleaseForPoster(correctDonor ? donor.Id : target)!.TmdbId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyCompatibleDonorSiblingsCanShareAQualifiedRoot(bool compatible)
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit);
        var donor = await Root(rig);
        var entity = rig.GetReleaseForPoster(donor.Id)!.EntityId;
        var sibling = Release(rig, compatible ? Raw : "The.Matrix.(2003).1080p.BluRay");
        using var conn = rig.Database.Open();
        conn.Execute("UPDATE releases SET entity_id=@entity WHERE id=@sibling", new { entity, sibling });
        var target = Release(rig);
        Assert.Equal(compatible ? "reused" : "no-qualified-donor", (await Reuse(rig, target)).Status);
        Assert.Equal(0, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM releases WHERE id=@sibling AND ext_provider_id IS NOT NULL", new { sibling }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IncompatibleSiblingsLimitReuseToTheRelease(bool compatible)
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit);
        await Root(rig);
        var target = Release(rig);
        var entity = Attach(rig, target);
        var sibling = compatible ? Release(rig) : Release(rig, "The.Matrix.(2003).1080p.BluRay");
        using var conn = rig.Database.Open();
        conn.Execute("UPDATE releases SET entity_id=@entity WHERE id=@sibling", new { entity, sibling });
        Assert.Equal("reused", (await Reuse(rig, target)).Status);
        Assert.Equal(100, rig.GetReleaseForPoster(target)!.TmdbId);
        Assert.Equal(compatible ? (long?)entity : null, rig.GetReleaseForPoster(target)!.EntityId);
        if (!compatible)
        {
            Assert.Null(rig.GetReleaseForPoster(sibling)!.TmdbId);
            Assert.Null(rig.GetReleaseForPoster(sibling)!.PosterFile);
            Assert.Equal(entity, rig.GetReleaseForPoster(sibling)!.EntityId);
        }
    }

    [Fact]
    public async Task ReuseProvenanceFailureRollsBackTheTargetWithoutTouchingTheDonor()
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit);
        var donor = await Root(rig);
        var target = Release(rig);
        using var conn = rig.Database.Open();
        conn.Execute("""
            CREATE TRIGGER reject_v3_reuse BEFORE INSERT ON local_identity_reuse
            BEGIN SELECT RAISE(ABORT,'test rollback'); END;
            """);
        await Assert.ThrowsAsync<SqliteException>(() => Reuse(rig, target));
        var row = rig.GetReleaseForPoster(target)!;
        Assert.Null(row.TmdbId);
        Assert.Null(row.PosterFile);
        Assert.Equal(0, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM releases WHERE id=@target AND matching_v3_proof IS NOT NULL", new { target }));
        Assert.Equal(donor.File, rig.GetReleaseForPoster(donor.Id)!.PosterFile);
        Assert.Equal(donor.File, Path.GetFileName(Assert.Single(Directory.GetFiles(rig.PostersDirectory))));
    }

    [Fact]
    public async Task DisabledDonorIsEligibleAndPurgeCannotDeleteAReusedReference()
    {
        var store = new ReuseFileStore();
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit, posterFileStore: store);
        var donor = await Root(rig);
        var target = Release(rig);
        using var conn = rig.Database.Open();
        conn.Execute("""
            INSERT INTO sources(name,enabled,torznab_url,api_key,auth_mode,created_at_ts,updated_at_ts)
            VALUES('disabled donor',0,'http://localhost:999/api','key','query',unixepoch(),unixepoch());
            UPDATE releases SET source_id=last_insert_rowid() WHERE id=@target;
            """, new { target });
        Assert.Equal("stale", (await Reuse(rig, target)).Status);
        // Keep the donor's source binding and invert activation.
        conn.Execute("UPDATE sources SET enabled=CASE id WHEN 1 THEN 0 ELSE 1 END");
        var retention = new RetentionService(rig.Repository, rig.Posters, new PosterFileStore(),
            NullLogger<RetentionService>.Instance, settings: rig.Settings);
        var file = Path.Combine(rig.PostersDirectory, donor.File);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-60));
        store.OnExists = () => Assert.Null(rig.Repository.PosterLifecycle.TryEnterCollection());
        Assert.Equal("reused", (await Reuse(rig, target)).Status);
        var entity = rig.GetReleaseForPoster(donor.Id)!.EntityId;
        conn.Execute("DELETE FROM releases WHERE id=@id; UPDATE media_entities SET poster_file=NULL WHERE id=@entity;",
            new { id = donor.Id, entity });
        Assert.Equal(0, retention.CleanupLegacyPosters().PostersDeleted);
        Assert.True(File.Exists(file));
        Assert.Equal(donor.File, rig.GetReleaseForPoster(target)!.PosterFile);
    }

    [Fact]
    public async Task V2CanReadAReusedReleaseAndCannotPromoteItAsANewDonor()
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit,
            tmdbResponse: (_, _) => throw new InvalidOperationException("An established poster must be usable in V2."));
        var donor = await Root(rig);
        var target = Release(rig);
        Attach(rig, target);
        Assert.Equal("reused", (await Reuse(rig, target)).Status);
        Assert.True((await rig.FetchAsync(target)).Ok);
        Assert.Equal(donor.File, rig.GetReleaseForPoster(target)!.PosterFile);
        using var conn = rig.Database.Open();
        conn.Execute("DELETE FROM releases WHERE id=@id", new { id = donor.Id });
        var fresh = Release(rig);
        Assert.Equal("no-qualified-donor", (await Reuse(rig, fresh)).Status);
        Assert.False(rig.Repository.TryReuseLocalIdentity(fresh).Reused);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task ChangingEitherEntityPreservesTheOtherEntitiesPoster(bool changeDonor, bool manual)
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit);
        var donor = await Root(rig);
        var descendant = Release(rig);
        Attach(rig, descendant);
        Assert.Equal("reused", (await Reuse(rig, descendant)).Status);
        Assert.NotEqual(rig.GetReleaseForPoster(donor.Id)!.EntityId, rig.GetReleaseForPoster(descendant)!.EntityId);
        var changing = changeDonor ? donor.Id : descendant;
        var remaining = changeDonor ? descendant : donor.Id;
        var shared = Path.Combine(rig.PostersDirectory, donor.File);
        var bytes = File.ReadAllBytes(shared);
        File.SetLastWriteTimeUtc(shared, DateTime.UtcNow.AddDays(-60));

        if (manual) rig.Repository.SetManualMatch(changing, "tmdb", "movie", "999");
        const string replacement = "replacement.jpg";
        File.WriteAllBytes(Path.Combine(rig.PostersDirectory, replacement), PosterTestImage.Create());
        rig.Repository.SavePoster(changing, manual ? 999 : 100, "/replacement.jpg", replacement, "movie");
        Assert.Equal(replacement, rig.GetReleaseForPoster(changing)!.PosterFile);
        Assert.Equal(donor.File, rig.GetReleaseForPoster(remaining)!.PosterFile);

        var retention = new RetentionService(rig.Repository, rig.Posters, new PosterFileStore(),
            NullLogger<RetentionService>.Instance, settings: rig.Settings);
        Assert.Equal(0, retention.CleanupLegacyPosters().PostersDeleted);
        Assert.False(rig.Repository.DeleteHistoryPosterIfUnreferenced(donor.File, () => File.Delete(shared)));
        Assert.Equal(bytes, File.ReadAllBytes(shared));
        rig.Repository.SetManualMatch(remaining, "tmdb", "movie", "998");
        Assert.Equal(1, retention.CleanupLegacyPosters().PostersDeleted);
        Assert.False(File.Exists(shared));
    }

    [Fact]
    public async Task ExplicitGlobalClearRemovesTheSharedPosterAndBothReferences()
    {
        using var rig = new PosterMatchingContractTestRig(PosterContractScenario.MovieTmdbHit);
        var donor = await Root(rig);
        var descendant = Release(rig);
        Attach(rig, descendant);
        Assert.Equal("reused", (await Reuse(rig, descendant)).Status);
        Assert.Equal(1, rig.Posters.ClearPosterCache());
        Assert.Empty(Directory.GetFiles(rig.PostersDirectory));
        using var conn = rig.Database.Open();
        Assert.Equal(0, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM media_entities WHERE poster_file IS NOT NULL"));
        foreach (var id in new[] { donor.Id, descendant })
        {
            var row = rig.GetReleaseForPoster(id)!;
            Assert.Null(row.PosterFile);
            Assert.Equal(100, row.TmdbId);
        }
    }

    private sealed class ReuseFileStore : IPosterFileStore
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
}
