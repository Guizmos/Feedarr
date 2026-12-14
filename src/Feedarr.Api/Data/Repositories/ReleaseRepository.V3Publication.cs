using System.Data;
using Dapper;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;

namespace Feedarr.Api.Data.Repositories;

public sealed partial class ReleaseRepository
{
    internal sealed record V3PublicationCommit(ReleaseForPoster Snapshot, SearchIdentity Identity, string Hash,
        CancellationToken Cancellation, V3ReuseDonor? Donor = null, bool RepairArtwork = false);

    internal void ValidateV3Publication(ReleaseForPoster snapshot)
    {
        using var matching = BeginMatching(snapshot);
        using var conn = _db.Open();
        using var tx = conn.BeginTransaction(deferred: true);
        var releaseOnly = ValidateV3Publication(conn, tx, snapshot.Id, snapshot);
        ValidateMatching(conn, tx, snapshot.Id, releaseOnly: releaseOnly);
    }

    internal void PublishV3RssArtwork(ReleaseForPoster snapshot, string file, string hash, CancellationToken ct)
    {
        using var matching = BeginMatching(snapshot);
        using var conn = _db.Open();
        using var tx = conn.BeginTransaction(deferred: false);
        ValidateV3Publication(conn, tx, snapshot.Id, snapshot);
        ValidateMatching(conn, tx, snapshot.Id, releaseOnly: true);
        ct.ThrowIfCancellationRequested();
        conn.Execute("""
            UPDATE releases SET poster_file=@file, poster_hash=@hash, poster_size='rss-unconfirmed',
                poster_updated_at_ts=unixepoch(), poster_last_attempt_ts=unixepoch(), poster_last_error=NULL
            WHERE id=@Id
            """, new { snapshot.Id, file, hash }, tx);
        tx.Commit();
    }

    private static bool ValidateV3Publication(IDbConnection conn, IDbTransaction tx, long id, ReleaseForPoster snapshot)
    {
        if (id != snapshot.Id) throw new StaleMatchException();
        var siblings = conn.ExecuteScalar<string?>("""
            SELECT COALESCE((
                SELECT group_concat(id) FROM (
                    SELECT sibling.id FROM releases sibling
                    WHERE sibling.entity_id=r.entity_id AND sibling.id<>r.id
                    ORDER BY sibling.id LIMIT 33
                )
            ), '') FROM releases r JOIN sources s ON s.id=r.source_id
              LEFT JOIN media_entities e ON e.id=r.entity_id
              WHERE r.id=@Id AND r.source_id=@SourceId AND r.guid=@ReleaseGuid
                AND s.enabled=1
                AND r.title_clean IS @TitleClean AND r.year IS @Year
                AND r.raw_json IS @PublicationRawJson AND (s.source_kind='rss') IS @IsDirectRss
                AND r.media_type IS @PublicationRawMediaType
                AND COALESCE(r.title_manual_override,0)=0
                AND e.manual_match_provider IS NULL AND e.manual_match_id IS NULL AND e.manual_match_type IS NULL
                AND COALESCE(r.tmdb_id,0)=0 AND COALESCE(e.tmdb_id,0)=0
                AND COALESCE(r.tvdb_id,0)=0 AND COALESCE(e.tvdb_id,0)=0
                AND COALESCE(e.imdb_id,'')='' AND COALESCE(e.request_tmdb_id,0)=0
                AND COALESCE(r.ext_provider,'')='' AND COALESCE(e.ext_provider,'')=''
                AND COALESCE(r.ext_provider_id,'')='' AND COALESCE(e.ext_provider_id,'')=''
                AND r.ext_snapshot_version IS NULL AND e.ext_snapshot_version IS NULL
                AND e.poster_file IS NULL
                AND (r.poster_file IS NULL AND @PosterFile IS NULL OR
                     r.poster_size='rss-unconfirmed' AND @PosterSize='rss-unconfirmed'
                     AND r.poster_file IS @PosterFile AND r.poster_hash IS @PosterHash)
                AND r.poster_key IS NULL AND e.poster_key IS NULL
                AND r.poster_store_dir IS NULL AND e.poster_store_dir IS NULL
                AND NOT EXISTS (SELECT 1 FROM poster_store_refs p WHERE p.release_id=r.id)
                AND NOT EXISTS (SELECT 1 FROM local_identity_reuse p WHERE p.release_id=r.id)
            ;
            """, new { snapshot.Id, snapshot.SourceId, snapshot.ReleaseGuid, snapshot.TitleClean, snapshot.Year,
                snapshot.PublicationRawJson, snapshot.IsDirectRss, snapshot.PublicationRawMediaType,
                snapshot.PosterFile, snapshot.PosterSize, snapshot.PosterHash }, tx);
        if (siblings is null || siblings != (snapshot.PublicationSiblingIds ?? ""))
            throw new StaleMatchException();
        if (siblings.Length == 0) return false;

        // Incompatible siblings limit publication to the target release. Membership
        // drift still invalidates the snapshot above.
        var ids = siblings.Split(',');
        var scope = V3PublicationProof.ScopeOf(snapshot);
        var routing = V3PublicationProof.RoutingOf(snapshot);
        return ids.Length > 32 || ids.Select(value => long.Parse(value, System.Globalization.CultureInfo.InvariantCulture)).Any(sibling =>
            GetForPoster(conn, tx, sibling, forV3Publication: true) is not { } row ||
            row.ManualTitleOverride || row.ManualMatchProvider is not null || row.ManualMatchId is not null ||
            row.ExtProvider is not null || row.ExtProviderId is not null || row.TmdbId is > 0 || row.TvdbId is > 0 ||
            row.PosterFile is not null || row.PosterPath is not null || row.PosterKey is not null || row.PosterStoreDir is not null ||
            row.PublicationProof is not null || row.ExtSnapshotVersion is not null ||
            V3PublicationProof.ScopeOf(row) != scope || V3PublicationProof.RoutingOf(row) != routing ||
            conn.ExecuteScalar<int>("""
                SELECT EXISTS(SELECT 1 FROM poster_store_refs WHERE release_id=@sibling)
                    OR EXISTS(SELECT 1 FROM local_identity_reuse WHERE release_id=@sibling)
                """, new { sibling }, tx) != 0);
    }
}
