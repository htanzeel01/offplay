using System.Globalization;

namespace OffPlay.Store;

/// <summary>Watched state ("watched episodes are marked", Phase 1).</summary>
public sealed class WatchedRepository
{
    private readonly MediaDatabase _db;

    public WatchedRepository(MediaDatabase db) => _db = db;

    public void MarkWatched(string fileHash)
        => _db.Execute(
            """
            INSERT INTO watched (file_hash, watched_utc) VALUES (@hash, datetime('now'))
            ON CONFLICT(file_hash) DO UPDATE SET watched_utc = excluded.watched_utc
            """,
            ("@hash", fileHash));

    public void Unmark(string fileHash)
        => _db.Execute("DELETE FROM watched WHERE file_hash = @hash", ("@hash", fileHash));

    public bool IsWatched(string fileHash)
        => Convert.ToInt64(_db.ExecuteScalar(
            "SELECT COUNT(*) FROM watched WHERE file_hash = @hash", ("@hash", fileHash))) > 0;

    /// <summary>When the file was marked watched (SQLite UTC timestamps).</summary>
    public DateTime? GetWatchedUtc(string fileHash)
    {
        var raw = _db.ExecuteScalar("SELECT watched_utc FROM watched WHERE file_hash = @hash", ("@hash", fileHash)) as string;

        return raw is null
            ? null
            : DateTime.Parse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    }
}
