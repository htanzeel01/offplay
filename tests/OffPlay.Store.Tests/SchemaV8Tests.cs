using OffPlay.Core.Library;
using OffPlay.Core.Playlists;
using OffPlay.Store;

namespace OffPlay.Store.Tests;

/// <summary>Schema v8: the viewer's corrections to how folders were read into series.</summary>
public sealed class SchemaV8Tests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "offplay-v8test-" + Guid.NewGuid().ToString("N"));
    private readonly string _dbPath;

    public SchemaV8Tests()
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

    private static ScannedSeason Season(string path, string name, params string[] files)
        => new(path, name, false, files.Select(file => new VideoFile(path + "\\" + file, file)).ToList());

    private static readonly ScannedSeries Show = new(@"D:\Anime\Show", "Show",
    [
        Season(@"D:\Anime\Show\Season 1", "Season 1", "S01E01.mkv", "S01E02.mkv"),
        Season(@"D:\Anime\Show\Season 2", "Season 2", "S02E01.mkv"),
    ]);

    private static readonly ScannedSeries Movie = new(@"D:\Anime\Show Movie", "Show Movie",
        [Season(@"D:\Anime\Show Movie", "", "Movie.mkv")]);

    private static void Store(LibraryRepository library)
    {
        library.AddFolder(@"D:\Anime", added: true);
        library.ReplaceSeries(@"D:\Anime", LibraryArrangement.Apply([Show, Movie], library.GetArrangement()));
    }

    [Fact]
    public void A_new_store_has_no_corrections()
    {
        using var db = new MediaDatabase(_dbPath);
        var arrangement = new LibraryRepository(db).GetArrangement();

        Assert.Empty(arrangement.Splits);
        Assert.Empty(arrangement.Merges);
    }

    [Fact]
    public void A_split_is_kept_and_joining_takes_it_back()
    {
        using var db = new MediaDatabase(_dbPath);
        var library = new LibraryRepository(db);

        library.SplitSeries(Show.Path + "\\");
        Assert.Equal(Show.Path, Assert.Single(library.GetArrangement().Splits), ignoreCase: true);

        Store(library);
        var series = library.GetSeries();
        Assert.Equal(["Show Movie", "Show · Season 1", "Show · Season 2"], series.Select(s => s.Name));
        Assert.Null(series[0].SplitFrom);
        Assert.Equal(Show.Path, series[1].SplitFrom, ignoreCase: true);
        Assert.All(series, s => Assert.Equal(@"D:\Anime", s.LibraryFolder, ignoreCase: true));

        library.JoinSeries(Show.Path.ToUpperInvariant());
        Assert.Empty(library.GetArrangement().Splits);

        Store(library);
        Assert.Equal(["Show", "Show Movie"], library.GetSeries().Select(s => s.Name));
    }

    [Fact]
    public void Merges_keep_their_order_and_separating_takes_them_all_back()
    {
        using var db = new MediaDatabase(_dbPath);
        var library = new LibraryRepository(db);

        library.MergeSeries(Movie.Path, Show.Path);
        library.MergeSeries(Show.Path, Show.Path); // into itself: ignored
        library.MergeSeries(@"D:\Anime\Other", Show.Path);

        var merges = library.GetArrangement().Merges;
        Assert.Equal([Movie.Path, @"D:\Anime\Other"], merges.Select(m => m.Child));
        Assert.All(merges, m => Assert.Equal(Show.Path, m.Parent));

        Store(library);
        var only = Assert.Single(library.GetSeries());
        Assert.Equal("Show", only.Name);
        Assert.True(only.IsMerged);
        Assert.Equal(4, only.Episodes.Count);

        library.SeparateSeries(Show.Path);
        Assert.Empty(library.GetArrangement().Merges);

        Store(library);
        var series = library.GetSeries();
        Assert.Equal(2, series.Count);
        Assert.All(series, s => Assert.False(s.IsMerged));
    }

    [Fact]
    public void Merging_a_series_again_moves_it_to_its_new_parent()
    {
        using var db = new MediaDatabase(_dbPath);
        var library = new LibraryRepository(db);

        library.MergeSeries(Movie.Path, @"D:\Anime\Other");
        library.MergeSeries(Movie.Path, Show.Path);

        var merge = Assert.Single(library.GetArrangement().Merges);
        Assert.Equal(Show.Path, merge.Parent);
    }

    [Fact]
    public void A_v7_store_gains_the_table_and_keeps_its_data()
    {
        using (var db = new MediaDatabase(_dbPath))
        {
            new ResumeRepository(db).Save("hash-1", 120, 1440);
            db.Execute("DROP TABLE series_arrangement");
            db.Execute("PRAGMA user_version = 7");
        }

        using (var db = new MediaDatabase(_dbPath))
        {
            Assert.Equal((long)MediaDatabase.CurrentSchemaVersion, Convert.ToInt64(db.ExecuteScalar("PRAGMA user_version")));
            Assert.Equal(120, new ResumeRepository(db).Get("hash-1")?.PositionSeconds);
            Assert.Empty(new LibraryRepository(db).GetArrangement().Merges);
        }
    }
}
