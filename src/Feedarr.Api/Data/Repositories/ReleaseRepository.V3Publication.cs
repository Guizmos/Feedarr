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
        ValidateMatching(conn, tx, snapshot.Id);
        ValidateV3Publication(conn, tx, snapshot.Id, snapshot);
    }

    private static void ValidateV3Publication(IDbConnection conn, IDbTransaction tx, long id, ReleaseForPoster snapshot)
    {
        // The legacy writer can propagate metadata and clear posters on every
        // sibling. A release-scoped decision cannot authorise that operation.
        if (id != snapshot.Id || conn.ExecuteScalar<int>("""
            SELECT EXISTS (
              SELECT 1 FROM releases r JOIN sources s ON s.id=r.source_id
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
                AND r.poster_file IS NULL AND e.poster_file IS NULL
                AND r.poster_key IS NULL AND e.poster_key IS NULL
                AND r.poster_store_dir IS NULL AND e.poster_store_dir IS NULL
                AND NOT EXISTS (SELECT 1 FROM poster_store_refs p WHERE p.release_id=r.id)
                AND NOT EXISTS (SELECT 1 FROM local_identity_reuse p WHERE p.release_id=r.id)
                AND NOT EXISTS (SELECT 1 FROM releases sibling WHERE sibling.entity_id=r.entity_id AND sibling.id<>r.id)
            );
            """, new { snapshot.Id, snapshot.SourceId, snapshot.ReleaseGuid, snapshot.TitleClean, snapshot.Year,
                snapshot.PublicationRawJson, snapshot.IsDirectRss, snapshot.PublicationRawMediaType }, tx) == 0)
            throw new StaleMatchException();
    }
}
