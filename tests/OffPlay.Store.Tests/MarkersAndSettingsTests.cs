using OffPlay.Core.Markers;
using OffPlay.Core.Settings;

namespace OffPlay.Store.Tests;

/// <summary>Marker persistence and settings storage round-trips.</summary>
public class MarkersAndSettingsTests : IDisposable
{
    private readonly string _dbPath;

    public MarkersAndSettingsTests()
    {
        _dbPath = Path.Combine(
            Directory.CreateTempSubdirectory("offplay-markers-").FullName,
            "store.db");
    }

    public void Dispose()
    {
        try { Directory.Delete(Path.GetDirectoryName(_dbPath)!, recursive: true); }
        catch (IOException) { /* best effort */ }
    }

    [Fact]
    public void Markers_upsert_list_filter_and_replace()
    {
        using var db = new MediaDatabase(_dbPath);
        var markers = new MarkerRepository(db);

        markers.Upsert(new Marker("hash-4", MarkerKind.Intro, MarkerSource.EmbeddedChapter, 5, 90));
        markers.Upsert(new Marker("hash-4", MarkerKind.Credits, MarkerSource.EmbeddedChapter, 2000, 2100));
        markers.Upsert(new Marker("hash-4", MarkerKind.Intro, MarkerSource.Manual, 6, 92)); // different source coexists

        Assert.Equal(3, markers.GetFor("hash-4").Count);

        var intros = markers.GetFor("hash-4", MarkerKind.Intro);
        Assert.Equal(2, intros.Count);
        Assert.All(intros, m => Assert.Equal(MarkerKind.Intro, m.Kind));

        // Same key upserts instead of duplicating:
        markers.Upsert(new Marker("hash-4", MarkerKind.Intro, MarkerSource.EmbeddedChapter, 5, 95));
        Assert.Equal(3, markers.GetFor("hash-4").Count);

        // Atomic per-source replacement (detection re-runs):
        markers.ReplaceAll("hash-4", MarkerSource.Manual,
            new[]
            {
                new Marker("hash-4", MarkerKind.Intro, MarkerSource.Manual, 10, 100),
                new Marker("hash-4", MarkerKind.Credits, MarkerSource.Manual, 1800, 1900),
            });

        Assert.Equal(4, markers.GetFor("hash-4").Count); // 2 untouched chapter markers + 2 new manual
        var manual = markers.GetFor("hash-4").Where(m => m.Source == MarkerSource.Manual).ToList();
        Assert.Equal(2, manual.Count);

        Assert.Throws<ArgumentException>(() => markers.ReplaceAll(
            "hash-4", MarkerSource.Manual,
            new[] { new Marker("OTHER-HASH", MarkerKind.Intro, MarkerSource.Manual, 1, 2) }));
    }

    [Fact]
    public void Settings_round_trip_global_and_series()
    {
        using var db = new MediaDatabase(_dbPath);
        var settings = new SettingsRepository(db);

        settings.SetGlobalValue(PlayerSettingsCodec.KeyAutoNext, "false");
        settings.SetGlobalValue(PlayerSettingsCodec.KeyUpNextCountdownSeconds, "20");

        var global = settings.GetGlobal();
        Assert.Equal("false", global[PlayerSettingsCodec.KeyAutoNext]);
        Assert.Equal("20", global[PlayerSettingsCodec.KeyUpNextCountdownSeconds]);

        settings.SetSeriesValue(@"D:\Media\Some Show", "Some Show", PlayerSettingsCodec.KeyAutoSkipIntro, "true");
        settings.SetSeriesValue(@"D:\Media\Some Show", "Some Show", PlayerSettingsCodec.KeyAutoNext, "false");
        settings.SetSeriesValue(@"D:\Media\Some Show", null, PlayerSettingsCodec.KeyAutoSkipIntro, "false");

        var series = settings.GetSeries(@"D:\Media\Some Show");
        Assert.Equal("false", series[PlayerSettingsCodec.KeyAutoSkipIntro]);
        Assert.Equal("false", series[PlayerSettingsCodec.KeyAutoNext]);
    }

    [Fact]
    public void Settings_codec_overlays_rows_on_baseline()
    {
        var baseline = new PlayerSettings();

        var loaded = PlayerSettingsCodec.ToOverlay(
            new Dictionary<string, string>
            {
                [PlayerSettingsCodec.KeyAutoSkipIntro] = "true",
                [PlayerSettingsCodec.KeyAutoSkipRecap] = "true",
                [PlayerSettingsCodec.KeyUpNextCountdownSeconds] = "15",
                [PlayerSettingsCodec.KeyStillWatchingAfterNAutoPlays] = "not-a-number", // ignored, keeps default
            },
            baseline);

        Assert.True(loaded.AutoSkipIntro);
        Assert.True(loaded.AutoSkipRecap);
        Assert.True(loaded.UpNextAtCredits); // on unless a row says otherwise
        Assert.Equal(15, loaded.UpNextCountdownSeconds);
        Assert.Equal(baseline.StillWatchingAfterNAutoPlays, loaded.StillWatchingAfterNAutoPlays);

        Assert.Equal(10, PlayerSettingsCodec.FromGlobal(loaded).Count);
        Assert.Equal(8, PlayerSettingsCodec.FromSeriesOverlay(loaded).Count); // still-watching is global-only per the plan matrix
    }
}
