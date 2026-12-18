using System.Numerics;

namespace OffPlay.Detection;

/// <summary>
/// One sampled frame of a video: when it is shown, a 64-bit picture of its light and dark, and
/// whether it is too plain (black, a fade, one flat colour) to be compared with anything.
/// </summary>
public readonly record struct FrameSignature(double Seconds, ulong Hash, bool Plain);

/// <summary>Where an episode shows the previous one again.</summary>
public readonly record struct RecapSpan(double Start, double End, int Frames);

/// <summary>
/// Finds the recap at the head of an episode ("last time on …").
///
/// Intros and credits repeat the same sound in every episode, so they are found by ear. A recap
/// is the opposite: its sound is new (a narrator, other music) but its pictures were all shown in
/// the episode before. So the head of the episode is compared, frame by frame, with the whole
/// previous episode: a stretch near the start in which most frames were seen before is the recap,
/// and it ends where the frames stop being familiar (in most series, at the title card).
///
/// Measured on a 35-episode season: the stretch found ends on the title card or a few seconds
/// before it, never after it. That is right for a button the viewer presses; nothing here is
/// sure enough to skip on its own.
/// </summary>
public static class RecapFinder
{
    /// <summary>Raised when the method changes, so stored answers are worked out again.</summary>
    public const int Version = 3; // 2: a recap before the intro is looked for too; 3: answers from before detection finished are dropped

    public const int FrameWidth = 9;
    public const int FrameHeight = 8;
    public const double SamplesPerSecond = 2;

    /// <summary>How much of the episode is looked at, from the end of its intro.</summary>
    public const double HeadSeconds = 300;

    /// <summary>Two frames are the same picture when at most this many of their 64 bits differ.</summary>
    private const int SamePictureBits = 9;

    /// <summary>Frames at the same place in both episodes are the series' own furniture (the intro, a sponsor card), not a recap.</summary>
    private const double SamePlaceSeconds = 30;

    private const double AloneSeconds = 2;
    private const double StretchGapSeconds = 12;
    private const double JoinGapSeconds = 20;
    private const int JoinFrames = 3;
    private const int LeastFrames = 12;
    /// <summary>The shortest stretch that counts as a recap.</summary>
    public const double LeastSeconds = 15;
    private const double MostSeconds = 240;
    private const double LatestStartSeconds = 180;
    private const double FromTheTopSeconds = 20;
    private const double FromTheIntroSeconds = 60;

    /// <summary>
    /// Turns raw 9×8 grey frames, as ffmpeg writes them one after another, into signatures.
    /// Frame n is at <paramref name="startSeconds"/> + n ÷ <see cref="SamplesPerSecond"/>.
    /// </summary>
    public static IReadOnlyList<FrameSignature> Read(ReadOnlySpan<byte> raw, double startSeconds)
    {
        const int size = FrameWidth * FrameHeight;
        var result = new List<FrameSignature>(raw.Length / size);

        for (int offset = 0; offset + size <= raw.Length; offset += size)
        {
            ReadOnlySpan<byte> frame = raw.Slice(offset, size);

            // Each bit says whether a pixel is brighter than the one to its left: the shape of
            // the picture, whatever its overall brightness or the encoder did to it.
            ulong hash = 0;
            int bit = 0;
            for (int y = 0; y < FrameHeight; y++)
            {
                for (int x = 0; x < FrameWidth - 1; x++, bit++)
                {
                    if (frame[(y * FrameWidth) + x + 1] > frame[(y * FrameWidth) + x])
                        hash |= 1UL << bit;
                }
            }

            double sum = 0, squares = 0;
            foreach (byte pixel in frame)
            {
                sum += pixel;
                squares += pixel * (double)pixel;
            }

            double mean = sum / size;
            double deviation = Math.Sqrt(Math.Max(0, (squares / size) - (mean * mean)));

            result.Add(new FrameSignature(startSeconds + (result.Count / SamplesPerSecond), hash, deviation < 6));
        }

        return result;
    }

    /// <summary>
    /// The recap in <paramref name="head"/> (the frames of an episode from <paramref name="headStart"/>
    /// on), given the frames of the episode before it; null when there is none to be sure of.
    /// <paramref name="afterIntro"/> says that <paramref name="headStart"/> is where the intro ends.
    /// </summary>
    public static RecapSpan? Find(IReadOnlyList<FrameSignature> head, IReadOnlyList<FrameSignature> previous, double headStart, bool afterIntro = false)
    {
        FrameSignature[] earlier = previous.Where(frame => !frame.Plain).ToArray();
        if (earlier.Length == 0)
            return null;

        var seenBefore = new List<double>();
        foreach (FrameSignature frame in head)
        {
            if (frame.Plain)
                continue;

            foreach (FrameSignature other in earlier)
            {
                if (Math.Abs(other.Seconds - frame.Seconds) < SamePlaceSeconds)
                    continue;

                if (BitOperations.PopCount(frame.Hash ^ other.Hash) <= SamePictureBits)
                {
                    seenBefore.Add(frame.Seconds);
                    break;
                }
            }
        }

        // A lone familiar frame is chance: two unrelated pictures do look alike now and then.
        var kept = new List<double>();
        for (int i = 0; i < seenBefore.Count; i++)
        {
            bool neighbourBefore = i > 0 && seenBefore[i] - seenBefore[i - 1] <= AloneSeconds;
            bool neighbourAfter = i + 1 < seenBefore.Count && seenBefore[i + 1] - seenBefore[i] <= AloneSeconds;
            if (neighbourBefore || neighbourAfter)
                kept.Add(seenBefore[i]);
        }

        // A recap is cut from many short shots, some of them redrawn or cropped, so it shows as
        // runs of familiar frames with gaps between them.
        var stretches = new List<List<double>>();
        foreach (double second in kept)
        {
            if (stretches.Count > 0 && second - stretches[^1][^1] <= StretchGapSeconds)
                stretches[^1].Add(second);
            else
                stretches.Add([second]);
        }

        var joined = new List<List<double>>();
        foreach (List<double> stretch in stretches)
        {
            if (joined.Count > 0
                && stretch[0] - joined[^1][^1] <= JoinGapSeconds
                && stretch.Count >= JoinFrames
                && joined[^1].Count >= JoinFrames)
            {
                joined[^1].AddRange(stretch);
            }
            else
            {
                joined.Add(stretch);
            }
        }

        List<double>? best = joined.MaxBy(stretch => stretch.Count);
        if (best is null
            || best.Count < LeastFrames
            || best[^1] - best[0] < LeastSeconds
            || best[0] - headStart > LatestStartSeconds)
        {
            return null;
        }

        // A recap usually opens with a few new frames (a logo, the narrator over black); when the
        // familiar frames begin this close to the top, the recap began at the top. Straight after
        // an intro more is allowed: what follows an intro and leads into familiar pictures is the
        // recap's own opening, often drawn anew or taken from an older episode.
        double fromTheTop = afterIntro ? FromTheIntroSeconds : FromTheTopSeconds;
        double start = best[0] - headStart <= fromTheTop ? headStart : best[0];
        double end = best[^1] + (1 / SamplesPerSecond);

        // Minutes of familiar frames are not a recap: a clip episode, or the same file twice.
        return end - start > MostSeconds ? null : new RecapSpan(start, end, best.Count);
    }
}
