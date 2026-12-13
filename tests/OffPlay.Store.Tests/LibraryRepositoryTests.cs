using OffPlay.Core.Library;
using OffPlay.Core.Playlists;
using OffPlay.Store;

namespace OffPlay.Store.Tests;

/// <summary>Schema v6: the library's folders, series and episodes, and the progress joined onto them.</summary>
public sealed class LibraryRepositoryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "offplay-libtest-" + Guid.NewGuid().ToString("N"));
    private readonly string _dbPath;

    public LibraryRepositoryTests()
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

    private static ScannedSeries Series(string path, string name, params (string Season, bool Extras, int Count)[] seasons)
        => new(path, name, seasons.Select(season =>
        {
            string seasonPath = season.Season.Length == 0 ? path : path + "\\" + season.Season;
            return new ScannedSeason(
                seasonPath,
                season.Season,
                season.Extras,
                Enumerable.Range(1, season.Count)
                    .Select(n => new VideoFile($@"{seasonPath}\{name} - {n:00}.mkv", $"{name} - {n:00}.mkv"))
                    .ToList());
        }).ToList());

    /// <summary>Makes a file known to the store the way playing it does: a path, a hash, and progress under the hash.</summary>
    private static void Play(MediaDatabase db, string path, string hash, string? watchedUtc = null, double position = 0, string? resumeUtc = null)
    {
        db.Execute(
            "INSERT OR REPLACE INTO file_paths (path, size_bytes, modified_ticks, file_hash) VALUES (@path, 1, 1, @hash)",
            ("@path", path), ("@hash", hash));

        if (watchedUtc is not null)
            db.Execute("INSERT OR REPLACE INTO watched (file_hash, watched_utc) VALUES (@hash, @at)", ("@hash", hash), ("@at", watchedUtc));

        if (resumeUtc is not null)
        {
            db.Execute(
                "INSERT OR REPLACE INTO resume_positions (file_hash, position_seconds, duration_seconds, updated_utc) VALUES (@hash, @pos, 1440, @at)",
                ("@hash", hash), ("@pos", position), ("@at", resumeUtc));
        }
    }

    [Fact]
    public void A_scanned_folder_gives_its_series_with_episodes_in_order()
    {
        using var db = new MediaDatabase(_dbPath);
        var library = new LibraryRepository(db);

        library.AddFolder(@"D:\Anime", added: true);
        library.ReplaceSeries(@"D:\Anime",
        [
            Series(@"D:\Anime\Zeta", "Zeta", ("", false, 2)),
            Series(@"D:\Anime\Alpha", "Alpha", ("Season 1", false, 2), ("Season 2", false, 1), ("Specials", true, 1)),
        ]);

        var series = library.GetSeries();

        Assert.Equal(["Alpha", "Zeta"], series.Select(s => s.Name));
        Assert.Equal(
            ["Alpha - 01.mkv", "Alpha - 02.mkv", "Alpha - 01.mkv", "Alpha - 01.mkv"],
            series[0].Episodes.Select(e => e.FileName));
        Assert.Equal(["Season 1", "Season 2", "Specials"], series[0].Seasons.Select(s => s.Name));
        Assert.Equal([false, false, false, true], series[0].Episodes.Select(e => e.IsExtras));
        Assert.Null(series[0].Continue);
        Assert.Equal(@"D:\Anime\Alpha\Season 1\Alpha - 01.mkv", series[0].PlayPoint?.Episode.Path);
    }

    [Fact]
    public void Progress_made_in_the_player_shows_on_the_library_episode()
    {
        using var db = new MediaDatabase(_dbPath);
        var library = new LibraryRepository(db);
        library.AddFolder(@"D:\Anime\Alpha", added: false);
        library.ReplaceSeries(@"D:\Anime\Alpha", [Series(@"D:\Anime\Alpha", "Alpha", ("", false, 3))]);

        Play(db, @"D:\Anime\Alpha\Alpha - 01.mkv", "h1", watchedUtc: "2026-12-05 20:00:00");
        Play(db, @"d:\anime\alpha\ALPHA - 02.mkv", "h2", position: 600, resumeUtc: "2026-12-05 20:30:00"); // paths compare as Windows compares them

        var alpha = Assert.Single(library.GetSeries());

        Assert.True(alpha.Episodes[0].Watched);
        Assert.True(alpha.Episodes[1].InProgress);
        Assert.Equal(600, alpha.Episodes[1].ResumeSeconds);
        Assert.Equal(1440, alpha.Episodes[1].DurationSeconds);
        Assert.False(alpha.Episodes[2].Watched);
        Assert.Equal("Alpha - 02.mkv", alpha.Continue?.Episode.FileName);
        Assert.True(alpha.Continue?.Resumes);
        Assert.Equal("2026-12-05 20:30:00", alpha.LastActivityUtc);
    }

    [Fact]
    public void A_rescan_keeps_the_poster_and_drops_a_series_that_is_gone()
    {
        using var db = new MediaDatabase(_dbPath);
        var library = new LibraryRepository(db);
        library.AddFolder(@"D:\Anime", added: true);
        library.ReplaceSeries(@"D:\Anime",
        [
            Series(@"D:\Anime\Alpha", "Alpha", ("", false, 2)),
            Series(@"D:\Anime\Beta", "Beta", ("", false, 2)),
        ]);
        library.SetPoster(@"D:\Anime\Alpha", @"C:\posters\alpha.jpg");

        // Beta was deleted from the disk; Alpha gained an episode and a better name.
        library.ReplaceSeries(@"D:\Anime", [Series(@"D:\Anime\Alpha", "Alpha!", ("", false, 3))]);

        var alpha = Assert.Single(library.GetSeries());
        Assert.Equal("Alpha!", alpha.Name);
        Assert.Equal(@"C:\posters\alpha.jpg", alpha.PosterPath);
        Assert.Equal(3, alpha.Episodes.Count);
        Assert.False(library.HasSeries(@"D:\Anime\Beta"));
        Assert.Equal(0L, Convert.ToInt64(db.ExecuteScalar("SELECT COUNT(*) FROM library_episodes WHERE series_path = 'D:\\Anime\\Beta'")));
    }

    [Fact]
    public void A_hidden_series_stays_hidden_through_a_rescan_and_can_come_back()
    {
        using var db = new MediaDatabase(_dbPath);
        var library = new LibraryRepository(db);
        var found = new[] { Series(@"D:\Anime\Alpha", "Alpha", ("", false, 2)), Series(@"D:\Anime\Beta", "Beta", ("", false, 2)) };
        library.AddFolder(@"D:\Anime", added: true);
        library.ReplaceSeries(@"D:\Anime", found);

        library.SetHidden(@"D:\Anime\Beta", hidden: true);
        library.ReplaceSeries(@"D:\Anime", found);

        Assert.Equal(["Alpha"], library.GetSeries().Select(s => s.Name));
        Assert.True(library.HasSeries(@"D:\Anime\Beta"));

        library.SetHidden(@"D:\Anime\Beta", hidden: false);
        Assert.Equal(["Alpha", "Beta"], library.GetSeries().Select(s => s.Name));
    }

    [Fact]
    public void Removing_a_folder_takes_its_series_with_it_and_leaves_the_others()
    {
        using var db = new MediaDatabase(_dbPath);
        var library = new LibraryRepository(db);
        library.AddFolder(@"D:\Anime", added: true);
        library.AddFolder(@"E:\Shows\Gamma", added: false);
        library.ReplaceSeries(@"D:\Anime", [Series(@"D:\Anime\Alpha", "Alpha", ("", false, 2))]);
        library.ReplaceSeries(@"E:\Shows\Gamma", [Series(@"E:\Shows\Gamma", "Gamma", ("", false, 2))]);

        library.RemoveFolder(@"D:\Anime\");

        Assert.Equal(["Gamma"], library.GetSeries().Select(s => s.Name));
        Assert.Equal([new LibraryFolder(@"E:\Shows\Gamma", Added: false)], library.GetFolders());
        Assert.Equal(2L, Convert.ToInt64(db.ExecuteScalar("SELECT COUNT(*) FROM library_episodes")));
    }

    [Fact]
    public void A_folder_the_viewer_added_covers_what_lies_inside_it()
    {
        using var db = new MediaDatabase(_dbPath);
        var library = new LibraryRepository(db);
        library.AddFolder(@"D:\Anime", added: true);
        library.AddFolder(@"E:\Shows\Gamma", added: false);
        library.AddFolder(@"H:\", added: true);

        Assert.True(library.Covers(@"D:\Anime"));
        Assert.True(library.Covers(@"d:\anime\Alpha\Season 1"));
        Assert.False(library.Covers(@"D:\Animecha"));
        Assert.True(library.Covers(@"E:\Shows\Gamma"));
        Assert.False(library.Covers(@"E:\Shows\Gamma\Season 2")); // a played folder is one series, not a tree
        Assert.True(library.Covers(@"H:\dbz\Season 4"));

        // Adding a played folder by hand makes it the viewer's; playing from it later does not undo that.
        library.AddFolder(@"E:\Shows\Gamma", added: true);
        library.AddFolder(@"E:\Shows\Gamma", added: false);
        Assert.Contains(new LibraryFolder(@"E:\Shows\Gamma", Added: true), library.GetFolders());
    }

    [Fact]
    public void A_file_knows_its_series()
    {
        using var db = new MediaDatabase(_dbPath);
        var library = new LibraryRepository(db);
        library.AddFolder(@"D:\Anime\Alpha", added: false);
        library.ReplaceSeries(@"D:\Anime\Alpha", [Series(@"D:\Anime\Alpha", "Alpha", ("Season 1", false, 2))]);

        Assert.Equal(@"D:\Anime\Alpha", library.FindSeriesOf(@"D:\Anime\Alpha\Season 1\Alpha - 02.mkv"));
        Assert.Null(library.FindSeriesOf(@"D:\Movies\Film.mkv"));
    }

    [Fact]
    public void Progress_by_path_covers_only_files_that_were_played()
    {
        using var db = new MediaDatabase(_dbPath);
        var library = new LibraryRepository(db);
        Play(db, @"D:\Show\01.mkv", "h1", watchedUtc: "2026-12-05 20:00:00");
        Play(db, @"D:\Show\02.mkv", "h2", position: 720, resumeUtc: "2026-12-05 20:30:00");
        Play(db, @"D:\Show\03.mkv", "h3"); // hashed (its folder was opened) but never played

        var progress = library.GetProgress([@"D:\Show\01.mkv", @"D:\Show\02.mkv", @"D:\Show\03.mkv", @"D:\Show\04.mkv"]);

        Assert.Equal(2, progress.Count);
        Assert.True(progress[@"D:\Show\01.mkv"].Watched);
        Assert.Equal(1, progress[@"D:\Show\01.mkv"].Fraction);
        Assert.True(progress[@"d:\show\02.MKV"].InProgress);
        Assert.Equal(0.5, progress[@"D:\Show\02.mkv"].Fraction, 3);
    }

    [Fact]
    public void Recent_files_are_newest_first_without_library_episodes()
    {
        using var db = new MediaDatabase(_dbPath);
        var library = new LibraryRepository(db);
        library.AddFolder(@"D:\Anime\Alpha", added: false);
        library.ReplaceSeries(@"D:\Anime\Alpha", [Series(@"D:\Anime\Alpha", "Alpha", ("", false, 2))]);

        library.RecordRecent(@"D:\Movies\First.mkv");
        library.RecordRecent(@"D:\Anime\Alpha\Alpha - 01.mkv");
        library.RecordRecent(@"D:\Movies\Second.mkv");
        db.Execute("UPDATE recent_files SET played_utc = '2026-12-01 10:00:00.000' WHERE path LIKE '%First.mkv'");
        db.Execute("UPDATE recent_files SET played_utc = '2026-12-02 10:00:00.000' WHERE path LIKE '%Alpha - 01.mkv'");
        db.Execute("UPDATE recent_files SET played_utc = '2026-12-03 10:00:00.000' WHERE path LIKE '%Second.mkv'");
        Play(db, @"D:\Movies\Second.mkv", "m2", position: 300, resumeUtc: "2026-12-03 10:05:00");

        var recent = library.GetRecent(10);

        Assert.Equal(["Second.mkv", "First.mkv"], recent.Select(file => file.FileName));
        Assert.True(recent[0].InProgress);
        Assert.Equal(@"D:\Movies", recent[0].SeasonPath);

        // Once the series is hidden its episode is a loose recent file again.
        library.SetHidden(@"D:\Anime\Alpha", hidden: true);
        Assert.Equal(["Second.mkv", "Alpha - 01.mkv", "First.mkv"], library.GetRecent(10).Select(file => file.FileName));

        library.RemoveRecent(@"D:\Movies\Second.mkv");
        Assert.Equal(2, library.GetRecent(10).Count);
    }

    [Fact]
    public void The_recent_list_keeps_only_the_newest()
    {
        using var db = new MediaDatabase(_dbPath);
        var library = new LibraryRepository(db);

        for (int i = 0; i < LibraryRepository.RecentFilesKept + 5; i++)
        {
            library.RecordRecent($@"D:\Movies\Film {i:00}.mkv");
            db.Execute(
                "UPDATE recent_files SET played_utc = @at WHERE path = @path",
                ("@at", $"2026-12-01 10:{i:00}:00.000"), ("@path", $@"D:\Movies\Film {i:00}.mkv"));
        }

        Assert.Equal((long)LibraryRepository.RecentFilesKept, Convert.ToInt64(db.ExecuteScalar("SELECT COUNT(*) FROM recent_files")));
        Assert.Equal($"Film {LibraryRepository.RecentFilesKept + 4:00}.mkv", library.GetRecent(1)[0].FileName);
    }

    [Fact]
    public void A_name_the_viewer_gives_a_series_shows_sorts_and_outlives_a_rescan()
    {
        using var db = new MediaDatabase(_dbPath);
        var library = new LibraryRepository(db);
        var found = new[] { Series(@"D:\Anime\DBZ Complete (1989)", "DBZ Complete (1989)", ("", false, 2)), Series(@"D:\Anime\Monster", "Monster", ("", false, 2)) };

        library.AddFolder(@"D:\Anime", added: true);
        library.ReplaceSeries(@"D:\Anime", found);
        library.SetTitle(@"D:\Anime\DBZ Complete (1989)", "  Zenkai Ball  ");

        var series = library.GetSeries();
        Assert.Equal(["Monster", "Zenkai Ball"], series.Select(s => s.Name));
        Assert.Equal("DBZ Complete (1989)", series[1].FolderName);
        Assert.Null(series[0].FolderName);

        library.ReplaceSeries(@"D:\Anime", found); // a rescan rewrites the scan's rows, not the viewer's choice
        Assert.Equal("Zenkai Ball", library.GetSeries()[1].Name);

        // A blank name, or the folder's own, is the folder's name again, and leaves nothing behind.
        library.SetTitle(@"D:\Anime\DBZ Complete (1989)", "DBZ Complete (1989)");
        Assert.Equal(["DBZ Complete (1989)", "Monster"], library.GetSeries().Select(s => s.Name));
        Assert.Null(library.GetSeries()[0].FolderName);
        Assert.Equal(0L, Convert.ToInt64(db.ExecuteScalar("SELECT COUNT(*) FROM series_looks")));

        library.SetTitle(@"D:\Anime\Monster", "M");
        library.SetTitle(@"D:\Anime\Monster", "   ");
        Assert.Equal(0L, Convert.ToInt64(db.ExecuteScalar("SELECT COUNT(*) FROM series_looks")));
    }

    [Fact]
    public void A_poster_the_viewer_chose_goes_over_the_automatic_one_until_taken_back()
    {
        using var db = new MediaDatabase(_dbPath);
        var library = new LibraryRepository(db);

        library.AddFolder(@"D:\Anime", added: true);
        library.ReplaceSeries(@"D:\Anime", [Series(@"D:\Anime\Monster", "Monster", ("", false, 2))]);
        library.SetPoster(@"D:\Anime\Monster", @"C:\data\posters\auto.jpg");

        Assert.False(library.GetSeries()[0].HasOwnPoster);
        Assert.Null(library.GetOwnPoster(@"D:\Anime\Monster"));

        library.SetOwnPoster(@"D:\Anime\Monster", @"C:\data\posters\own-1.png");
        library.SetTitle(@"D:\Anime\Monster", "Monster (2004)");

        var series = library.GetSeries()[0];
        Assert.True(series.HasOwnPoster);
        Assert.Equal(@"C:\data\posters\own-1.png", series.PosterPath);
        Assert.Equal(@"C:\data\posters\own-1.png", library.GetOwnPoster(@"d:\anime\monster"));

        library.SetPoster(@"D:\Anime\Monster", @"C:\data\posters\auto-2.jpg"); // what the scan does
        Assert.Equal(@"C:\data\posters\own-1.png", library.GetSeries()[0].PosterPath);

        library.SetOwnPoster(@"D:\Anime\Monster", null);
        series = library.GetSeries()[0];
        Assert.False(series.HasOwnPoster);
        Assert.Equal(@"C:\data\posters\auto-2.jpg", series.PosterPath);
        Assert.Equal("Monster (2004)", series.Name); // the name stays
    }

    [Fact]
    public void A_series_root_has_one_id_whichever_season_is_open()
    {
        using var db = new MediaDatabase(_dbPath);
        var identity = new SeriesIdentityRepository(db);
        var settings = new SettingsRepository(db);

        string seasonOne = identity.Resolve(@"D:\Anime\Show\Season 1", "hash-s1e1");
        string seasonTwo = identity.Resolve(@"D:\Anime\Show\Season 2", "hash-s2e1");
        Assert.NotEqual(seasonOne, seasonTwo);

        string root = identity.ResolveFolder(@"D:\Anime\Show");
        Assert.NotEqual(seasonOne, root);
        Assert.Equal(root, identity.ResolveFolder(@"D:\Anime\Show"));
        Assert.Equal(root, identity.Find(@"D:\Anime\Show"));

        // What is stored under the root is there for both seasons; the seasons keep their own ids.
        settings.SetSeriesValue(root, "Show", PlayerSettingsCodec.KeyAutoSkipIntro, "true");
        Assert.Equal("true", settings.GetSeries(identity.ResolveFolder(@"D:\Anime\Show"))[PlayerSettingsCodec.KeyAutoSkipIntro]);
        Assert.Empty(settings.GetSeries(seasonTwo));
        Assert.Equal(seasonOne, identity.Resolve(@"D:\Anime\Show\Season 1", "hash-s1e2"));

        // A folder that already is a series keeps its id.
        Assert.Equal(seasonOne, identity.ResolveFolder(@"D:\Anime\Show\Season 1"));
    }

    [Fact]
    public void A_v5_store_gains_the_library_tables_and_keeps_its_data()
    {
        using (var db = new MediaDatabase(_dbPath))
        {
            new ResumeRepository(db).Save("hash-1", 120, 1440);
            db.Execute("DROP TABLE library_folders");
            db.Execute("DROP TABLE library_series");
            db.Execute("DROP TABLE library_episodes");
            db.Execute("DROP TABLE recent_files");
            db.Execute("PRAGMA user_version = 5");
        }

        using (var db = new MediaDatabase(_dbPath))
        {
            Assert.Equal((long)MediaDatabase.CurrentSchemaVersion, Convert.ToInt64(db.ExecuteScalar("PRAGMA user_version")));
            Assert.Equal(120, new ResumeRepository(db).Get("hash-1")?.PositionSeconds);

            var library = new LibraryRepository(db);
            library.AddFolder(@"D:\Anime", added: true);
            Assert.Single(library.GetFolders());
            Assert.Empty(library.GetSeries());
            Assert.Empty(library.GetRecent(5));
        }
    }
}
