using OffPlay.Store;

namespace OffPlay.Store.Tests;

/// <summary>Schema v7: recaps found at the head of episodes.</summary>
public sealed class SchemaV7Tests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "offplay-v7test-" + Guid.NewGuid().ToString("N"));
    private readonly string _dbPath;

    public SchemaV7Tests()
    {
        Directory.CreateDirectory(_folder);
        _dbPath = Path.Combine(_folder, "store.db");
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void A_recap_is_kept_with_the_episode_it_was_measured_against()
    {
        using var db = new MediaDatabase(_dbPath);
        var recaps = new RecapRepository(db);

        Assert.Null(recaps.Get("episode-2"));

        recaps.Save(new RecapResult("episode-2", "episode-1", 110.5, 179, FinderVersion: 1));

        RecapResult? kept = recaps.Get("episode-2");
        Assert.NotNull(kept);
        Assert.True(kept.Found);
        Assert.Equal("episode-1", kept.PreviousHash);
        Assert.Equal(110.5, kept.StartSeconds);
        Assert.Equal(179, kept.EndSeconds);
        Assert.Equal(1, kept.FinderVersion);
    }

    [Fact]
    public void A_search_that_found_nothing_is_kept_too_and_a_later_one_replaces_it()
    {
        using var db = new MediaDatabase(_dbPath);
        var recaps = new RecapRepository(db);

        recaps.Save(new RecapResult("episode-2", "episode-1", 0, 0, FinderVersion: 1));
        Assert.False(recaps.Get("episode-2")!.Found);

        recaps.Save(new RecapResult("episode-2", "another-file", 95, 140, FinderVersion: 2));

        RecapResult kept = recaps.Get("episode-2")!;
        Assert.True(kept.Found);
        Assert.Equal("another-file", kept.PreviousHash);
        Assert.Equal(2, kept.FinderVersion);
        Assert.Equal(1L, Convert.ToInt64(db.ExecuteScalar("SELECT COUNT(*) FROM recaps")));
    }

    [Fact]
    public void A_v6_store_gains_the_new_tables_and_keeps_its_data()
    {
        using (var db = new MediaDatabase(_dbPath))
        {
            new ResumeRepository(db).Save("hash-1", 120, 1440);
            db.Execute("DROP TABLE recaps");
            db.Execute("DROP TABLE series_looks");
            db.Execute("PRAGMA user_version = 6");
        }

        using (var db = new MediaDatabase(_dbPath))
        {
            Assert.Equal((long)MediaDatabase.CurrentSchemaVersion, Convert.ToInt64(db.ExecuteScalar("PRAGMA user_version")));
            Assert.Equal(120, new ResumeRepository(db).Get("hash-1")?.PositionSeconds);
            Assert.Null(new RecapRepository(db).Get("hash-1"));
            Assert.Equal(0L, Convert.ToInt64(db.ExecuteScalar("SELECT COUNT(*) FROM series_looks")));
        }
    }
}
