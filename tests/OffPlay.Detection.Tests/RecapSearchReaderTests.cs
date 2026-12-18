using OffPlay.Core.Markers;
using OffPlay.Detection;
using OffPlay.Store;

namespace OffPlay.Detection.Tests;

/// <summary>
/// The recap search with a frame reader of its own (the phone's video decoders): it reads the
/// same stretches as the ffmpeg search, leaves the previous episode's credits out and stores
/// the answer for the pair, "none" included.
/// </summary>
public sealed class RecapSearchReaderTests : IDisposable
{
    private const double Step = 1 / RecapFinder.SamplesPerSecond;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "offplay-recap-reader-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly MediaDatabase _database;

    public RecapSearchReaderTests()
    {
        Directory.CreateDirectory(_folder);
        _database = new MediaDatabase(Path.Combine(_folder, "store.db"));
    }

    public void Dispose()
    {
        _database.Dispose();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static ulong Picture(int number)
    {
        ulong x = (ulong)(number + 1) * 0x9E3779B97F4A7C15UL;
        x ^= x >> 31;
        x *= 0xBF58476D1CE4E5B9UL;
        x ^= x >> 29;
        return x;
    }

    /// <summary>A reader over two made-up files that notes what it was asked for.</summary>
    private sealed class Reader(Func<double, int> previousPicture, Func<double, int> episodePicture, double previousLength)
    {
        public List<(string Path, double Start, double? Length)> Asked { get; } = [];

        public Task<IReadOnlyList<FrameSignature>> Read(string path, double start, double? length, CancellationToken token)
        {
            Asked.Add((path, start, length));
            double end = length is { } l ? start + l : previousLength;
            Func<double, int> picture = path == "previous" ? previousPicture : episodePicture;
            var frames = new List<FrameSignature>();
            for (double second = start; second < end; second += Step)
                frames.Add(new FrameSignature(second, Picture(picture(second)), Plain: false));
            return Task.FromResult<IReadOnlyList<FrameSignature>>(frames);
        }
    }

    [Fact]
    public async Task The_head_after_the_intro_and_the_previous_episode_are_read_and_the_recap_stored()
    {
        // The previous episode: its own pictures (numbered by the half second). The episode: an
        // intro of its own to 110 s, then 70 s of the previous episode's minute 10, then new ones.
        var reader = new Reader(
            second => (int)(second * 2),
            second => second < 110 ? 50_000 + (int)(second * 2)
                : second < 180 ? (int)((600 + second - 110) * 2)
                : 90_000 + (int)(second * 2),
            previousLength: 1450);
        var repository = new RecapRepository(_database);

        RecapSpan? recap = await RecapSearch.FindAndStoreAsync(
            reader.Read, repository,
            "previous", "hash-previous", new EpisodeSections(0, 110, 1330),
            "episode", "hash-episode", new EpisodeSections(0, 110, 1330),
            CancellationToken.None);

        Assert.NotNull(recap);
        Assert.Equal(110, recap.Value.Start, 1);
        Assert.Equal(180, recap.Value.End, 1);

        // The head from the intro's end, five minutes; the previous episode from its intro's end to its end.
        Assert.Equal([("episode", 110.0, (double?)RecapFinder.HeadSeconds), ("previous", 110.0, (double?)null)], reader.Asked);

        RecapResult? stored = repository.Get("hash-episode");
        Assert.NotNull(stored);
        Assert.Equal("hash-previous", stored.PreviousHash);
        Assert.Equal(RecapFinder.Version, stored.FinderVersion);
        Assert.True(RecapSearch.IsDone(repository, "hash-episode", "hash-previous"));
    }

    [Fact]
    public async Task Pictures_from_the_previous_episodes_credits_are_no_recap_and_none_is_stored()
    {
        // The episode shows again what the previous one showed after 1330 s, in its credits
        // (where a preview of this episode usually is).
        var reader = new Reader(
            second => (int)(second * 2),
            second => second >= 110 && second < 180 ? (int)((1340 + second - 110) * 2) : 50_000 + (int)(second * 2),
            previousLength: 1450);
        var repository = new RecapRepository(_database);

        RecapSpan? recap = await RecapSearch.FindAndStoreAsync(
            reader.Read, repository,
            "previous", "hash-previous", new EpisodeSections(0, 110, 1330),
            "episode", "hash-episode", new EpisodeSections(0, 110, 1330),
            CancellationToken.None);

        Assert.Null(recap);
        Assert.True(RecapSearch.IsDone(repository, "hash-episode", "hash-previous"));
        Assert.False(repository.Get("hash-episode")!.Found);
    }

    [Fact]
    public async Task An_answer_from_before_detection_finished_is_used_but_not_kept()
    {
        // Dec 15, 2026: a "none" measured while the previous episode's credits were unknown
        // stood for good. Not stored, the pair is searched again once detection has finished.
        var reader = new Reader(second => (int)(second * 2), second => 50_000 + (int)(second * 2), previousLength: 1450);
        var repository = new RecapRepository(_database);

        RecapSpan? recap = await RecapSearch.FindAndStoreAsync(
            reader.Read, repository,
            "previous", "hash-previous", new EpisodeSections(0, 110, null),
            "episode", "hash-episode", new EpisodeSections(0, 110, 1330),
            CancellationToken.None,
            store: false);

        Assert.Null(recap);
        Assert.Null(repository.Get("hash-episode"));
        Assert.False(RecapSearch.IsDone(repository, "hash-episode", "hash-previous"));
    }

    [Fact]
    public void A_file_is_settled_once_the_current_detector_has_analysed_it()
    {
        Assert.False(RecapSearch.IsSettled(_database, "hash-episode"));

        new AnalysisCacheRepository(_database, DetectionService.DetectorVersion - 1).MarkAnalyzed("hash-episode", MarkerSource.AudioFingerprint);
        Assert.False(RecapSearch.IsSettled(_database, "hash-episode")); // an older detector's look does not count

        new AnalysisCacheRepository(_database, DetectionService.DetectorVersion).MarkAnalyzed("hash-episode", MarkerSource.AudioFingerprint);
        Assert.True(RecapSearch.IsSettled(_database, "hash-episode"));
    }
}
