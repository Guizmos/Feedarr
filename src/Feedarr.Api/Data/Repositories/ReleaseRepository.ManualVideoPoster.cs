using Dapper;
using Feedarr.Api.Services.Posters;

namespace Feedarr.Api.Data.Repositories;

public sealed partial class ReleaseRepository
{
    internal void PublishManualVideoPoster(ManualVideoPosterCandidate candidate, string file, string hash)
    {
        var id = candidate.Release.Id;
        using var conn = _db.Open();
        using var tx = conn.BeginTransaction(deferred: false);
        ValidateMatching(conn, tx, id);
        var identity = candidate.Canonical;
        if (identity is null)
        {
            // An unlinked release must not silently acquire and reset a different entity
            // that appeared (or already existed) under the same title key.
            if (candidate.Release.EntityId is null && conn.ExecuteScalar<int>("""
                SELECT EXISTS(SELECT 1 FROM releases r JOIN media_entities e
                  ON e.unified_category=r.unified_category AND e.title_clean=r.title_clean
                  AND IFNULL(e.year,-1)=IFNULL(r.year,-1) WHERE r.id=@id)
                """, new { id }, tx) != 0) throw new StaleMatchException();
            SetManualMatchCore(conn, tx, id, candidate.Provider, candidate.Type, candidate.ProviderId);
            AdvanceMatchingSnapshot(conn, tx, id);
        }
        else
        {
            var entity = candidate.Release.EntityId ?? throw new StaleMatchException();
            InvalidateMatchingTitles(conn, tx, entity);
            conn.Execute("""
                UPDATE media_entities SET manual_match_provider=@Provider, manual_match_type=@Type,
                    manual_match_id=@Id, match_revision=@revision, retention_origin='manual'
                WHERE id=@entity
                """, new { identity.Provider, identity.Type, identity.Id, revision = Guid.NewGuid().ToString("N"), entity }, tx);
            AdvanceMatchingSnapshot(conn, tx, id);
        }

        // Treat provenance as artwork only. This writer leaves the canonical metadata and external IDs intact.
        SavePosterCore(conn, tx, id, null, candidate.Image.AbsoluteUri, file, null);
        conn.Execute("""
            UPDATE media_entities SET poster_key=NULL, poster_store_dir=NULL
            WHERE id=(SELECT entity_id FROM releases WHERE id=@id);
            UPDATE releases SET poster_file=@file, poster_path=@image, poster_provider=@provider,
              poster_provider_id=@providerId, poster_updated_at_ts=unixepoch(), poster_last_attempt_ts=unixepoch(),
              poster_hash=@hash, poster_size='manual', poster_lang=NULL, poster_last_error=NULL,
              poster_key=NULL, poster_store_dir=NULL
            WHERE entity_id=(SELECT entity_id FROM releases WHERE id=@id);
            """, new { id, file, image = candidate.Image.AbsoluteUri, provider = candidate.Provider, providerId = candidate.ProviderId, hash }, tx);
        tx.Commit();
    }
}
