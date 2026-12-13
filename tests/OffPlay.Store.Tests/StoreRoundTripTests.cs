namespace OffPlay.Store.Tests;

/// <summary>Schema, files metadata, resume and watched persistence round-trips.</summary>
public class StoreRoundTripTests : IDisposable
{
    private readonly string _dbPath;

    public StoreRoundTripTests()
    {
        _dbPath = Path.Combine(
            Directory.CreateTempSubdirectory("offplay-store-").FullName,
            "store.db");
    }

    public void Dispose()
    {
        try { Directory.Delete(Path.GetDirectoryName(_dbPath)!, recursive: true); }
        catch (IOException) { /* best effort */ }
    }

    [Fact]
    public void Schema_creates_once_and_reopens_cleanly()
    {
        using (new MediaDatabase(_dbPath)) { }
        using (var db = new MediaDatabase(_dbPath))
        {
            new FilesRepository(db).Upsert("hash", 42, "a.mkv");
            Assert.True(new FilesRepository(db).Exists("hash"));
        }
    }

    [Fact]
    public void Newer_schema_version_refuses_to_open()
    {
        using (var db = new MediaDatabase(_dbPath))
        {
            db.Execute("PRAGMA user_version = 99");
        }

        Assert.Throws<InvalidOperationException>(() => new MediaDatabase(_dbPath));
    }

    [Fact]
    public void Files_upsert_keeps_first_seen_and_refreshes_metadata()
    {
        using var db = new MediaDatabase(_dbPath);
        var files = new FilesRepository(db);

        files.Upsert("hash-1", 100, "First Name.mkv");
        files.Upsert("hash-1", 200, null); // null name must keep the old one

        Assert.Equal("First Name.mkv", files.GetDisplayName("hash-1"));
        Assert.Equal(200L, Convert.ToInt64(
            db.ExecuteScalar("SELECT size_bytes FROM files WHERE file_hash = 'hash-1'")));
    }

    [Fact]
    public void Resume_round_trips_and_clears()
    {
        using var db = new MediaDatabase(_dbPath);
        var files = new FilesRepository(db);
        var resume = new ResumeRepository(db);

        files.Upsert("hash-2", 1234, "Episode 7.mkv");
        resume.Save("hash-2", 512.5, 1440.0);

        var loaded = resume.Get("hash-2");
        Assert.NotNull(loaded);
        Assert.Equal(512.5, loaded!.PositionSeconds);
        Assert.Equal(1440.0, loaded.DurationSeconds);
        Assert.Equal("Episode 7.mkv", loaded.DisplayName);

        resume.Clear("hash-2");
        Assert.Null(resume.Get("hash-2"));
    }

    [Fact]
    public void Watched_marks_queries_and_unmarks()
    {
        using var db = new MediaDatabase(_dbPath);
        var watched = new WatchedRepository(db);

        Assert.False(watched.IsWatched("hash-3"));

        watched.MarkWatched("hash-3");
        Assert.True(watched.IsWatched("hash-3"));
        Assert.NotNull(watched.GetWatchedUtc("hash-3"));

        watched.Unmark("hash-3");
        Assert.False(watched.IsWatched("hash-3"));
        Assert.Null(watched.GetWatchedUtc("hash-3"));
    }
}
