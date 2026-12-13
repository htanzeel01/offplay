using OffPlay.Core.Files;
using OffPlay.Core.Markers;
using OffPlay.Store;

namespace OffPlay.Store.Tests;

/// <summary>Schema v4: versioned detection stamps, per-kind marker replacement, the path-to-hash cache.</summary>
public sealed class SchemaV4Tests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "offplay-v4test-" + Guid.NewGuid().ToString("N"));
    private readonly string _dbPath;

    public SchemaV4Tests()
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
    public void A_stamp_from_another_detector_version_does_not_count()
    {
        using var db = new MediaDatabase(_dbPath);
        var old = new AnalysisCacheRepository(db, detectorVersion: 1);
        var current = new AnalysisCacheRepository(db, detectorVersion: 2);

        old.MarkAnalyzed("h", MarkerSource.AudioFingerprint);

        Assert.True(old.IsAnalyzed("h", MarkerSource.AudioFingerprint));
        Assert.False(current.IsAnalyzed("h", MarkerSource.AudioFingerprint));

        current.MarkAnalyzed("h", MarkerSource.AudioFingerprint); // re-analysed: the stamp moves on
        Assert.True(current.IsAnalyzed("h", MarkerSource.AudioFingerprint));
        Assert.False(old.IsAnalyzed("h", MarkerSource.AudioFingerprint));
    }

    [Fact]
    public void Purge_removes_other_versions_detected_markers_and_nothing_else()
    {
        using var db = new MediaDatabase(_dbPath);
        var markers = new MarkerRepository(db);
        var old = new AnalysisCacheRepository(db, detectorVersion: 1);
        var current = new AnalysisCacheRepository(db, detectorVersion: 2);

        // "stale": analysed by the old detector. "fresh": by the current one. "loose": never stamped.
        markers.Upsert(new Marker("stale", MarkerKind.Intro, MarkerSource.AudioFingerprint, 197, 285, 0.99));
        markers.Upsert(new Marker("stale", MarkerKind.Credits, MarkerSource.BlackFrameSilence, 1300, 1453));
        markers.Upsert(new Marker("stale", MarkerKind.Intro, MarkerSource.Manual, 0, 90));
        markers.Upsert(new Marker("stale", MarkerKind.Credits, MarkerSource.EmbeddedChapter, 1350, 1450));
        old.MarkAnalyzed("stale", MarkerSource.AudioFingerprint);
        old.MarkAnalyzed("stale", MarkerSource.BlackFrameSilence);

        markers.Upsert(new Marker("fresh", MarkerKind.Intro, MarkerSource.AudioFingerprint, 0, 110, 1.0));
        current.MarkAnalyzed("fresh", MarkerSource.AudioFingerprint);

        markers.Upsert(new Marker("loose", MarkerKind.Intro, MarkerSource.AudioFingerprint, 0, 50, 0.7));

        Assert.Equal(3, current.PurgeOtherVersions());

        Assert.Equal(
            new[] { MarkerSource.EmbeddedChapter, MarkerSource.Manual },
            markers.GetFor("stale").Select(m => m.Source).Order());
        Assert.Single(markers.GetFor("fresh"));
        Assert.Empty(markers.GetFor("loose"));
        Assert.False(old.IsAnalyzed("stale", MarkerSource.AudioFingerprint)); // the old stamps are gone too
        Assert.True(current.IsAnalyzed("fresh", MarkerSource.AudioFingerprint));
        Assert.Equal(0, current.PurgeOtherVersions()); // nothing left to do
    }

    [Fact]
    public void Replace_swaps_one_kind_and_leaves_the_other()
    {
        using var db = new MediaDatabase(_dbPath);
        var markers = new MarkerRepository(db);
        markers.Upsert(new Marker("h", MarkerKind.Intro, MarkerSource.AudioFingerprint, 0, 100, 0.9));
        markers.Upsert(new Marker("h", MarkerKind.Credits, MarkerSource.AudioFingerprint, 1300, 1400, 0.9));
        markers.Upsert(new Marker("h", MarkerKind.Intro, MarkerSource.Manual, 5, 95));

        markers.Replace("h", MarkerSource.AudioFingerprint, MarkerKind.Intro,
            [new Marker("h", MarkerKind.Intro, MarkerSource.AudioFingerprint, 0, 110, 1.0)]);

        var all = markers.GetFor("h");
        Assert.Equal(3, all.Count);
        Assert.Equal(110, all.Single(m => m.Kind == MarkerKind.Intro && m.Source == MarkerSource.AudioFingerprint).EndSeconds);
        Assert.Contains(all, m => m.Kind == MarkerKind.Credits);
        Assert.Contains(all, m => m.Source == MarkerSource.Manual);

        markers.Replace("h", MarkerSource.AudioFingerprint, MarkerKind.Intro, []);
        Assert.DoesNotContain(markers.GetFor("h"), m => m.Kind == MarkerKind.Intro && m.Source == MarkerSource.AudioFingerprint);

        Assert.Throws<ArgumentException>(() => markers.Replace("h", MarkerSource.AudioFingerprint, MarkerKind.Intro,
            [new Marker("h", MarkerKind.Credits, MarkerSource.AudioFingerprint, 1, 2)]));
    }

    [Fact]
    public void A_file_is_hashed_once_and_again_only_when_it_changes()
    {
        using var db = new MediaDatabase(_dbPath);
        var files = new FilesRepository(db);
        string file = Path.Combine(_folder, "Episode 01.mkv");
        File.WriteAllBytes(file, [1, 2, 3, 4]);
        File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        string first = files.GetOrComputeHash(file);
        Assert.Equal(FileHasher.ComputeHash(file), first);

        // Same size, same modified time: the remembered hash is used, the file is not read.
        File.WriteAllBytes(file, [9, 9, 9, 9]);
        File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(first, files.GetOrComputeHash(file));

        // A different modified time: read again.
        File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        string second = files.GetOrComputeHash(file);
        Assert.NotEqual(first, second);
        Assert.Equal(FileHasher.ComputeHash(file), second);

        // The cache is by path, case-insensitively, as Windows paths are.
        Assert.Equal(second, files.GetOrComputeHash(file.ToUpperInvariant()));
    }

    [Fact]
    public void A_hash_read_outside_the_store_is_remembered_the_same_way()
    {
        using var db = new MediaDatabase(_dbPath);
        var files = new FilesRepository(db);
        string file = Path.Combine(_folder, "Episode 02.mkv");
        File.WriteAllBytes(file, [5, 6, 7, 8]);

        Assert.Null(files.TryGetKnownHash(file));

        string computed = FileHasher.ComputeHash(file);
        Assert.Equal(computed, files.GetOrComputeHash(file, computed));
        Assert.Equal(computed, files.TryGetKnownHash(file));

        // Once remembered, a caller's hash is not needed and not used.
        Assert.Equal(computed, files.GetOrComputeHash(file, "v2-ignored"));

        File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        Assert.Null(files.TryGetKnownHash(file));
    }

    [Fact]
    public void A_version_3_store_upgrades_in_place_and_keeps_its_stamps_as_version_1()
    {
        using (var db = new MediaDatabase(_dbPath))
        {
            // Put the store back the way version 3 left it.
            db.Execute("DROP TABLE file_paths");
            db.Execute("DROP TABLE analysis_done");
            db.Execute(
                """
                CREATE TABLE analysis_done (
                    file_hash TEXT NOT NULL,
                    source    TEXT NOT NULL CHECK (source IN ('audio_fingerprint', 'black_frame')),
                    done_utc  TEXT NOT NULL DEFAULT (datetime('now')),
                    PRIMARY KEY (file_hash, source))
                """);
            db.Execute("INSERT INTO analysis_done (file_hash, source) VALUES ('h', 'audio_fingerprint')");
            db.Execute("PRAGMA user_version = 3");
        }

        using (var db = new MediaDatabase(_dbPath))
        {
            Assert.Equal((long)MediaDatabase.CurrentSchemaVersion, Convert.ToInt64(db.ExecuteScalar("PRAGMA user_version")));
            Assert.True(new AnalysisCacheRepository(db, detectorVersion: 1).IsAnalyzed("h", MarkerSource.AudioFingerprint));
            Assert.False(new AnalysisCacheRepository(db, detectorVersion: 2).IsAnalyzed("h", MarkerSource.AudioFingerprint));

            string file = Path.Combine(_folder, "a.mkv");
            File.WriteAllBytes(file, [1]);
            Assert.StartsWith(FileHasher.CurrentPrefix, new FilesRepository(db).GetOrComputeHash(file));
        }

        using (var db = new MediaDatabase(_dbPath))
        {
            // An upgrade interrupted before the version was bumped runs again without harm.
            db.Execute("PRAGMA user_version = 3");
        }

        using (var db = new MediaDatabase(_dbPath))
            Assert.Equal((long)MediaDatabase.CurrentSchemaVersion, Convert.ToInt64(db.ExecuteScalar("PRAGMA user_version")));
    }
}
