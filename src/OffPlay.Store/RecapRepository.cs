namespace OffPlay.Store;

/// <summary>
/// What a search for an episode's recap found, measured against the episode before it. A search
/// that found nothing is kept too (both times 0), so the work is done once per pair of files.
/// </summary>
public sealed record RecapResult(string FileHash, string PreviousHash, double StartSeconds, double EndSeconds, int FinderVersion)
{
    public bool Found => EndSeconds > StartSeconds;
}

/// <summary>Recaps found at the head of episodes ("Skip recap"), keyed by the file's content hash.</summary>
public sealed class RecapRepository
{
    private readonly MediaDatabase _db;

    public RecapRepository(MediaDatabase db) => _db = db;

    public RecapResult? Get(string fileHash)
        => _db.Query(
                "SELECT file_hash, previous_hash, start_seconds, end_seconds, finder_version FROM recaps WHERE file_hash = @hash",
                row => new RecapResult(row.GetString(0), row.GetString(1), row.GetDouble(2), row.GetDouble(3), row.GetInt32(4)),
                ("@hash", fileHash))
            .FirstOrDefault();

    public void Save(RecapResult result)
        => _db.Execute(
            """
            INSERT INTO recaps (file_hash, previous_hash, start_seconds, end_seconds, finder_version, found_utc)
            VALUES (@hash, @previous, @start, @end, @version, datetime('now'))
            ON CONFLICT(file_hash) DO UPDATE SET
                previous_hash = excluded.previous_hash,
                start_seconds = excluded.start_seconds,
                end_seconds = excluded.end_seconds,
                finder_version = excluded.finder_version,
                found_utc = excluded.found_utc
            """,
            ("@hash", result.FileHash),
            ("@previous", result.PreviousHash),
            ("@start", result.StartSeconds),
            ("@end", result.EndSeconds),
            ("@version", result.FinderVersion));
}
