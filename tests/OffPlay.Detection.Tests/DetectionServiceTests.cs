using System.Diagnostics;
using OffPlay.Core.Markers;
using OffPlay.Store;

namespace OffPlay.Detection.Tests;

/// <summary>
/// The whole pipeline on generated media: ffmpeg writes four small "episodes" (20 s shared
/// opening, 100 s of their own noise, 25 s shared credits, 5 s of their own), then the service
/// analyses the folder with the real tools. Needs lib\ffmpeg and lib\chromaprint; without them
/// the tests pass without checking anything, as the player itself runs without detection.
/// </summary>
public sealed class DetectionServiceTests : IDisposable
{
    private const double Opening = 20, Body = 100, Credits = 25, Tail = 5;
    private const double Duration = Opening + Body + Credits + Tail;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "offplay-detect-test-" + Guid.NewGuid().ToString("N"));
    private readonly MediaDatabase _database;

    public DetectionServiceTests()
    {
        Directory.CreateDirectory(_folder);
        _database = new MediaDatabase(Path.Combine(_folder, "store.db"));
    }

    public void Dispose()
    {
        _database.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string Episode(int number) => Episode(number, twoTracks: false, ownFirstTrack: false);

    /// <param name="twoTracks">Write the audio twice, as two tracks.</param>
    /// <param name="ownFirstTrack">Make the first track this episode's own noise from end to end.</param>
    /// <param name="openingSeed">Episodes with the same seed share their opening; likewise <paramref name="creditsSeed"/>.</param>
    private string Episode(int number, bool twoTracks, bool ownFirstTrack, int openingSeed = 1, int creditsSeed = 2)
    {
        string path = Path.Combine(_folder, $"Show - S01E{number:00}.mkv");
        string Noise(double seconds, int seed) => $"anoisesrc=d={seconds}:c=pink:seed={seed}:a=0.5:r=22050";

        var arguments = new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-y",
            "-f", "lavfi", "-i", Noise(Opening, openingSeed),
            "-f", "lavfi", "-i", Noise(Body, 100 + number),
            "-f", "lavfi", "-i", Noise(Credits, creditsSeed),
            "-f", "lavfi", "-i", Noise(Tail, 200 + number),
        };

        if (ownFirstTrack)
            arguments.AddRange(["-f", "lavfi", "-i", Noise(Duration, 300 + number), "-filter_complex", "[0][1][2][3]concat=n=4:v=0:a=1[shared]", "-map", "4:a", "-map", "[shared]"]);
        else if (twoTracks)
            arguments.AddRange(["-filter_complex", "[0][1][2][3]concat=n=4:v=0:a=1,asplit[first][second]", "-map", "[first]", "-map", "[second]"]);
        else
            arguments.AddRange(["-filter_complex", "[0][1][2][3]concat=n=4:v=0:a=1"]);

        arguments.AddRange(["-ac", "1", "-c:a", "flac", path]);

        var start = new ProcessStartInfo(NativeTools.Ffmpeg!) { UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return path;
    }

    private IReadOnlyList<Marker> Detected(string hash)
        => new MarkerRepository(_database).GetFor(hash).Where(m => m.Source == MarkerSource.AudioFingerprint).ToList();

    private static void AssertPlaced(IReadOnlyList<Marker> markers)
    {
        Marker intro = Assert.Single(markers, m => m.Kind == MarkerKind.Intro);
        Assert.Equal(0, intro.StartSeconds);
        Assert.InRange(intro.EndSeconds, Opening - 2, Opening + 1);

        Marker credits = Assert.Single(markers, m => m.Kind == MarkerKind.Credits);
        Assert.InRange(credits.StartSeconds, Opening + Body - 1.5, Opening + Body + 2);
        Assert.InRange(credits.EndSeconds, Duration - 0.5, Duration + 0.5); // 5 s from the end: runs to the end
    }

    [Fact]
    public async Task Finds_the_opening_and_credits_of_every_episode_and_does_the_work_once()
    {
        if (!NativeTools.AllPresent)
            return;

        var paths = Enumerable.Range(1, 4).Select(Episode).ToList();
        var service = new DetectionService(_database);
        var announced = new List<string>();

        FolderAnalysis first = await service.AnalyzeFolderAsync(paths, announced.Add, startIndex: 2);

        Assert.Equal((4, 0, 0), (first.Analyzed, first.AlreadyDone, first.Failed));
        Assert.Equal(paths[2], announced[0]); // D-04: the watched episode is written first, not last
        foreach (string path in paths)
        {
            var markers = Detected(first.Hashes[path]);
            AssertPlaced(markers);
            Assert.All(markers, m => Assert.True(m.IsTrustedForAutoSkip)); // every episode has two neighbours that agree
        }

        FolderAnalysis second = await service.AnalyzeFolderAsync(paths, announced.Add);
        Assert.Equal((0, 4, 0), (second.Analyzed, second.AlreadyDone, second.Failed));

        // D-13: a file added later is analysed against neighbours that were already done.
        paths.Add(Episode(5));
        FolderAnalysis third = await service.AnalyzeFolderAsync(paths);
        Assert.Equal((1, 4, 0), (third.Analyzed, third.AlreadyDone, third.Failed));
        AssertPlaced(Detected(third.Hashes[paths[4]]));
    }

    [Fact]
    public async Task An_episode_whose_first_audio_track_is_a_different_mix_is_placed_from_its_second()
    {
        if (!NativeTools.AllPresent)
            return;

        // Seen on a real series: one episode's first track shared almost nothing with its
        // neighbours, while its second track carried the same opening and credits as theirs.
        var paths = Enumerable.Range(1, 4).Select(n => Episode(n, twoTracks: true, ownFirstTrack: n == 2)).ToList();
        var service = new DetectionService(_database);

        FolderAnalysis result = await service.AnalyzeFolderAsync(paths);

        Assert.Equal((4, 0, 0), (result.Analyzed, result.AlreadyDone, result.Failed));
        foreach (string path in paths)
        {
            var markers = Detected(result.Hashes[path]);
            AssertPlaced(markers);
            Assert.All(markers, m => Assert.True(m.IsTrustedForAutoSkip));
        }
    }

    [Fact]
    public async Task What_only_two_episodes_of_a_folder_share_is_not_offered_as_an_opening()
    {
        if (!NativeTools.AllPresent)
            return;

        // Seen on a real series with no opening at all: two episodes out of thirteen shared 25 s
        // (one recaps the other), and a "Skip Intro" appeared over story in both.
        var paths = Enumerable.Range(1, 5)
            .Select(n => Episode(n, twoTracks: false, ownFirstTrack: false,
                openingSeed: n <= 2 ? 1 : 10 + n, creditsSeed: n <= 2 ? 2 : 20 + n))
            .ToList();
        var service = new DetectionService(_database);

        FolderAnalysis result = await service.AnalyzeFolderAsync(paths);

        // Looked at and found to have nothing, which is remembered. (The run's totals are not
        // asserted: with no credits placed the black-frame tier runs too, and these generated
        // files have no picture for it to read.)
        var stamps = new AnalysisCacheRepository(_database, DetectionService.DetectorVersion);
        foreach (string path in paths)
        {
            Assert.Empty(Detected(result.Hashes[path]));
            Assert.True(stamps.IsAnalyzed(result.Hashes[path], MarkerSource.AudioFingerprint));
        }
    }

    [Fact]
    public async Task In_a_folder_of_two_the_shared_section_is_offered_as_a_button_and_never_skipped_unasked()
    {
        if (!NativeTools.AllPresent)
            return;

        var paths = Enumerable.Range(1, 2).Select(Episode).ToList();
        var service = new DetectionService(_database);

        FolderAnalysis result = await service.AnalyzeFolderAsync(paths);

        foreach (string path in paths)
        {
            var markers = Detected(result.Hashes[path]);
            AssertPlaced(markers);
            Assert.All(markers, m => Assert.False(m.IsTrustedForAutoSkip)); // one neighbour is not agreement
        }
    }

    [Fact]
    public async Task An_unreadable_file_is_reported_and_not_remembered_as_checked()
    {
        if (!NativeTools.AllPresent)
            return;

        var paths = Enumerable.Range(1, 3).Select(Episode).ToList();
        string broken = Path.Combine(_folder, "Show - S01E04.mkv");
        File.WriteAllText(broken, "this is not a video");
        paths.Add(broken);

        var service = new DetectionService(_database);
        FolderAnalysis result = await service.AnalyzeFolderAsync(paths);

        Assert.Equal(3, result.Analyzed);
        Assert.Equal(1, result.Failed);
        Assert.False(new AnalysisCacheRepository(_database, DetectionService.DetectorVersion)
            .IsAnalyzed(result.Hashes[broken], MarkerSource.AudioFingerprint));
        AssertPlaced(Detected(result.Hashes[paths[0]]));
    }

    [Fact]
    public async Task A_cancelled_run_stops_and_leaves_no_temp_folder()
    {
        if (!NativeTools.AllPresent)
            return;

        var paths = Enumerable.Range(1, 3).Select(Episode).ToList();
        var service = new DetectionService(_database);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        int before = Directory.GetDirectories(Path.GetTempPath(), "offplay-detect-*").Length;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.AnalyzeFolderAsync(paths, cancellationToken: cancel.Token));
        Assert.Equal(before, Directory.GetDirectories(Path.GetTempPath(), "offplay-detect-*").Length);
    }

    [Fact]
    public void A_new_detector_version_discards_what_the_old_one_wrote()
    {
        // D-10: the store holds a wrong fingerprint marker stamped by detector version 1.
        var markers = new MarkerRepository(_database);
        markers.Upsert(new Marker("old", MarkerKind.Intro, MarkerSource.AudioFingerprint, 197.6, 285.3, 0.99));
        markers.Upsert(new Marker("old", MarkerKind.Intro, MarkerSource.Manual, 1, 90));
        new AnalysisCacheRepository(_database, detectorVersion: 1).MarkAnalyzed("old", MarkerSource.AudioFingerprint);

        var service = new DetectionService(_database);

        Assert.Equal(1, service.StaleMarkersRemoved);
        Marker kept = Assert.Single(markers.GetFor("old"));
        Assert.Equal(MarkerSource.Manual, kept.Source); // the viewer's own mark is never touched
        Assert.False(new AnalysisCacheRepository(_database, DetectionService.DetectorVersion)
            .IsAnalyzed("old", MarkerSource.AudioFingerprint));
    }
}
