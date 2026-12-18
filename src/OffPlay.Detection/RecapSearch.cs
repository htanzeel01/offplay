using OffPlay.Core.Markers;
using OffPlay.Store;

namespace OffPlay.Detection;

/// <summary>Where an episode's intro lies and its credits begin, as far as is known.</summary>
public readonly record struct EpisodeSections(double? IntroStart, double? IntroEnd, double? CreditsStart)
{
    /// <summary>An opening is one that starts in the first five minutes; the credits, the first ones marked.</summary>
    public static EpisodeSections From(IEnumerable<Marker> markers)
    {
        Marker? intro = null, credits = null;
        foreach (Marker marker in markers)
        {
            if (intro is null && marker.Kind == MarkerKind.Intro && marker.StartSeconds < 300)
                intro = marker;
            else if (credits is null && marker.Kind == MarkerKind.Credits)
                credits = marker;
        }

        return new EpisodeSections(intro?.StartSeconds, intro?.EndSeconds, credits?.StartSeconds);
    }
}

/// <summary>
/// One search for the recap of an episode, against the episode before it (see
/// <see cref="RecapFinder"/>): reads the pictures with ffmpeg and stores the answer, "none"
/// included, so a pair of files is searched once. Used by the player for the episode on screen
/// and the next one, and by the worker for the rest of the folder.
/// </summary>
public static class RecapSearch
{
    /// <summary>True when the store has a current answer for this pair, whether or not there was a recap.</summary>
    public static bool IsDone(RecapRepository repository, string episodeHash, string previousHash)
        => repository.Get(episodeHash) is { FinderVersion: RecapFinder.Version } done && done.PreviousHash == previousHash;

    /// <summary>
    /// True when detection has finished with the file, so its intro and credits are as known as
    /// they will be. An answer worked out before that is not kept: without the previous episode's
    /// credits its last two minutes are left out as a guess, and with them, often, the very
    /// scene the recap repeats (Dec 15, 2026: a "none" that stuck for good).
    /// </summary>
    public static bool IsSettled(MediaDatabase database, string hash)
        => new AnalysisCacheRepository(database, DetectionService.DetectorVersion).IsAnalyzed(hash, MarkerSource.AudioFingerprint);

    /// <summary>
    /// The recap in <paramref name="head"/> (an episode's frames from its start, or from its
    /// intro's end) given <paramref name="earlier"/>, the frames of the episode before.
    /// </summary>
    public static RecapSpan? FindIn(IReadOnlyList<FrameSignature> head, IReadOnlyList<FrameSignature> earlier, EpisodeSections episode)
    {
        double headStart = episode.IntroEnd ?? 0;
        RecapSpan? found = RecapFinder.Find(
            head.Where(frame => frame.Seconds >= headStart).ToList(), earlier, headStart, afterIntro: episode.IntroEnd is not null);

        if (BeforeIntro(episode) is { } introStart
            && RecapFinder.Find(head.Where(frame => frame.Seconds < introStart).ToList(), earlier, 0) is { } first
            && (found is null || first.Frames > found.Value.Frames))
        {
            found = first;
        }

        return found;
    }

    /// <summary>Where the intro starts, when there is room before it for a recap; otherwise null.</summary>
    private static double? BeforeIntro(EpisodeSections episode)
        => episode.IntroStart is { } introStart && episode.IntroEnd is not null && introStart >= RecapFinder.LeastSeconds
            ? introStart
            : null;

    /// <summary>
    /// Finds and stores the recap of <paramref name="episodePath"/>. Two places are looked at:
    /// the minutes after the intro ("last time on …" in most anime), and, when the intro starts
    /// later than a recap could last, the part before it ("Previously on …" in most other
    /// series). The larger stretch wins.
    /// </summary>
    public static async Task<RecapSpan?> FindAndStoreAsync(
        string ffmpeg,
        RecapRepository repository,
        string previousPath,
        string previousHash,
        EpisodeSections previous,
        string episodePath,
        string episodeHash,
        EpisodeSections episode,
        int threads,
        CancellationToken token,
        bool store = true)
    {
        string scratch = Path.Combine(Path.GetTempPath(), "offplay-recap-" + Guid.NewGuid().ToString("N")[..8] + ".bin");
        try
        {
            return await FindAndStoreAsync(
                async (path, start, length, cancel) => RecapFinder.Read(
                    await MediaTools.ReadFrameSignaturesAsync(ffmpeg, path, start, length, scratch, threads, cancel), start),
                repository, previousPath, previousHash, previous, episodePath, episodeHash, episode, token, store);
        }
        finally
        {
            try
            {
                File.Delete(scratch);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// <see cref="FindAndStoreAsync(string, RecapRepository, string, string, EpisodeSections, string, string, EpisodeSections, int, CancellationToken, bool)"/>
    /// with any way of reading pictures: <paramref name="readFrames"/> gets a file, the second to
    /// start at and how many seconds to read (null: to the end), and returns the frames from
    /// there, two a second (the phone reads them with its own video decoders).
    /// </summary>
    public static async Task<RecapSpan?> FindAndStoreAsync(
        Func<string, double, double?, CancellationToken, Task<IReadOnlyList<FrameSignature>>> readFrames,
        RecapRepository repository,
        string previousPath,
        string previousHash,
        EpisodeSections previous,
        string episodePath,
        string episodeHash,
        EpisodeSections episode,
        CancellationToken token,
        bool store = true)
    {
        double headStart = episode.IntroEnd ?? 0;
        double readFrom = BeforeIntro(episode) is null ? headStart : 0;
        double bodyStart = previous.IntroEnd ?? 0;

        IReadOnlyList<FrameSignature> head = await readFrames(episodePath, readFrom, headStart - readFrom + RecapFinder.HeadSeconds, token);
        IReadOnlyList<FrameSignature> body = await readFrames(previousPath, bodyStart, null, token);

        // The previous episode's credits, and the preview of this one that often follows
        // them, are left out: a preview shows this episode's own pictures.
        double bodyEnd = previous.CreditsStart ?? (body.Count > 0 ? body[^1].Seconds - 120 : 0);
        var earlier = body.Where(frame => frame.Seconds < bodyEnd).ToList();

        RecapSpan? found = FindIn(head, earlier, episode);
        if (store) // otherwise the answer holds for this playing only, and the pair is searched again later
            repository.Save(new RecapResult(episodeHash, previousHash, found?.Start ?? 0, found?.End ?? 0, RecapFinder.Version));
        return found;
    }
}
