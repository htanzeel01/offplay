using Microsoft.Data.Sqlite;
using OffPlay.Core.Library;

namespace OffPlay.Store;

/// <summary>A folder the library reads series from.</summary>
/// <param name="Added">True: the viewer added it, and every series below it belongs to the
/// library. False: it came in by playing an episode, and it is that one series.</param>
public sealed record LibraryFolder(string Path, bool Added);

/// <summary>What the store knows about one file: the badge on an episode list.</summary>
public sealed record FileProgress(bool Watched, double ResumeSeconds, double DurationSeconds)
{
    public bool InProgress => ResumeSeconds >= 5 && (DurationSeconds <= 0 || ResumeSeconds < DurationSeconds * 0.95);

    public double Fraction => InProgress && DurationSeconds > 0 ? Math.Clamp(ResumeSeconds / DurationSeconds, 0, 1) : Watched ? 1 : 0;
}

/// <summary>
/// The library (plan Phase 4): the folders the viewer added, the series found in them, and the
/// viewer's progress through each. The series and episode rows are a cache of what the scanner
/// read from disk; progress is joined in live from the resume and watched tables.
/// </summary>
public sealed class LibraryRepository
{
    public const int RecentFilesKept = 40;

    private readonly MediaDatabase _db;

    public LibraryRepository(MediaDatabase db) => _db = db;

    // ----- folders -----

    /// <summary>Adds a folder. One the viewer adds stays "added" even if it is later played from.</summary>
    public void AddFolder(string path, bool added)
        => _db.Execute(
            """
            INSERT INTO library_folders (path, origin, added_utc)
            VALUES (@path, @origin, datetime('now'))
            ON CONFLICT(path) DO UPDATE SET
                origin = CASE WHEN excluded.origin = 'added' THEN 'added' ELSE library_folders.origin END
            """,
            ("@path", Normalize(path)),
            ("@origin", added ? "added" : "played"));

    /// <summary>Takes a folder and everything found in it out of the library. Nothing on disk is touched.</summary>
    public void RemoveFolder(string path)
    {
        string folder = Normalize(path);
        _db.RunInTransaction(transaction =>
        {
            _db.Execute(
                transaction,
                "DELETE FROM library_episodes WHERE series_path IN (SELECT path FROM library_series WHERE folder_path = @folder)",
                ("@folder", folder));
            _db.Execute(transaction, "DELETE FROM library_series WHERE folder_path = @folder", ("@folder", folder));
            _db.Execute(transaction, "DELETE FROM library_folders WHERE path = @folder", ("@folder", folder));
        });
    }

    /// <summary>Drops a folder from the list but leaves its series, for a wider folder to take over.</summary>
    public void ForgetFolder(string path)
        => _db.Execute("DELETE FROM library_folders WHERE path = @folder", ("@folder", Normalize(path)));

    /// <summary>Removes series left without a folder: the last step of a scan.</summary>
    public void DropOrphans()
        => _db.RunInTransaction(transaction =>
        {
            _db.Execute(
                transaction,
                """
                DELETE FROM library_episodes WHERE series_path IN
                    (SELECT path FROM library_series WHERE folder_path NOT IN (SELECT path FROM library_folders))
                """);
            _db.Execute(transaction, "DELETE FROM library_series WHERE folder_path NOT IN (SELECT path FROM library_folders)");
        });

    public IReadOnlyList<LibraryFolder> GetFolders()
        => _db.Query(
            "SELECT path, origin FROM library_folders ORDER BY added_utc, path",
            row => new LibraryFolder(row.GetString(0), row.GetString(1) == "added"));

    /// <summary>True when the folder is in the library, or lies inside a folder the viewer added.</summary>
    public bool Covers(string path)
    {
        string folder = Normalize(path);
        return GetFolders().Any(known =>
            string.Equals(known.Path, folder, StringComparison.OrdinalIgnoreCase)
            || (known.Added && folder.StartsWith(
                known.Path.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)));
    }

