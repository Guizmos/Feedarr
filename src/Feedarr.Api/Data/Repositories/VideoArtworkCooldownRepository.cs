using Dapper;

namespace Feedarr.Api.Data.Repositories;

public sealed class VideoArtworkCooldownRepository(Db db, TimeProvider time)
{
    internal string? Read(string identity, string provider, string lookup)
    {
        using var conn = db.Open();
        return conn.ExecuteScalar<string>("""
            SELECT outcome FROM video_artwork_cooldown
            WHERE identity_key=@identity AND artwork_provider=@provider AND lookup_key=@lookup AND retry_after_ts>@now
            """, new { identity, provider, lookup, now = time.GetUtcNow().ToUnixTimeSeconds() });
    }

    internal void RememberFailure(string identity, string provider, string lookup, string outcome)
    {
        var timeNow = time.GetUtcNow();
        var retry = outcome is "absent" or "quota" or "identity_conflict" ? timeNow.AddDays(1) : timeNow.AddHours(1);
        using var conn = db.Open();
        using var tx = conn.BeginTransaction(deferred: false);
        conn.Execute("""
            DELETE FROM video_artwork_cooldown WHERE retry_after_ts<=@now;
            INSERT INTO video_artwork_cooldown(identity_key, artwork_provider, lookup_key, outcome, retry_after_ts)
            VALUES(@identity, @provider, @lookup, @outcome, @retry)
            ON CONFLICT(identity_key, artwork_provider, lookup_key)
            DO UPDATE SET outcome=excluded.outcome, retry_after_ts=excluded.retry_after_ts;
            """, new { identity, provider, lookup, outcome, now = timeNow.ToUnixTimeSeconds(), retry = retry.ToUnixTimeSeconds() }, tx);
        tx.Commit();
    }
}
