using System.Data;
using Dapper;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Tmdb;

namespace Feedarr.Api.Data.Repositories;

public sealed partial class ReleaseRepository
{
    internal sealed record V3ReuseDonor(long Id, V3PublicationProof Proof, TmdbClient.DetailsResult Details, string? PosterPath,
        CorroboratedVideoIds ExternalIds, bool Historical = false)
    {
        internal SearchIdentity Identity => Proof.Identity;
    }

    internal V3ReuseDonor? FindV3Reuse(ReleaseForPoster snapshot, SearchMediaType mediaType)
    {
        using var matching = BeginMatching(snapshot);
        using var conn = _db.Open();
        using var tx = conn.BeginTransaction(deferred: true);
        var releaseOnly = ValidateV3Publication(conn, tx, snapshot.Id, snapshot);
        ValidateMatching(conn, tx, snapshot.Id, releaseOnly: releaseOnly);
        return FindV3Reuse(conn, tx, snapshot, mediaType);
    }

    private static V3ReuseDonor? FindV3Reuse(IDbConnection conn, IDbTransaction tx, ReleaseForPoster target, SearchMediaType mediaType)
    {
        const int maximumDonors = 32;
        var claims = RssMatchingEvidence.Read(target.PublicationRawJson);
        var claimedId = mediaType is SearchMediaType.Movie or SearchMediaType.Series &&
            claims is { ConflictingClaims: false, TmdbId: > 0 }
            ? claims.TmdbId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        var type = mediaType switch { SearchMediaType.Movie => "movie", SearchMediaType.Series => "tv", _ => null };
        var variant = type is null || target.Title is null || claims is
            { ConflictingClaims: true } or { TmdbId: not null } or { ImdbId: not null } or { TvdbId: not null }
            ? null : LocalIdentityReuse.DatedVariant(target.Title, type);
        var arrType = type == "tv" ? "series" : "movie";
        var variantTitle = variant?.Title;
        var variantYear = variant?.Year;
        var normalized = variantTitle is null ? null : TitleNormalizer.NormalizeTitleStrict(variantTitle);
        var arrId = variantTitle is null ? null : conn.QuerySingleOrDefault<int?>("""
            SELECT CASE WHEN COUNT(DISTINCT li.tmdb_id) = 1 THEN MIN(li.tmdb_id) END
            FROM arr_library_items li JOIN arr_applications a ON a.id=li.app_id AND a.is_enabled=1
            WHERE li.type=@arrType AND li.tmdb_id>0 AND
               (li.title_normalized=@normalized OR li.original_title=@variantTitle COLLATE NOCASE OR EXISTS (
                  SELECT 1 FROM arr_alternate_titles t WHERE t.app_id=li.app_id AND t.type=li.type
                      AND t.internal_id=li.internal_id AND t.title_norm=@normalized))
            """, new { arrType, normalized, variantTitle }, tx);
        var ids = conn.Query<(long Id, bool SameHash)>("""
            WITH target_hash AS (
                SELECT lower(info_hash) AS hash FROM releases
                WHERE @video AND id=@Id AND length(info_hash) IN (40,64) AND info_hash NOT GLOB '*[^0-9a-fA-F]*'
            ), candidates AS (
                SELECT id FROM releases WHERE title=@Title COLLATE NOCASE
                UNION
                SELECT id FROM releases WHERE info_hash IS NOT NULL AND lower(info_hash)=(SELECT hash FROM target_hash)
                UNION
                SELECT id FROM releases WHERE tmdb_id=CAST(@claimedId AS INTEGER) AND ext_provider='tmdb' AND ext_provider_id=@claimedId
                  AND poster_file IS NOT NULL AND poster_provider='tmdb' AND poster_hash IS NOT NULL
                  AND NOT EXISTS (SELECT 1 FROM local_identity_reuse WHERE release_id=releases.id)
                UNION
                SELECT id FROM releases WHERE @variantYear IS NOT NULL AND matching_v3_proof IS NOT NULL
                  AND tmdb_media_type=@type AND
                  (tmdb_id=@arrId OR title_clean=@variantTitle OR title_clean=@titleClean)
            )
            SELECT r.id, COALESCE(lower(r.info_hash)=(SELECT hash FROM target_hash),0)
            FROM candidates c JOIN releases r ON r.id=c.id WHERE r.id<>@Id
            ORDER BY r.id LIMIT @limit;
            """, new { target.Id, target.Title, claimedId, video = mediaType is SearchMediaType.Movie or SearchMediaType.Series,
                limit = maximumDonors + 1, type, variantTitle, variantYear, arrId, titleClean = target.TitleClean }, tx).ToArray();
        if (ids.Length == 0 || ids.Length > maximumDonors) return null;

        var scope = V3PublicationProof.ScopeOf(target);
        var routing = V3PublicationProof.RoutingOf(target);
        CorroboratedVideoIds? catalogLinks = null;
        var known = new HashSet<(string?, string?, string?)>();
        V3ReuseDonor? eligible = null;
        foreach (var (id, sameHash) in ids)
        {
            var row = GetForPoster(conn, tx, id, forV3Publication: true)!;
            var donorScope = V3PublicationProof.ScopeOf(row);
            var donorRouting = V3PublicationProof.RoutingOf(row);
            var commonTorrent = sameHash && mediaType is SearchMediaType.Movie or SearchMediaType.Series &&
                donorRouting == routing && row.PublicationRawMediaType == target.PublicationRawMediaType &&
                row.UnifiedCategory == target.UnifiedCategory && row.Year == target.Year &&
                row.Season == target.Season && row.Episode == target.Episode &&
                RssMatchingEvidence.Read(row.PublicationRawJson) == claims;
            var proof = V3PublicationProof.Read(row.PublicationProof);
            var rowLinks = CorroboratedVideoIds.From(row.PublicationEntityImdbId ?? proof?.Imdb,
                row.PublicationEntityTvdbId ?? row.PublicationReleaseTvdbId);
            var identityLinks = rowLinks;
            var alternate = false;
            if (claimedId is not null && row.ExtProvider == "tmdb" && row.ExtProviderId == claimedId &&
                row.TmdbMediaType == type && LocalIdentityReuse.Scope(target) == type && LocalIdentityReuse.Scope(row) == type &&
                target.Title is { Length: > 0 } targetTitle && row.Title is { Length: > 0 } donorTitle &&
                LocalIdentityReuse.EditionScope(targetTitle) == LocalIdentityReuse.EditionScope(donorTitle))
            {
                if (claims!.ImdbId is not null && rowLinks.Imdb is null || claims.TvdbId.HasValue && !rowLinks.Tvdb.HasValue)
                    identityLinks = rowLinks.Merge(catalogLinks ??= ReadVerifiedVideoIds(conn, tx, "tmdb", claimedId, type!));
                var donorClaims = RssMatchingEvidence.Read(row.PublicationRawJson);
                // Matching feed links support compatibility, but unverified links
                // are never copied into the published identity.
                alternate = !identityLinks.Conflict &&
                    (claims.ImdbId is null || claims.ImdbId == identityLinks.Imdb ||
                     identityLinks.Imdb is null && donorClaims is { ConflictingClaims: false } && claims.ImdbId == donorClaims.ImdbId) &&
                    (claims.TvdbId is null || claims.TvdbId == identityLinks.Tvdb ||
                     identityLinks.Tvdb is null && donorClaims is { ConflictingClaims: false } && claims.TvdbId == donorClaims.TvdbId) &&
                    LocalIdentityReuse.CorroboratesVariant(target, row, type!, targetTitle, donorTitle);
            }
            var datedVariant = variant is not null && proof is not null && row.TmdbMediaType == type &&
                LocalIdentityReuse.CorroboratesDatedVariant(target, row, type!, variant,
                    arrId.HasValue && row.TmdbId == arrId);
            if (!alternate && !datedVariant && ((donorScope != scope && !commonTorrent) || !LocalIdentityReuse.Corroborates(target, row, commonTorrent)))
                continue;
            if (row.ExtProviderId is { Length: > 0 })
                known.Add((row.ExtProvider, row.ExtProviderId, row.TmdbMediaType));
            if (row.TmdbId is > 0 && (row.ExtProvider != "tmdb" || row.ExtProviderId !=
                row.TmdbId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                return null; // An unresolved historical association is not a transferable proof.
            var historical = row.PublicationProof is null && row.EntityId.HasValue && alternate &&
                row.PosterFile is { Length: > 0 } && row.PosterHash is { Length: > 0 } &&
                !string.IsNullOrWhiteSpace(row.PosterPath) &&
                (row.PublicationOwnsFlatReference || row.PosterKey == $"tmdb:{type}:{claimedId}" &&
                    row.PosterStoreDir == $"tmdb-{type}-{claimedId}" && conn.ExecuteScalar<int>("""
                        SELECT EXISTS(SELECT 1 FROM poster_store_refs
                                       WHERE release_id=@id AND store_dir=@store)
                        """, new { id, store = row.PosterStoreDir }, tx) != 0);
            if (historical)
                proof = V3PublicationProof.Create(row, row, new("tmdb", mediaType, claimedId!), row.Id, row.PosterFile!, row.PosterHash!);
            if (row.ManualTitleOverride || row.ManualMatchProvider is not null || row.ManualMatchId is not null || row.ManualMatchType is not null ||
                proof is null ||
                proof.RootId != row.Id || proof.SourceId != row.SourceId || proof.Guid != row.ReleaseGuid ||
                proof.EntityId != row.EntityId || proof.Revision != row.MatchRevision ||
                proof.Scope != donorScope || proof.Routing != donorRouting ||
                proof.Identity.MediaType != mediaType || proof.Identity.Provider != row.ExtProvider ||
                proof.Identity.Id != row.ExtProviderId || row.TmdbMediaType != type || row.ExtSnapshotVersion != 1 ||
                proof.Metadata != V3PublicationProof.MetadataOf(row) || !CorroboratesV3ExternalIds(row, alternate ? identityLinks : rowLinks, historical) ||
                !IsV3ReuseRoot(conn, tx, row) ||
                (!alternate && !CompatibleV3DonorEntity(conn, tx, row, donorScope, maximumDonors)))
                continue;

            var copiedPosterPath = (row.PublicationOwnsFlatReference || historical) && row.PosterFile == proof.PosterFile &&
                row.PosterHash == proof.PosterHash && V3PublicationProof.PathOf(row) == proof.PosterPathHash &&
                row.PosterProvider == row.ExtProvider && row.PosterProviderId == row.ExtProviderId
                ? row.PosterPath : null;
            var details = new TmdbClient.DetailsResult(row.ExtTitle, row.ExtOverview, row.ExtTagline, row.ExtGenres,
                row.ExtReleaseDate, row.ExtRuntimeMinutes, row.ExtRating, row.ExtVotes, row.ExtDirectors, row.ExtWriters, row.ExtCast);
            var externalIds = alternate ? identityLinks : rowLinks;
            var donor = new V3ReuseDonor(row.Id, proof, details, copiedPosterPath, externalIds, historical);
            // Prefer a receipt with an intact database reference. Physical
            // availability is checked independently under the publication lease.
            if (eligible is null || eligible.PosterPath is null && donor.PosterPath is not null)
                eligible = donor;
        }

        return known.Count == 1 ? eligible : null;
    }

    private static bool CorroboratesV3ExternalIds(ReleaseForPoster row, CorroboratedVideoIds links, bool historical)
    {
        var entityTvdb = row.PublicationEntityTvdbId;
        var releaseTvdb = row.PublicationReleaseTvdbId;
        if (links.Conflict || row.PublicationEntityImdbId is { } imdb && !CorroboratedVideoIds.IsImdb(imdb) ||
            entityTvdb.HasValue && releaseTvdb.HasValue && entityTvdb != releaseTvdb)
            return false;

        // The target has the same interpreted RSS assertions as the donor
        // (ScopeOf). Every supplied ID must have a matching persisted witness.
        var claims = RssMatchingEvidence.Read(row.PublicationRawJson);
        return claims is null || !claims.ConflictingClaims &&
            (claims.TmdbId is not > 0 || claims.TmdbId == row.TmdbId) &&
            (claims.ImdbId is null || claims.ImdbId == links.Imdb || historical && links.Imdb is null) &&
            (claims.TvdbId is not > 0 || claims.TvdbId == links.Tvdb || historical && links.Tvdb is null);
    }

    private static bool IsV3ReuseRoot(IDbConnection conn, IDbTransaction tx, ReleaseForPoster row) =>
        conn.ExecuteScalar<int>("""
            SELECT EXISTS (
              SELECT 1 FROM releases r LEFT JOIN media_entities e ON e.id=r.entity_id
              WHERE r.id=@Id AND r.ext_snapshot_version=1 AND r.ext_provider=@ExtProvider
                AND r.ext_provider_id=@ExtProviderId
                AND r.tmdb_id IS @TmdbId AND r.tmdb_media_type IS @TmdbMediaType
                AND (r.entity_id IS NULL OR (e.ext_snapshot_version=1 AND e.ext_provider=r.ext_provider
                  AND e.ext_provider_id=r.ext_provider_id AND e.tmdb_id IS r.tmdb_id AND e.tmdb_media_type IS r.tmdb_media_type
                  AND COALESCE(e.retention_origin,'')<>'manual' AND e.manual_match_type IS NULL))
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
