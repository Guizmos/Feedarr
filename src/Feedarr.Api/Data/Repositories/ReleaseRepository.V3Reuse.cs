using System.Data;
using Dapper;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Tmdb;

namespace Feedarr.Api.Data.Repositories;

public sealed partial class ReleaseRepository
{
    internal sealed record V3ReuseDonor(long Id, V3PublicationProof Proof, TmdbClient.DetailsResult Details, string? PosterPath,
        CorroboratedVideoIds ExternalIds)
    {
        internal SearchIdentity Identity => Proof.Identity;
    }

    internal V3ReuseDonor? FindV3Reuse(ReleaseForPoster snapshot, SearchMediaType mediaType)
    {
        using var matching = BeginMatching(snapshot);
        using var conn = _db.Open();
        using var tx = conn.BeginTransaction(deferred: true);
        ValidateMatching(conn, tx, snapshot.Id);
        ValidateV3Publication(conn, tx, snapshot.Id, snapshot);
        return FindV3Reuse(conn, tx, snapshot, mediaType);
    }

    private static V3ReuseDonor? FindV3Reuse(IDbConnection conn, IDbTransaction tx, ReleaseForPoster target, SearchMediaType mediaType)
    {
        const int maximumDonors = 32;
        var ids = conn.Query<long>("""
            SELECT id FROM releases WHERE id<>@Id AND title=@Title COLLATE NOCASE
            ORDER BY id LIMIT @limit;
            """, new { target.Id, target.Title, limit = maximumDonors + 1 }, tx).ToArray();
        if (ids.Length > maximumDonors) return null;

        var scope = V3PublicationProof.ScopeOf(target);
        var type = mediaType switch { SearchMediaType.Movie => "movie", SearchMediaType.Series => "tv", _ => null };
        var known = new HashSet<(string?, string?, string?)>();
        V3ReuseDonor? eligible = null;
        foreach (var id in ids)
        {
            var row = GetForPoster(conn, tx, id, forV3Publication: true)!;
            if (V3PublicationProof.ScopeOf(row) != scope || !LocalIdentityReuse.Corroborates(target, row, sameHash: false))
                continue;
            if (row.ExtProviderId is { Length: > 0 })
                known.Add((row.ExtProvider, row.ExtProviderId, row.TmdbMediaType));
            if (row.TmdbId is > 0 && (row.ExtProvider != "tmdb" || row.ExtProviderId !=
                row.TmdbId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                return null; // An unresolved historical association is not a transferable proof.
            if (row.ManualTitleOverride || row.ManualMatchProvider is not null || row.ManualMatchId is not null ||
                V3PublicationProof.Read(row.PublicationProof) is not { } proof ||
                proof.RootId != row.Id || proof.SourceId != row.SourceId || proof.Guid != row.ReleaseGuid ||
                proof.EntityId != row.EntityId || proof.Revision != row.MatchRevision ||
                proof.Scope != scope || proof.Routing != V3PublicationProof.RoutingOf(row) ||
                proof.Identity.MediaType != mediaType || proof.Identity.Provider != row.ExtProvider ||
                proof.Identity.Id != row.ExtProviderId || row.TmdbMediaType != type || row.ExtSnapshotVersion != 1 ||
                proof.Metadata != V3PublicationProof.MetadataOf(row) || !CorroboratesV3ExternalIds(row) ||
                !IsV3ReuseRoot(conn, tx, row) ||
                !CompatibleV3DonorEntity(conn, tx, row, scope, maximumDonors))
                continue;

            var copiedPosterPath = row.PublicationOwnsFlatReference && row.PosterFile == proof.PosterFile &&
                row.PosterHash == proof.PosterHash && V3PublicationProof.PathOf(row) == proof.PosterPathHash &&
                row.PosterProvider == row.ExtProvider && row.PosterProviderId == row.ExtProviderId
                ? row.PosterPath : null;
            var details = new TmdbClient.DetailsResult(row.ExtTitle, row.ExtOverview, row.ExtTagline, row.ExtGenres,
                row.ExtReleaseDate, row.ExtRuntimeMinutes, row.ExtRating, row.ExtVotes, row.ExtDirectors, row.ExtWriters, row.ExtCast);
            var externalIds = CorroboratedVideoIds.From(row.PublicationEntityImdbId,
                row.PublicationEntityTvdbId ?? row.PublicationReleaseTvdbId);
            var donor = new V3ReuseDonor(row.Id, proof, details, copiedPosterPath, externalIds);
            // Prefer a receipt with an intact database reference. Physical
            // availability is checked independently under the publication lease.
            if (eligible is null || eligible.PosterPath is null && donor.PosterPath is not null)
                eligible = donor;
        }

        return known.Count == 1 ? eligible : null;
    }

    private static bool CorroboratesV3ExternalIds(ReleaseForPoster row)
    {
        var imdb = row.PublicationEntityImdbId;
        var entityTvdb = row.PublicationEntityTvdbId;
        var releaseTvdb = row.PublicationReleaseTvdbId;
        if (imdb is not null && !CorroboratedVideoIds.IsImdb(imdb) ||
            entityTvdb.HasValue && releaseTvdb.HasValue && entityTvdb != releaseTvdb)
            return false;

        // The target has the same interpreted RSS assertions as the donor
        // (ScopeOf). Every supplied ID must have a matching persisted witness.
        var claims = RssMatchingEvidence.Read(row.PublicationRawJson);
        return claims is null || !claims.ConflictingClaims &&
            (claims.TmdbId is not > 0 || claims.TmdbId == row.TmdbId) &&
            (claims.ImdbId is null || claims.ImdbId == imdb) &&
            (claims.TvdbId is not > 0 || claims.TvdbId == entityTvdb);
    }

    private static bool IsV3ReuseRoot(IDbConnection conn, IDbTransaction tx, ReleaseForPoster row) =>
        conn.ExecuteScalar<int>("""
            SELECT EXISTS (
              SELECT 1 FROM releases r LEFT JOIN media_entities e ON e.id=r.entity_id
              WHERE r.id=@Id AND e.id IS NOT NULL AND r.ext_snapshot_version=1 AND r.ext_provider=@ExtProvider
                AND r.ext_provider_id=@ExtProviderId
                AND r.tmdb_id IS @TmdbId AND r.tmdb_media_type IS @TmdbMediaType
                AND e.ext_snapshot_version=1 AND e.ext_provider=r.ext_provider
                  AND e.ext_provider_id=r.ext_provider_id AND e.tmdb_id IS r.tmdb_id AND e.tmdb_media_type IS r.tmdb_media_type
                  AND COALESCE(e.retention_origin,'')<>'manual' AND e.manual_match_type IS NULL
                AND NOT EXISTS (SELECT 1 FROM local_identity_reuse reused WHERE reused.release_id=r.id)
            );
            """, new { row.Id, row.ExtProvider, row.ExtProviderId, row.TmdbId, row.TmdbMediaType }, tx) == 1;

    private static bool CompatibleV3DonorEntity(IDbConnection conn, IDbTransaction tx, ReleaseForPoster root,
        string scope, int maximum)
    {
        var siblings = conn.Query<long>("""
            SELECT id FROM releases WHERE entity_id=@EntityId AND id<>@Id
            ORDER BY id LIMIT @limit;
            """, new { root.EntityId, root.Id, limit = maximum + 1 }, tx).ToArray();
        return siblings.Length <= maximum && siblings.All(id =>
        {
            var sibling = GetForPoster(conn, tx, id, forV3Publication: true)!;
            return !sibling.ManualTitleOverride && sibling.PosterFile?.Contains("-manual", StringComparison.OrdinalIgnoreCase) != true &&
                V3PublicationProof.RoutingOf(sibling) == V3PublicationProof.RoutingOf(root) &&
                V3PublicationProof.ScopeOf(sibling) == scope && conn.ExecuteScalar<int>("""
                    SELECT EXISTS(SELECT 1 FROM releases WHERE id=@id
                      AND (ext_provider IS NULL OR ext_provider=@ExtProvider)
                      AND (ext_provider_id IS NULL OR ext_provider_id=@ExtProviderId)
                      AND (tmdb_id IS NULL OR tmdb_id IS @TmdbId)
                      AND (tvdb_id IS NULL OR tvdb_id IS @TvdbId)
                      AND (tmdb_media_type IS NULL OR tmdb_media_type IS @TmdbMediaType));
                    """, new { id, root.ExtProvider, root.ExtProviderId, root.TmdbId, root.TvdbId, root.TmdbMediaType }, tx) == 1;
        });
    }
}