    // ----- series -----

    /// <summary>
    /// Stores what a scan of <paramref name="folderPath"/> found, in place of what was there. A
    /// series found again keeps its poster and whether the viewer removed it; one no longer on
    /// disk goes.
    /// </summary>
    public void ReplaceSeries(string folderPath, IReadOnlyList<ScannedSeries> found)
    {
        string folder = Normalize(folderPath);
        _db.RunInTransaction(transaction =>
        {
            var before = new List<string>();
            using (var command = _db.Connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT path FROM library_series WHERE folder_path = @folder";
                command.Parameters.AddWithValue("@folder", folder);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    before.Add(reader.GetString(0));
            }

            var now = new HashSet<string>(found.Select(series => Normalize(series.Path)), StringComparer.OrdinalIgnoreCase);

            foreach (string gone in before.Where(path => !now.Contains(path)))
            {
                _db.Execute(transaction, "DELETE FROM library_episodes WHERE series_path = @series", ("@series", gone));
                _db.Execute(transaction, "DELETE FROM library_series WHERE path = @series", ("@series", gone));
            }

            foreach (var series in found)
            {
                string seriesPath = Normalize(series.Path);

                _db.Execute(
                    transaction,
                    """
                    INSERT INTO library_series (path, folder_path, name, added_utc)
                    VALUES (@path, @folder, @name, datetime('now'))
                    ON CONFLICT(path) DO UPDATE SET
                        folder_path = excluded.folder_path,
                        name        = excluded.name
                    """,
                    ("@path", seriesPath), ("@folder", folder), ("@name", series.Name));

                _db.Execute(transaction, "DELETE FROM library_episodes WHERE series_path = @series", ("@series", seriesPath));

                int ordinal = 0;
                foreach (var season in series.Seasons)
                {
                    foreach (var episode in season.Episodes)
                    {
                        // INSERT OR REPLACE: a file belongs to the series scanned last, never to two.
                        _db.Execute(
                            transaction,
                            """
                            INSERT OR REPLACE INTO library_episodes
                                (path, series_path, season_path, season_name, is_extras, ordinal, file_name)
                            VALUES (@path, @series, @seasonPath, @seasonName, @extras, @ordinal, @name)
                            """,
                            ("@path", episode.Path),
                            ("@series", seriesPath),
                            ("@seasonPath", Normalize(season.Path)),
                            ("@seasonName", season.Name),
                            ("@extras", season.IsExtras ? 1 : 0),
                            ("@ordinal", ordinal++),
                            ("@name", episode.FileName));
                    }
                }
            }
        });
    }

    public void SetPoster(string seriesPath, string? posterPath)
        => _db.Execute(
            "UPDATE library_series SET poster_path = @poster WHERE path = @path",
            ("@poster", posterPath), ("@path", Normalize(seriesPath)));

    /// <summary>Hides a series from the home screen (or brings it back). A rescan does not undo it.</summary>
    public void SetHidden(string seriesPath, bool hidden)
        => _db.Execute(
            "UPDATE library_series SET hidden = @hidden WHERE path = @path",
            ("@hidden", hidden ? 1 : 0), ("@path", Normalize(seriesPath)));

    /// <summary>Brings back every series at or below a folder that the viewer had removed.</summary>
    public void ShowAllIn(string folderPath)
    {
        string folder = Normalize(folderPath);
        string prefix = folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        _db.Execute(
            """
            UPDATE library_series SET hidden = 0
            WHERE hidden = 1 AND (path = @folder OR substr(path, 1, length(@prefix)) = @prefix COLLATE NOCASE)
            """,
            ("@folder", folder), ("@prefix", prefix));
    }

    /// <summary>True when the series is in the library, shown or hidden.</summary>
    public bool HasSeries(string seriesPath)
        => Convert.ToInt64(_db.ExecuteScalar(
            "SELECT COUNT(*) FROM library_series WHERE path = @path", ("@path", Normalize(seriesPath)))) > 0;

