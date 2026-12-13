using OffPlay.Core.Files;
using OffPlay.Core.Markers;
using OffPlay.Store;

namespace OffPlay.Store.Tests;

/// <summary>Schema v5: series identity that survives a renamed folder, and the move from v1 to v2 file hashes.</summary>
public sealed class SchemaV5Tests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "offplay-v5test-" + Guid.NewGuid().ToString("N"));
    private readonly string _dbPath;

    public SchemaV5Tests()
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
    public void A_folder_keeps_its_series_and_a_new_folder_gets_its_own()
    {
        using var db = new MediaDatabase(_dbPath);
        var identity = new SeriesIdentityRepository(db);

        Assert.Null(identity.Find(@"D:\Shows\Alpha"));

        string alpha = identity.Resolve(@"D:\Shows\Alpha", "hash-a1");
        Assert.Equal(alpha, identity.Find(@"D:\Shows\Alpha"));
        Assert.Equal(alpha, identity.Find(@"d:\shows\ALPHA")); // paths compare as Windows compares them
        Assert.Equal(alpha, identity.Resolve(@"D:\Shows\Alpha", "hash-a2"));

        string beta = identity.Resolve(@"D:\Shows\Beta", "hash-b1");
        Assert.NotEqual(alpha, beta);
    }

    [Fact]
    public void A_renamed_folder_is_recognised_by_a_file_seen_before()
    {
        using var db = new MediaDatabase(_dbPath);
        var identity = new SeriesIdentityRepository(db);
        var settings = new SettingsRepository(db);

        string id = identity.Resolve(@"D:\Shows\Alpha", "hash-a1");
        identity.AddMembers(id, ["hash-a2", "hash-a3"]);
        settings.SetSeriesValue(id, "Alpha", PlayerSettingsCodec.KeyAutoSkipIntro, "True");

        // The folder is renamed: its path is unknown, and the viewer opens an episode never played.
        Assert.Null(identity.Find(@"D:\Shows\Alpha (2019)"));
        Assert.Equal(id, identity.Resolve(@"D:\Shows\Alpha (2019)", "hash-a3"));
        Assert.Equal(id, identity.Find(@"D:\Shows\Alpha (2019)"));
        Assert.Equal("True", settings.GetSeries(id)[PlayerSettingsCodec.KeyAutoSkipIntro]);
    }

    [Fact]
    public void A_file_stays_in_the_series_it_was_first_seen_in()
    {
        using var db = new MediaDatabase(_dbPath);
        var identity = new SeriesIdentityRepository(db);

        string alpha = identity.Resolve(@"D:\Shows\Alpha", "hash-a1");
        string beta = identity.Resolve(@"D:\Shows\Beta", "hash-b1");

        identity.AddMembers(beta, ["hash-a1"]); // a background pass must not steal it

        Assert.Equal(alpha, identity.Resolve(@"D:\Elsewhere", "hash-a1"));
    }

    [Fact]
    public void Marks_and_settings_stored_under_a_folder_path_by_an_earlier_build_are_kept()
    {
        const string folder = @"D:\Shows\Old Series";

        using var db = new MediaDatabase(_dbPath);
        new SettingsRepository(db).SetSeriesValue(folder, "Old Series", PlayerSettingsCodec.KeyAutoNext, "False");
        new SeriesMarkerRepository(db).Upsert(new SeriesMarker(folder, MarkerKind.Intro, MarkerSource.Manual, 10, 100));

        var identity = new SeriesIdentityRepository(db);
        string id = identity.Find(folder)!;

        Assert.Equal(folder, id);
        Assert.Equal(id, identity.Resolve(folder, "hash-1"));
        Assert.Single(new SeriesMarkerRepository(db).GetFor(id));

        // And from then on it follows the files, like any other series.
        Assert.Equal(id, identity.Resolve(@"E:\Moved\Old Series", "hash-1"));
    }

    [Fact]
    public void A_series_override_can_be_removed_again()
    {
        using var db = new MediaDatabase(_dbPath);
        var settings = new SettingsRepository(db);

        settings.SetSeriesValue("s", null, PlayerSettingsCodec.KeyAutoSkipIntro, "True");
        settings.SetSeriesValue("s", null, PlayerSettingsCodec.KeyAutoNext, "False");
        settings.DeleteSeriesValue("s", PlayerSettingsCodec.KeyAutoSkipIntro);

        Assert.Equal([PlayerSettingsCodec.KeyAutoNext], settings.GetSeries("s").Keys);
    }

    [Fact]
    public void A_file_hashed_by_an_earlier_build_moves_to_the_new_hash_with_everything_stored_for_it()
    {
        string file = Path.Combine(_folder, "Episode 01.mkv");
        File.WriteAllBytes(file, [1, 2, 3, 4]);
        var info = new FileInfo(file);
        string oldHash = FileHasher.ComputeLegacyHash(file);
        Assert.StartsWith("v1-", oldHash);

        using var db = new MediaDatabase(_dbPath);

        // The store as build 0.4.0 left it.
        db.Execute(
            "INSERT INTO file_paths (path, size_bytes, modified_ticks, file_hash) VALUES (@path, @size, @modified, @hash)",
            ("@path", info.FullName), ("@size", info.Length), ("@modified", info.LastWriteTimeUtc.Ticks), ("@hash", oldHash));
        new FilesRepository(db).Upsert(oldHash, info.Length, "Episode 01.mkv");
        new ResumeRepository(db).Save(oldHash, 300, 1400);
        new WatchedRepository(db).MarkWatched(oldHash);
        new MarkerRepository(db).Replace(oldHash, MarkerSource.AudioFingerprint, MarkerKind.Intro,
            [new Marker(oldHash, MarkerKind.Intro, MarkerSource.AudioFingerprint, 1, 110, 0.95)]);
        var stamps = new AnalysisCacheRepository(db, detectorVersion: 3);
        stamps.MarkAnalyzed(oldHash, MarkerSource.AudioFingerprint);

        var files = new FilesRepository(db);
        string newHash = files.GetOrComputeHash(file);

        Assert.StartsWith(FileHasher.CurrentPrefix, newHash);
        Assert.Equal(FileHasher.ComputeHash(file), newHash);
        Assert.Equal(newHash, files.GetOrComputeHash(file)); // remembered from now on

        Assert.Equal(300, new ResumeRepository(db).Get(newHash)!.PositionSeconds);
        Assert.True(new WatchedRepository(db).IsWatched(newHash));
        Assert.Equal("Episode 01.mkv", files.GetDisplayName(newHash));
        Assert.Single(new MarkerRepository(db).GetFor(newHash));
        Assert.True(stamps.IsAnalyzed(newHash, MarkerSource.AudioFingerprint));

        Assert.Null(new ResumeRepository(db).Get(oldHash));
        Assert.Empty(new MarkerRepository(db).GetFor(oldHash));
        Assert.False(files.Exists(oldHash));
    }

    [Fact]
    public void A_file_from_a_v030_store_with_no_path_for_it_keeps_its_place_and_watched_mark()
    {
        // v0.3.0 stored the old hash with the file's size, and no path (file_paths came in 0.4.0).
        string file = Path.Combine(_folder, "Episode 02.mkv");
        File.WriteAllBytes(file, Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray());
        var info = new FileInfo(file);
        string oldHash = FileHasher.ComputeLegacyHash(file);

        using var db = new MediaDatabase(_dbPath);
        new FilesRepository(db).Upsert(oldHash, info.Length, "Episode 02.mkv");
        new ResumeRepository(db).Save(oldHash, 113, 1400);
        new WatchedRepository(db).MarkWatched(oldHash);

        var files = new FilesRepository(db);
        string newHash = files.GetOrComputeHash(file);

        Assert.Equal(FileHasher.ComputeHash(file), newHash);
        Assert.Equal(113, new ResumeRepository(db).Get(newHash)!.PositionSeconds);
        Assert.True(new WatchedRepository(db).IsWatched(newHash));
        Assert.Null(new ResumeRepository(db).Get(oldHash));
        Assert.False(files.Exists(oldHash));
    }

    [Fact]
    public void Another_file_of_the_same_size_does_not_take_an_old_files_history()
    {
        string old = Path.Combine(_folder, "Old.mkv");
        string other = Path.Combine(_folder, "Other.mkv");
        File.WriteAllBytes(old, [1, 2, 3, 4]);
        File.WriteAllBytes(other, [4, 3, 2, 1]);
        string oldHash = FileHasher.ComputeLegacyHash(old);
        File.Delete(old);

        using var db = new MediaDatabase(_dbPath);
        new FilesRepository(db).Upsert(oldHash, 4, "Old.mkv");
        new ResumeRepository(db).Save(oldHash, 50, 1400);

        string newHash = new FilesRepository(db).GetOrComputeHash(other);

        Assert.Null(new ResumeRepository(db).Get(newHash));
        Assert.Equal(50, new ResumeRepository(db).Get(oldHash)!.PositionSeconds);
    }

    [Fact]
    public void A_version_4_store_upgrades_in_place()
    {
        using (var db = new MediaDatabase(_dbPath))
        {
            db.Execute("DROP TABLE series_folders");
            db.Execute("DROP TABLE series_members");
            db.Execute("PRAGMA user_version = 4");
        }

        using (var db = new MediaDatabase(_dbPath))
        {
            Assert.Equal((long)MediaDatabase.CurrentSchemaVersion, Convert.ToInt64(db.ExecuteScalar("PRAGMA user_version")));
            Assert.NotNull(new SeriesIdentityRepository(db).Resolve(@"D:\Shows\Alpha", "hash"));
        }
    }
}
