using Dapper;

namespace Feedarr.Api.Data.Repositories;

public sealed partial class ReleaseRepository
{
    public sealed record SqliteStorage(long PageCount, long PageSize, long FreelistCount,
        long ReusableBytes, long? DatabaseBytes, long? WalBytes, string? JournalMode);

    internal SqliteStorage ReadSqliteStorage()
    {
        using var conn = OpenHistoryRead();
        using var tx = conn.BeginTransaction(deferred: true);
        var pages = conn.ExecuteScalar<long>("PRAGMA page_count", transaction: tx);
        var size = conn.ExecuteScalar<long>("PRAGMA page_size", transaction: tx);
        var free = conn.ExecuteScalar<long>("PRAGMA freelist_count", transaction: tx);
        var mode = conn.ExecuteScalar<string>("PRAGMA journal_mode", transaction: tx);
        return new(pages, size, free, free * size, Length(_db.DbPath), Length(_db.DbPath + "-wal"), mode);

        static long? Length(string path)
        {
            try { var file = new FileInfo(path); return file.Exists ? file.Length : 0; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }
}