    /// <summary>The series a file belongs to, or null when it is not a library episode.</summary>
    public string? FindSeriesOf(string filePath)
        => _db.ExecuteScalar("SELECT series_path FROM library_episodes WHERE path = @path", ("@path", filePath)) as string;

    /// <summary>Every series on the home screen, by name, each with its episodes in play order and their progress.</summary>
    public IReadOnlyList<SeriesProgress> GetSeries()
    {
        var episodes = _db.Query(
            """
            SELECT e.series_path, e.path, e.file_name, e.season_path, e.season_name, e.is_extras,
                   w.watched_utc, r.position_seconds, r.duration_seconds, r.updated_utc
            FROM library_episodes e
            LEFT JOIN file_paths p       ON p.path = e.path
            LEFT JOIN watched w          ON w.file_hash = p.file_hash
            LEFT JOIN resume_positions r ON r.file_hash = p.file_hash
            ORDER BY e.series_path, e.ordinal
            """,
            row => (Series: row.GetString(0), Episode: ReadEpisode(row, 1)));

        var bySeries = episodes
            .GroupBy(entry => entry.Series, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<EpisodeProgress>)group.Select(entry => entry.Episode).ToList(),
                StringComparer.OrdinalIgnoreCase);

        var arrangement = GetArrangement();

