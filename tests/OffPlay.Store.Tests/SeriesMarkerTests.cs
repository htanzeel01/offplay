using OffPlay.Core.Markers;

namespace OffPlay.Store.Tests;

public class SeriesMarkerTests : IDisposable
{
    private readonly string _dbPath;

    public SeriesMarkerTests()
    {
        _dbPath = Path.Combine(
            Directory.CreateTempSubdirectory("offplay-series-").FullName,
            "store.db");
    }

    public void Dispose()
    {
        try { Directory.Delete(Path.GetDirectoryName(_dbPath)!, recursive: true); }
        catch (IOException) { /* best effort */ }
    }

    [Fact]
    public void Round_trips_and_conflict_updates()
    {
        using var db = new MediaDatabase(_dbPath);
        var repo = new SeriesMarkerRepository(db);

        Assert.Empty(repo.GetFor(@"D:\Media\Show"));

        repo.Upsert(new(@"D:\Media\Show", MarkerKind.Intro, MarkerSource.Manual, 30, 120));
        repo.Upsert(new(@"D:\Media\Show", MarkerKind.Credits, MarkerSource.Manual, 1900, 2000));

        var markers = repo.GetFor(@"D:\Media\Show");
        Assert.Equal(2, markers.Count);

        // Re-marking the same kind/source replaces instead of duplicating:
        repo.Upsert(new(@"D:\Media\Show", MarkerKind.Intro, MarkerSource.Manual, 40, 130));

        var updated = repo.GetFor(@"D:\Media\Show");
        Assert.Equal(2, updated.Count);

        var intro = updated.Single(m => m.Kind == MarkerKind.Intro);
        Assert.Equal(40, intro.StartSeconds);
        Assert.Equal(130, intro.EndSeconds);
        Assert.True(intro.ToMarker().IsTrustedForAutoSkip); // manual marks are tier-2 trusted

        repo.Delete(@"D:\Media\Show", MarkerKind.Intro, MarkerSource.Manual);
        Assert.Single(repo.GetFor(@"D:\Media\Show"));
    }

    [Fact]
    public void Migrates_v1_databases_to_current_schema()
    {
        // Simulate a database from the oldest schema: drop the newer tables, roll the version back.
        using (var db = new MediaDatabase(_dbPath))
        {
            db.Execute("DROP TABLE series_markers");
            db.Execute("DROP TABLE analysis_done");
            db.Execute("PRAGMA user_version = 1");
        }

        using (var db = new MediaDatabase(_dbPath)) // reopens → forward migrations run
        {
            var repo = new SeriesMarkerRepository(db);

            repo.Upsert(new(@"D:\Media\Old Show", MarkerKind.Intro, MarkerSource.Manual, 1, 2));

            Assert.Single(repo.GetFor(@"D:\Media\Old Show"));
        }
    }

    [Fact]
    public void Interrupted_migration_reopens_cleanly()
    {
        using (var db = new MediaDatabase(_dbPath))
        {
            // Simulate a crash after v3's DDL ran but before user_version was bumped.
            db.Execute("PRAGMA user_version = 2");
        }

        using (var db = new MediaDatabase(_dbPath)) // v3 migration re-runs over existing tables
        {
            var cache = new AnalysisCacheRepository(db);
            cache.MarkAnalyzed("h", MarkerSource.BlackFrameSilence);
            Assert.True(cache.IsAnalyzed("h", MarkerSource.BlackFrameSilence));
        }
    }
}
