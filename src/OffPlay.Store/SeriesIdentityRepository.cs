namespace OffPlay.Store;

/// <summary>
/// Which series a folder is (QA defect D-15). Manual marks, per-series settings and track memory
/// hang off a series id; before schema v5 that id was the folder's path, so renaming or moving
/// the folder lost them. Now a folder points at an id and so does every file seen in it, and a
/// folder that is not known by its path is recognised by one of its files.
/// </summary>
public sealed class SeriesIdentityRepository
{
    private readonly MediaDatabase _db;

    public SeriesIdentityRepository(MediaDatabase db) => _db = db;

    /// <summary>
    /// The series a folder is already known as, without reading any file: by its path, or by
    /// data an earlier build stored under the path itself. Null for a folder not seen before —
    /// <see cref="Resolve"/> then decides once a file's hash is known.
    /// </summary>
    public string? Find(string folderPath)
    {
        string? id = null;

        _db.RunInTransaction(transaction =>
        {
            id = ScalarString(transaction, "SELECT series_id FROM series_folders WHERE path = @path", ("@path", folderPath));
            if (id is not null)
                return;

            id = FindLegacyId(transaction, folderPath);
            if (id is not null)
                PointFolderAt(transaction, folderPath, id);
        });

        return id;
    }

    /// <summary>
    /// The series for a folder, given the hash of a file in it. A file that already belongs to a
    /// series decides (the folder was renamed, moved or copied); otherwise the folder's own id is
    /// kept; otherwise a new series starts. The folder and the file are remembered either way.
    /// </summary>
    public string Resolve(string folderPath, string fileHash)
    {
        string id = string.Empty;

        _db.RunInTransaction(transaction =>
        {
            id = ScalarString(transaction, "SELECT series_id FROM series_members WHERE file_hash = @hash", ("@hash", fileHash))
                ?? ScalarString(transaction, "SELECT series_id FROM series_folders WHERE path = @path", ("@path", folderPath))
                ?? FindLegacyId(transaction, folderPath)
                ?? "s-" + Guid.NewGuid().ToString("N");

            PointFolderAt(transaction, folderPath, id);
            AddMember(transaction, id, fileHash);
        });

        return id;
    }

    /// <summary>
    /// The series id of a folder that may hold no video of its own: a series' root, above its
    /// season folders. Kept if the folder has one, started otherwise. What is true of the whole
    /// series (its settings) is stored under it, so that it holds in every season.
    /// </summary>
    public string ResolveFolder(string folderPath)
    {
        string id = string.Empty;

        _db.RunInTransaction(transaction =>
        {
            id = ScalarString(transaction, "SELECT series_id FROM series_folders WHERE path = @path", ("@path", folderPath))
                ?? FindLegacyId(transaction, folderPath)
                ?? "s-" + Guid.NewGuid().ToString("N");

            PointFolderAt(transaction, folderPath, id);
        });

        return id;
    }

    /// <summary>Records more files of a series. A file that already belongs to a series stays there.</summary>
    public void AddMembers(string seriesId, IEnumerable<string> fileHashes)
    {
        var hashes = fileHashes.ToList();
        if (hashes.Count == 0)
            return;

        _db.RunInTransaction(transaction =>
        {
            foreach (string hash in hashes)
                AddMember(transaction, seriesId, hash);
        });
    }

    private void PointFolderAt(Microsoft.Data.Sqlite.SqliteTransaction transaction, string folderPath, string seriesId)
        => _db.Execute(
            transaction,
            """
            INSERT INTO series_folders (path, series_id) VALUES (@path, @id)
            ON CONFLICT(path) DO UPDATE SET series_id = excluded.series_id
            """,
            ("@path", folderPath),
            ("@id", seriesId));

    private void AddMember(Microsoft.Data.Sqlite.SqliteTransaction transaction, string seriesId, string fileHash)
        => _db.Execute(
            transaction,
            "INSERT OR IGNORE INTO series_members (file_hash, series_id) VALUES (@hash, @id)",
            ("@hash", fileHash),
            ("@id", seriesId));

    /// <summary>Before schema v5 the folder path was the id: reuse it where something is stored under it.</summary>
    private string? FindLegacyId(Microsoft.Data.Sqlite.SqliteTransaction transaction, string folderPath)
        => ScalarString(
            transaction,
            """
            SELECT series_id FROM series_settings WHERE series_id = @path COLLATE NOCASE
            UNION ALL
            SELECT series_id FROM series_markers WHERE series_id = @path COLLATE NOCASE
            LIMIT 1
            """,
            ("@path", folderPath));

    private string? ScalarString(Microsoft.Data.Sqlite.SqliteTransaction transaction, string sql, params (string Name, object? Value)[] parameters)
        => _db.ExecuteScalar(transaction, sql, parameters) as string;
}