        // The viewer's own name and poster (series_looks) go over what the scan found.
        return _db.Query(
                """
                SELECT s.path, s.name, s.poster_path, l.title, l.poster_path, s.folder_path
                FROM library_series s
                LEFT JOIN series_looks l ON l.path = s.path
                WHERE s.hidden = 0
                ORDER BY COALESCE(l.title, s.name) COLLATE NOCASE, s.path
                """,
                row => (
                    Path: row.GetString(0),
                    Name: row.GetString(1),
                    Poster: row.IsDBNull(2) ? null : row.GetString(2),
                    Title: row.IsDBNull(3) ? null : row.GetString(3),
                    OwnPoster: row.IsDBNull(4) ? null : row.GetString(4),
                    Folder: row.GetString(5)))
            .Where(series => bySeries.ContainsKey(series.Path))
            .Select(series => new SeriesProgress(
                series.Path,
                series.Title ?? series.Name,
                series.OwnPoster ?? series.Poster,
                bySeries[series.Path],
                FolderName: series.Title is null ? null : series.Name,
                HasOwnPoster: series.OwnPoster is not null)
            {
                LibraryFolder = series.Folder,
                IsMerged = arrangement.Merges.Any(merge => SamePath(merge.Parent, series.Path)
                    && bySeries[series.Path].Any(episode => IsUnder(episode.Path, merge.Child))),
                SplitFrom = arrangement.Splits.FirstOrDefault(split => SamePath(split, series.Path)
                    || SamePath(split, Path.GetDirectoryName(series.Path) ?? "")),
            })
            .ToList();
    }

    // ----- the viewer's own name and poster for a series -----

    /// <summary>
    /// Gives a series a name of the viewer's choosing. Null, blank or the folder's own name goes
    /// back to the folder's name. Kept apart from the scan's rows, so a rescan does not undo it.
    /// </summary>
    public void SetTitle(string seriesPath, string? title)
    {
        string path = Normalize(seriesPath);
        string? wanted = string.IsNullOrWhiteSpace(title) ? null : title.Trim();

        if (wanted is not null
            && string.Equals(wanted, _db.ExecuteScalar("SELECT name FROM library_series WHERE path = @path", ("@path", path)) as string, StringComparison.Ordinal))
        {
            wanted = null;
        }

        _db.Execute(
            """
            INSERT INTO series_looks (path, title) VALUES (@path, @title)
            ON CONFLICT(path) DO UPDATE SET title = excluded.title
            """,
            ("@path", path), ("@title", wanted));
        DropEmptyLooks();
    }

    /// <summary>Uses a picture the viewer chose as the series' poster; null goes back to the automatic one.</summary>
    public void SetOwnPoster(string seriesPath, string? posterPath)
    {
        _db.Execute(
            """
            INSERT INTO series_looks (path, poster_path) VALUES (@path, @poster)
            ON CONFLICT(path) DO UPDATE SET poster_path = excluded.poster_path
            """,
            ("@path", Normalize(seriesPath)), ("@poster", posterPath));
        DropEmptyLooks();
    }

    /// <summary>The picture the viewer chose for a series, if any.</summary>
    public string? GetOwnPoster(string seriesPath)
        => _db.ExecuteScalar("SELECT poster_path FROM series_looks WHERE path = @path", ("@path", Normalize(seriesPath))) as string;

    private void DropEmptyLooks()
        => _db.Execute("DELETE FROM series_looks WHERE title IS NULL AND poster_path IS NULL");

    // ----- merging and splitting series -----

    /// <summary>The viewer's corrections, for <see cref="LibraryArrangement.Apply"/>.</summary>
    public SeriesArrangement GetArrangement()
    {
        var splits = _db.Query("SELECT path FROM series_arrangement WHERE kind = 'split'", row => row.GetString(0));
        var merges = _db.Query(
            "SELECT path, parent_path FROM series_arrangement WHERE kind = 'merge' ORDER BY ordinal, made_utc",
            row => new SeriesMerge(row.GetString(0), row.GetString(1)));
        return new SeriesArrangement(splits, merges);
    }

    /// <summary>Shows a series as one series per season folder, from the next scan on.</summary>
    public void SplitSeries(string seriesPath)
        => _db.Execute(
            """
            INSERT INTO series_arrangement (path, kind) VALUES (@path, 'split')
            ON CONFLICT(path) DO UPDATE SET kind = 'split', parent_path = NULL
            """,
            ("@path", Normalize(seriesPath)));

    /// <summary>Takes back a split: the seasons are one series again.</summary>
    public void JoinSeries(string seriesPath)
        => _db.Execute("DELETE FROM series_arrangement WHERE path = @path AND kind = 'split'", ("@path", Normalize(seriesPath)));

    /// <summary>Makes <paramref name="childPath"/> part of <paramref name="parentPath"/>, after whatever was merged into it before.</summary>
    public void MergeSeries(string childPath, string parentPath)
    {
        string child = Normalize(childPath);
        string parent = Normalize(parentPath);
        if (string.Equals(child, parent, StringComparison.OrdinalIgnoreCase))
            return;

        _db.Execute(
            """
            INSERT INTO series_arrangement (path, kind, parent_path, ordinal)
            VALUES (@child, 'merge', @parent, (SELECT COALESCE(MAX(ordinal), 0) + 1 FROM series_arrangement))
            ON CONFLICT(path) DO UPDATE SET kind = 'merge', parent_path = excluded.parent_path, ordinal = excluded.ordinal
            """,
            ("@child", child), ("@parent", parent));
    }

    /// <summary>Takes back every merge into a series: each merged series stands on its own again.</summary>
    public void SeparateSeries(string parentPath)
        => _db.Execute("DELETE FROM series_arrangement WHERE kind = 'merge' AND parent_path = @parent", ("@parent", Normalize(parentPath)));

    // ----- progress by path -----

    /// <summary>
    /// What is known about each of these files, for the badges on the in-player episode list.
    /// A file never played has no entry.
    /// </summary>
    public IReadOnlyDictionary<string, FileProgress> GetProgress(IReadOnlyList<string> paths)
    {
        var result = new Dictionary<string, FileProgress>(StringComparer.OrdinalIgnoreCase);

        foreach (string path in paths)
        {
            var rows = _db.Query(
                """
                SELECT w.watched_utc, r.position_seconds, r.duration_seconds
                FROM file_paths p
                LEFT JOIN watched w          ON w.file_hash = p.file_hash
                LEFT JOIN resume_positions r ON r.file_hash = p.file_hash
                WHERE p.path = @path
                """,
                row => new FileProgress(
                    !row.IsDBNull(0),
                    row.IsDBNull(1) ? 0 : row.GetDouble(1),
                    row.IsDBNull(2) ? 0 : row.GetDouble(2)),
                ("@path", path));

            if (rows.Count > 0 && (rows[0].Watched || rows[0].ResumeSeconds > 0))
                result[path] = rows[0];
        }

        return result;
    }

    // ----- recent files -----

    /// <summary>Notes that a file was just played; the list keeps the last <see cref="RecentFilesKept"/>.</summary>
    public void RecordRecent(string filePath)
        => _db.RunInTransaction(transaction =>
        {
            _db.Execute(
                transaction,
                """
                INSERT INTO recent_files (path, played_utc) VALUES (@path, @now)
                ON CONFLICT(path) DO UPDATE SET played_utc = excluded.played_utc
                """,
                ("@path", filePath), ("@now", DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff")));

            _db.Execute(
                transaction,
                """
                DELETE FROM recent_files WHERE path NOT IN
                    (SELECT path FROM recent_files ORDER BY played_utc DESC, path LIMIT @keep)
                """,
                ("@keep", RecentFilesKept));
        });

    public void RemoveRecent(string filePath)
        => _db.Execute("DELETE FROM recent_files WHERE path = @path", ("@path", filePath));

    /// <summary>
    /// The files played last, newest first, that are not episodes of a series on the home screen
    /// (those are reached through the series, so listing them here too would say it twice).
    /// </summary>
    public IReadOnlyList<EpisodeProgress> GetRecent(int limit)
        => _db.Query(
            """
            SELECT f.path, '' AS file_name, '' AS season_path, '' AS season_name, 0 AS is_extras,
                   w.watched_utc, r.position_seconds, r.duration_seconds, r.updated_utc
            FROM recent_files f
            LEFT JOIN file_paths p       ON p.path = f.path
            LEFT JOIN watched w          ON w.file_hash = p.file_hash
            LEFT JOIN resume_positions r ON r.file_hash = p.file_hash
            WHERE NOT EXISTS (
                SELECT 1 FROM library_episodes e
                JOIN library_series s ON s.path = e.series_path
                WHERE e.path = f.path AND s.hidden = 0)
            ORDER BY f.played_utc DESC, f.path
            LIMIT @limit
            """,
            row =>
            {
                var episode = ReadEpisode(row, 0);
                return episode with
                {
                    FileName = Path.GetFileName(episode.Path),
                    SeasonPath = Path.GetDirectoryName(episode.Path) ?? string.Empty,
                };
            },
            ("@limit", limit));

    /// <summary>Reads path, file name, season path, season name, extras, watched, position, duration, updated.</summary>
    private static EpisodeProgress ReadEpisode(SqliteDataReader row, int at)
        => new(
            Path: row.GetString(at),
            FileName: row.GetString(at + 1),
            SeasonPath: row.GetString(at + 2),
            SeasonName: row.GetString(at + 3),
            WatchedUtc: row.IsDBNull(at + 5) ? null : row.GetString(at + 5),
            ResumeSeconds: row.IsDBNull(at + 6) ? 0 : row.GetDouble(at + 6),
            DurationSeconds: row.IsDBNull(at + 7) ? 0 : row.GetDouble(at + 7),
            ResumeUtc: row.IsDBNull(at + 8) ? null : row.GetString(at + 8))
        {
            IsExtras = row.GetInt64(at + 4) != 0,
        };

    /// <summary>Folder paths are stored without a trailing separator, except a drive root ("H:\").</summary>
    private static bool SamePath(string a, string b)
        => string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    private static bool IsUnder(string file, string folder)
        => file.StartsWith(Normalize(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path)
    {
        string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return trimmed.Length == 2 && trimmed[1] == ':' ? trimmed + Path.DirectorySeparatorChar : trimmed;
    }
}
