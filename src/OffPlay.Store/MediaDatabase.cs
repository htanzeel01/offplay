using Microsoft.Data.Sqlite;

namespace OffPlay.Store;

/// <summary>
/// SQLite persistence for resume positions, watched state, intro/credits
/// markers and settings (plan: architecture → store). Keyed by content hash,
/// never by path. Rows are hash-keyed without foreign keys so the detection
/// worker can write markers before the shell ever registers a file.
/// </summary>
public sealed class MediaDatabase : IDisposable
{
    public const int CurrentSchemaVersion = 8;

    private readonly SqliteConnection _connection;
    private readonly object _sync = new();

    public MediaDatabase(string databasePath)
    {
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
        }.ToString());
        _connection.Open();

        Execute("PRAGMA journal_mode = WAL");
        Execute("PRAGMA busy_timeout = 5000"); // the worker CLI may hold the store for a moment

        long version = Convert.ToInt64(ExecuteScalar("PRAGMA user_version"));
        if (version == 0)
        {
            Execute(SchemaV1);
            Execute(SchemaV2);
            Execute(SchemaV3);
            UpgradeToV4();
            Execute(SchemaV5);
            Execute(SchemaV6);
            Execute(SchemaV7);
            Execute(SchemaV8);
            Execute($"PRAGMA user_version = {CurrentSchemaVersion}");
        }
        else if (version < CurrentSchemaVersion)
        {
            // Forward migrations: each step upgrades an existing database in place.
            if (version < 2)
                Execute(SchemaV2);

            if (version < 3)
                Execute(SchemaV3);

            if (version < 4)
                UpgradeToV4();

            if (version < 5)
                Execute(SchemaV5);

            if (version < 6)
                Execute(SchemaV6);

            if (version < 7)
                Execute(SchemaV7);

            if (version < 8)
                Execute(SchemaV8);

            Execute($"PRAGMA user_version = {CurrentSchemaVersion}");
        }
        else if (version > CurrentSchemaVersion)
        {
            throw new InvalidOperationException(
                $"The database '{databasePath}' was created by a newer version of OffPlay " +
                $"(schema version {version} > {CurrentSchemaVersion}). Refusing to open.");
        }
    }

    /// <summary>
    /// Schema v4: detection stamps carry the detector's version, so a build with a better
    /// detector looks again instead of trusting an old miss; and a path cache spares
    /// re-reading 16 MiB of every file each time its folder is opened.
    /// </summary>
    private void UpgradeToV4()
    {
        Execute(SchemaV4);

        // ADD COLUMN cannot say IF NOT EXISTS; check first so an interrupted upgrade re-runs cleanly.
        bool hasVersion = Convert.ToInt64(ExecuteScalar(
            "SELECT COUNT(*) FROM pragma_table_info('analysis_done') WHERE name = 'detector_version'")) > 0;
        if (!hasVersion)
            Execute("ALTER TABLE analysis_done ADD COLUMN detector_version INTEGER NOT NULL DEFAULT 1");
    }

    internal SqliteConnection Connection => _connection;

    /// <summary>
    /// Runs several statements under the connection lock inside ONE transaction. Actions use
    /// <see cref="Execute(SqliteTransaction, string, (string Name, object? Value)[])"/> so the
    /// lock is never released mid-transaction (another thread's write must not join or break it).
    /// </summary>
    internal void RunInTransaction(Action<SqliteTransaction> action)
    {
        lock (_sync)
        {
            using var transaction = _connection.BeginTransaction();
            try
            {
                action(transaction);
                transaction.Commit();
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }
    }

    internal int Execute(SqliteTransaction transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        lock (_sync)
        {
            using var command = CreateCommand(sql, parameters, transaction);
            return command.ExecuteNonQuery();
        }
    }

    internal int Execute(string sql, params (string Name, object? Value)[] parameters)
    {
        // SqliteConnection is single-threaded; background resume saves must not
        // interleave with UI-thread reads, so every command is serialized.
        lock (_sync)
        {
            using var command = CreateCommand(sql, parameters);
            return command.ExecuteNonQuery();
        }
    }

    internal object? ExecuteScalar(string sql, params (string Name, object? Value)[] parameters)
    {
        lock (_sync)
        {
            using var command = CreateCommand(sql, parameters);
            return command.ExecuteScalar();
        }
    }

    internal object? ExecuteScalar(SqliteTransaction transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        lock (_sync)
        {
            using var command = CreateCommand(sql, parameters, transaction);
            return command.ExecuteScalar();
        }
    }

    internal List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string Name, object? Value)[] parameters)
    {
        lock (_sync)
        {
            using var command = CreateCommand(sql, parameters);
            using var reader = command.ExecuteReader();

            var results = new List<T>();
            while (reader.Read())
                results.Add(map(reader));

            return results;
        }
    }

    internal SqliteTransaction BeginTransaction() => throw new InvalidOperationException(
        "BeginTransaction is unsafe across threads — use RunInTransaction.");

    private SqliteCommand CreateCommand(string sql, (string Name, object? Value)[] parameters, SqliteTransaction? transaction = null)
    {
        var command = _connection.CreateCommand();
        command.CommandText = sql;

        if (transaction is not null)
            command.Transaction = transaction;

        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value is null ? DBNull.Value : value);

        return command;
    }

    public void Dispose() => _connection.Dispose();

    // Schemas use IF NOT EXISTS so an upgrade interrupted between DDL and the user_version bump
    // re-runs cleanly on the next open instead of bricking the database with "table exists".
    private const string SchemaV1 =
        """
        CREATE TABLE IF NOT EXISTS files (
            file_hash   TEXT PRIMARY KEY,
            size_bytes  INTEGER,
            display_name TEXT,
            first_seen  TEXT NOT NULL DEFAULT (datetime('now')),
            last_seen   TEXT NOT NULL DEFAULT (datetime('now'))
        );

        CREATE TABLE IF NOT EXISTS resume_positions (
            file_hash        TEXT PRIMARY KEY,
            position_seconds REAL NOT NULL,
            duration_seconds REAL NOT NULL,
            updated_utc      TEXT NOT NULL DEFAULT (datetime('now'))
        );

        CREATE TABLE IF NOT EXISTS watched (
            file_hash  TEXT PRIMARY KEY,
            watched_utc TEXT NOT NULL DEFAULT (datetime('now'))
        );

        CREATE TABLE IF NOT EXISTS markers (
            id             INTEGER PRIMARY KEY AUTOINCREMENT,
            file_hash      TEXT NOT NULL,
            kind           TEXT NOT NULL CHECK (kind IN ('intro', 'credits')),
            source         TEXT NOT NULL CHECK (source IN ('embedded_chapter', 'manual', 'audio_fingerprint', 'black_frame')),
            start_seconds  REAL NOT NULL,
            end_seconds    REAL NOT NULL,
            confidence     REAL,
            UNIQUE (file_hash, kind, source, start_seconds)
        );

        CREATE TABLE IF NOT EXISTS series (
            series_id TEXT PRIMARY KEY,
            name      TEXT
        );

        CREATE TABLE IF NOT EXISTS series_settings (
            series_id TEXT NOT NULL,
            key       TEXT NOT NULL,
            value     TEXT NOT NULL,
            PRIMARY KEY (series_id, key)
        );

        CREATE TABLE IF NOT EXISTS global_settings (
            key   TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );
        """;

    private const string SchemaV2 =
        """
        CREATE TABLE IF NOT EXISTS series_markers (
            series_id     TEXT NOT NULL,
            kind          TEXT NOT NULL CHECK (kind IN ('intro', 'credits')),
            source        TEXT NOT NULL CHECK (source IN ('embedded_chapter', 'manual', 'audio_fingerprint', 'black_frame')),
            start_seconds REAL NOT NULL,
            end_seconds   REAL NOT NULL,
            updated_utc   TEXT NOT NULL DEFAULT (datetime('now')),
            PRIMARY KEY (series_id, kind, source)
        );
        """;

    private const string SchemaV3 =
        """
        CREATE TABLE IF NOT EXISTS analysis_done (
            file_hash TEXT NOT NULL,
            source    TEXT NOT NULL CHECK (source IN ('audio_fingerprint', 'black_frame')),
            done_utc  TEXT NOT NULL DEFAULT (datetime('now')),
            PRIMARY KEY (file_hash, source)
        );
        """;

    // Schema v5: a series is no longer its folder's path (QA defect D-15). A folder points at a
    // series id, and so does every file seen in it, so a renamed or moved folder is recognised
    // by its files. Ids written before v5 are folder paths and stay valid as they are.
    private const string SchemaV5 =
        """
        CREATE TABLE IF NOT EXISTS series_folders (
            path      TEXT PRIMARY KEY COLLATE NOCASE,
            series_id TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS series_members (
            file_hash TEXT PRIMARY KEY,
            series_id TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS ix_series_members_series ON series_members (series_id);
        """;

    // Schema v6: the library. It is a reading of folders on disk and nothing else: which
    // folders the viewer added, the series found in them, and their episodes in play order.
    // Progress is not copied here; it is joined in from resume_positions and watched through
    // file_paths, so the library and the player can never disagree about what was seen.
    private const string SchemaV6 =
        """
        CREATE TABLE IF NOT EXISTS library_folders (
            path      TEXT PRIMARY KEY COLLATE NOCASE,
            origin    TEXT NOT NULL CHECK (origin IN ('added', 'played')),
            added_utc TEXT NOT NULL DEFAULT (datetime('now'))
        );

        CREATE TABLE IF NOT EXISTS library_series (
            path        TEXT PRIMARY KEY COLLATE NOCASE,
            folder_path TEXT NOT NULL COLLATE NOCASE,
            name        TEXT NOT NULL,
            poster_path TEXT,
            hidden      INTEGER NOT NULL DEFAULT 0,
            added_utc   TEXT NOT NULL DEFAULT (datetime('now'))
        );

        CREATE TABLE IF NOT EXISTS library_episodes (
            path        TEXT PRIMARY KEY COLLATE NOCASE,
            series_path TEXT NOT NULL COLLATE NOCASE,
            season_path TEXT NOT NULL,
            season_name TEXT NOT NULL,
            is_extras   INTEGER NOT NULL DEFAULT 0,
            ordinal     INTEGER NOT NULL,
            file_name   TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS ix_library_episodes_series ON library_episodes (series_path, ordinal);

        CREATE TABLE IF NOT EXISTS recent_files (
            path       TEXT PRIMARY KEY COLLATE NOCASE,
            played_utc TEXT NOT NULL DEFAULT (datetime('now'))
        );
        """;

    private const string SchemaV4 =
        """
        CREATE TABLE IF NOT EXISTS file_paths (
            path           TEXT PRIMARY KEY COLLATE NOCASE,
            size_bytes     INTEGER NOT NULL,
            modified_ticks INTEGER NOT NULL,
            file_hash      TEXT NOT NULL
        );
        """;

    // v7 (build 0.7): the recap found at the head of an episode ("Skip recap"), and the name and
    // poster a viewer gave a series. series_looks is its own table, keyed by the series' folder,
    // because library_series is rewritten by every scan and a viewer's choice must outlive that.
    private const string SchemaV7 =
        """
        CREATE TABLE IF NOT EXISTS recaps (
            file_hash      TEXT PRIMARY KEY,
            previous_hash  TEXT NOT NULL,
            start_seconds  REAL NOT NULL,
            end_seconds    REAL NOT NULL,
            finder_version INTEGER NOT NULL,
            found_utc      TEXT NOT NULL DEFAULT (datetime('now'))
        );

        CREATE TABLE IF NOT EXISTS series_looks (
            path        TEXT PRIMARY KEY COLLATE NOCASE,
            title       TEXT,
            poster_path TEXT
        );
        """;

    // v8 (build 0.9): the viewer's corrections to how folders were read into series — a series
    // split into its seasons, a series merged into another. Applied to every scan before it is
    // stored; the folders are never touched.
    private const string SchemaV8 =
        """
        CREATE TABLE IF NOT EXISTS series_arrangement (
            path        TEXT PRIMARY KEY COLLATE NOCASE,
            kind        TEXT NOT NULL CHECK (kind IN ('split', 'merge')),
            parent_path TEXT COLLATE NOCASE,
            ordinal     INTEGER NOT NULL DEFAULT 0,
            made_utc    TEXT NOT NULL DEFAULT (datetime('now'))
        );
        """;
}
