using OffPlay.Core.Files;

namespace OffPlay.Store;

/// <summary>Metadata cache for hashed files — display names feed the "Up next" card.</summary>
public sealed class FilesRepository
{
    /// <summary>Every table whose rows belong to one file, by its hash.</summary>
    private static readonly string[] HashKeyedTables =
    [
        "files", "resume_positions", "watched", "markers", "analysis_done", "series_members",
    ];

    private readonly MediaDatabase _db;

    public FilesRepository(MediaDatabase db) => _db = db;

    /// <summary>Registers a file (or refreshes size/name/last-seen). Safe to call repeatedly.</summary>
    public void Upsert(string fileHash, long sizeBytes, string? displayName)
        => _db.Execute(
            """
            INSERT INTO files (file_hash, size_bytes, display_name, first_seen, last_seen)
            VALUES (@hash, @size, @name, datetime('now'), datetime('now'))
            ON CONFLICT(file_hash) DO UPDATE SET
                size_bytes  = excluded.size_bytes,
                display_name = COALESCE(excluded.display_name, files.display_name),
                last_seen   = excluded.last_seen
            """,
            ("@hash", fileHash),
            ("@size", sizeBytes),
            ("@name", displayName));

    public string? GetDisplayName(string fileHash)
        => _db.ExecuteScalar("SELECT display_name FROM files WHERE file_hash = @hash", ("@hash", fileHash)) as string;

    public bool Exists(string fileHash)
        => Convert.ToInt64(_db.ExecuteScalar(
            "SELECT COUNT(*) FROM files WHERE file_hash = @hash", ("@hash", fileHash))) > 0;

    /// <summary>
    /// The file's content hash. Reading 10 MiB of every episode each time a folder is opened is
    /// slow on a hard disk or a share, so the hash is remembered per path and reused while the
    /// file's size and modified time are unchanged.
    ///
    /// A hash remembered by an earlier build (<c>v1-</c>) is replaced by the current one the first
    /// time its file is seen again, and everything stored under the old hash — resume position,
    /// watched state, markers, analysis stamps — moves with it.
    /// </summary>
    public string GetOrComputeHash(string path) => GetOrComputeHash(path, precomputedHash: null);

    /// <summary>
    /// As <see cref="GetOrComputeHash(string)"/>, with the hash already computed by the caller
    /// (<see cref="FileHasher.ComputeHash(string)"/>) when <see cref="TryGetKnownHash"/> had none:
    /// a caller that shares one connection between threads can then read the file without
    /// holding the connection meanwhile.
    /// </summary>
    public string GetOrComputeHash(string path, string? precomputedHash)
    {
        var info = new FileInfo(path);
        long size = info.Length;
        long modified = info.LastWriteTimeUtc.Ticks;
        string fullPath = info.FullName;

        string? known = KnownHash(fullPath, size, modified);
        if (known is not null && known.StartsWith(FileHasher.CurrentPrefix, StringComparison.Ordinal))
            return known;

        string hash = precomputedHash ?? FileHasher.ComputeHash(fullPath);

        // A store written by v0.3.0 has the old hashes but no paths for them: look for this file
        // under its old hash, only where a file of exactly this size was stored that way.
        string? earlier = known ?? FindLegacyHash(fullPath, size);

        _db.RunInTransaction(transaction =>
        {
            if (earlier is not null && earlier != hash)
                MoveRows(transaction, earlier, hash); // same file as before, only the hash format changed

            _db.Execute(
                transaction,
                """
                INSERT INTO file_paths (path, size_bytes, modified_ticks, file_hash)
                VALUES (@path, @size, @modified, @hash)
                ON CONFLICT(path) DO UPDATE SET
                    size_bytes     = excluded.size_bytes,
                    modified_ticks = excluded.modified_ticks,
                    file_hash      = excluded.file_hash
                """,
                ("@path", fullPath), ("@size", size), ("@modified", modified), ("@hash", hash));
        });

        return hash;
    }

    /// <summary>
    /// The current-format hash remembered for this path while its size and modified time are
    /// unchanged; null when the file has to be read (<see cref="FileHasher.ComputeHash(string)"/>).
    /// </summary>
    public string? TryGetKnownHash(string path)
    {
        var info = new FileInfo(path);
        string? known = KnownHash(info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
        return known is not null && known.StartsWith(FileHasher.CurrentPrefix, StringComparison.Ordinal) ? known : null;
    }

    private string? KnownHash(string fullPath, long size, long modified)
        => _db.ExecuteScalar(
            "SELECT file_hash FROM file_paths WHERE path = @path AND size_bytes = @size AND modified_ticks = @modified",
            ("@path", fullPath), ("@size", size), ("@modified", modified)) as string;

    /// <summary>
    /// The file's version 1 hash, when the store holds a file of that size under a version 1 hash
    /// that is this file's; otherwise null. Only a size match costs a second read of the file.
    /// </summary>
    private string? FindLegacyHash(string fullPath, long size)
    {
        bool candidate = Convert.ToInt64(_db.ExecuteScalar(
            "SELECT COUNT(*) FROM files WHERE size_bytes = @size AND file_hash LIKE 'v1-%'",
            ("@size", size))) > 0;
        if (!candidate)
            return null;

        string legacy = FileHasher.ComputeLegacyHash(fullPath);
        return Exists(legacy) ? legacy : null;
    }

    /// <summary>Re-keys one file's rows. Where the new hash already has a row, that row stays and the old one goes.</summary>
    private void MoveRows(Microsoft.Data.Sqlite.SqliteTransaction transaction, string oldHash, string newHash)
    {
        foreach (string table in HashKeyedTables)
        {
            _db.Execute(transaction, $"UPDATE OR IGNORE {table} SET file_hash = @new WHERE file_hash = @old", ("@new", newHash), ("@old", oldHash));
            _db.Execute(transaction, $"DELETE FROM {table} WHERE file_hash = @old", ("@old", oldHash));
        }
    }
}
