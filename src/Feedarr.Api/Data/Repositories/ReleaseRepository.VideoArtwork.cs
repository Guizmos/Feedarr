using System.Data;
using Dapper;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Posters;

namespace Feedarr.Api.Data.Repositories;

public sealed partial class ReleaseRepository
{
    internal CorroboratedVideoIds ReadVerifiedVideoIds(string provider, string providerId, string type)
    {
        using var conn = _db.Open();
        return ReadVerifiedVideoIds(conn, null, provider, providerId, type);
    }

    private static CorroboratedVideoIds ReadVerifiedVideoIds(
        IDbConnection conn, IDbTransaction? tx, string provider, string providerId, string type)
    {
        if (provider is not ("tmdb" or "tvmaze")) return CorroboratedVideoIds.Empty;
        var evidence = conn.Query<(string? Imdb, int? Tvdb)>("""
            SELECT DISTINCT imdb_id, tvdb_id FROM media_entities
            WHERE ext_provider=@provider AND ext_provider_id=@providerId AND ext_snapshot_version=1 AND tmdb_media_type=@type
              AND (manual_match_provider IS NULL OR (manual_match_provider=@provider AND manual_match_id=@providerId
                 AND manual_match_type IN (@type, CASE @type WHEN 'tv' THEN 'series' ELSE @type END)))
              AND (imdb_id IS NOT NULL OR tvdb_id IS NOT NULL)
            """, new { provider, providerId, type }, tx);
        return evidence.Aggregate(CorroboratedVideoIds.Empty, (proof, row) => proof.Merge(CorroboratedVideoIds.From(row.Imdb, row.Tvdb)));
    }

    internal IReadOnlyList<long> GetSupplementalVideoPosterDonors(long releaseId, string provider, string providerId, string type)
    {
        using var conn = _db.Open();
        return conn.Query<long>("""
            SELECT r.id FROM releases r JOIN media_entities e ON e.id=r.entity_id
            WHERE r.id<>@releaseId AND e.ext_provider=@provider AND e.ext_provider_id=@providerId
                AND e.tmdb_media_type=@type AND e.ext_snapshot_version=1 AND e.manual_match_provider IS NULL
                AND r.poster_provider IN ('thetvdb','omdb') AND r.poster_file IS NOT NULL
            ORDER BY r.poster_updated_at_ts DESC, r.id DESC LIMIT 8
            """, new { releaseId, provider, providerId, type }).ToArray();
    }

    private static void PersistCorroboratedVideoIds(IDbConnection conn, IDbTransaction tx, long id, CorroboratedVideoIds? proof)
    {
        if (proof is not { HasProof: true }) return;
        conn.Execute("""
            UPDATE media_entities SET imdb_id=COALESCE(@Imdb,imdb_id), tvdb_id=COALESCE(@Tvdb,tvdb_id)
            WHERE id=(SELECT entity_id FROM releases WHERE id=@id)
              AND (@Imdb IS NULL OR imdb_id IS NULL OR imdb_id=@Imdb)
              AND (@Tvdb IS NULL OR tvdb_id IS NULL OR tvdb_id=@Tvdb);
            UPDATE releases SET tvdb_id=COALESCE(@Tvdb,tvdb_id) WHERE id=@id
              AND (@Tvdb IS NULL OR tvdb_id IS NULL OR tvdb_id=@Tvdb)
              AND NOT EXISTS (SELECT 1 FROM media_entities e WHERE e.id=releases.entity_id
                AND ((@Imdb IS NOT NULL AND e.imdb_id IS NOT @Imdb) OR (@Tvdb IS NOT NULL AND e.tvdb_id IS NOT @Tvdb)));
            """, new { id, proof.Imdb, proof.Tvdb }, tx);
    }

    internal sealed record SupplementalPosterProvenance(string Provider, string ProviderId, string Hash);
}
