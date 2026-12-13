using System.Numerics;

namespace OffPlay.Detection;

/// <summary>Plan tier-3 heuristics: how long a shared section may be, and how alike two frames must be.</summary>
/// <remarks>
/// MaxBitDifference = 6 comes from real audio (Dragon Ball Z, 35 episodes, Dec 2026): frames of a
/// shared opening differ by about 1 bit of 32, frames of unrelated audio by about 15. Synthetic
/// noise is far more self-similar (8 to 10 bits), which is why a run is also required to be dense.
/// </remarks>
public sealed record SectionHeuristics(
    double MinLengthSeconds,
    double MaxLengthSeconds,
    int MaxBitDifference = 6)
{
    /// <summary>Intro: the plan says 15 seconds to 2 minutes; 150 leaves room for long openings.</summary>
    public static SectionHeuristics Intro { get; } = new(15, 150);

    /// <summary>Credits: "credits run under 4 minutes" (the plan).</summary>
    public static SectionHeuristics Credits { get; } = new(20, 240);
}

/// <summary>
/// A section two episodes share, on each episode's own timeline (seconds from the start of its
/// analysis window). <see cref="Similarity"/> is the share of frames that match;
/// <see cref="Overlong"/> marks a run longer than the heuristics allow, kept as a button-only hint.
/// </summary>
public sealed record SharedSection(
    double StartSecondsA,
    double EndSecondsA,
    double StartSecondsB,
    double EndSecondsB,
    double Similarity,
    bool Overlong = false);

/// <summary>
/// The "smart" piece (plan Phase 3): finds the audio section two episodes share, the opening or
/// ending theme, by sliding one chromaprint fingerprint over the other at every offset and taking
/// the longest dense run of matching frames.
/// </summary>
public static class FingerprintMatcher
{
    /// <summary>Half-width, in frames, of the window used to judge whether a stretch matches (about 2 s each side).</summary>
    private const int DensityRadiusFrames = 16;

    /// <summary>Share of matching frames a stretch needs to count as part of a run.</summary>
    private const double DenseShare = 0.6;

    /// <summary>Share of matching frames a whole run needs.</summary>
    private const double MinSimilarity = 0.8;

    /// <summary>A run's edge must be solid: this many of the first and last <see cref="EdgeFrames"/> frames match.</summary>
    private const int EdgeFrames = 8;

    private const int EdgeMatches = 6;

    /// <summary>A run covering this share of the shorter window is the same file twice, not a theme.</summary>
    private const double DuplicateShare = 0.9;

    /// <summary>
    /// One fingerprint frame summarises about 2.2 s of audio and stops matching once roughly 40%
    /// of it has changed, so a run's first frame sits a little before the true start and its last
    /// frame ends a little before the true end. These offsets were fitted on measured openings and
    /// credits and lean the safe way: a section starts slightly late and ends slightly early.
    /// </summary>
    private const double LeadSeconds = 0.9;

    private const double TailSeconds = 0.6;

    public static SharedSection? FindSharedSection(Fingerprint a, Fingerprint b, SectionHeuristics heuristics)
    {
        double frameSeconds = (a.FrameSeconds + b.FrameSeconds) / 2;
        int minFrames = (int)Math.Ceiling(heuristics.MinLengthSeconds / frameSeconds);
        int maxFrames = (int)(heuristics.MaxLengthSeconds / frameSeconds);
        uint[] framesA = a.Frames;
        uint[] framesB = b.Frames;

        if (framesA.Length < minFrames || framesB.Length < minFrames)
            return null;

        int shorter = Math.Min(framesA.Length, framesB.Length);
        var similar = new bool[shorter];
        var prefix = new int[shorter + 1];

        int bestStart = 0, bestEnd = 0, bestShift = 0, bestMatches = 0;

        for (int shift = minFrames - framesB.Length; shift <= framesA.Length - minFrames; shift++)
        {
            // Where A and B overlap when B sits `shift` frames later than A.
            int from = Math.Max(0, shift);
            int count = Math.Min(framesA.Length, framesB.Length + shift) - from;
            if (count < minFrames)
                continue;

            for (int k = 0; k < count; k++)
            {
                bool match = Similar(framesA[from + k], framesB[from + k - shift], heuristics.MaxBitDifference);
                similar[k] = match;
                prefix[k + 1] = prefix[k] + (match ? 1 : 0);
            }

            if (prefix[count] < minFrames * MinSimilarity || prefix[count] <= bestMatches)
                continue; // this offset cannot hold a section, or cannot beat the best one

            int runStart = -1;
            for (int k = 0; k <= count; k++)
            {
                if (k < count && IsDense(prefix, k, count))
                {
                    if (runStart < 0)
                        runStart = k;
                    continue;
                }

                if (runStart < 0)
                    continue;

                var (start, end) = SettleEdges(similar, prefix, runStart, k, count);
                runStart = -1;

                int frames = end - start;
                int matches = prefix[end] - prefix[start];
                if (frames < minFrames || matches < frames * MinSimilarity)
                    continue;

                if (matches > bestMatches || (matches == bestMatches && Math.Abs(shift) < Math.Abs(bestShift)))
                {
                    bestStart = from + start;
                    bestEnd = from + end;
                    bestShift = shift;
                    bestMatches = matches;
                }
            }
        }

        if (bestMatches == 0)
            return null;

        int length = bestEnd - bestStart;
        if (length >= shorter * DuplicateShare)
            return null; // whole-window matches are duplicate files, not intros

        int startB = bestStart - bestShift;
        int endB = bestEnd - bestShift;

        return new SharedSection(
            StartTime(bestStart, frameSeconds),
            EndTime(bestEnd, framesA.Length, frameSeconds),
            StartTime(startB, frameSeconds),
            EndTime(endB, framesB.Length, frameSeconds),
            (double)bestMatches / length,
            Overlong: length > maxFrames);
    }

    /// <summary>A run that begins with the window began before it: report the window's start.</summary>
    private static double StartTime(int frame, double frameSeconds)
        => frame <= 0 ? 0 : (frame * frameSeconds) + LeadSeconds;

    /// <summary>A run that reaches the last frame runs to the end of the window (a frame spans about 2.2 s).</summary>
    private static double EndTime(int frame, int totalFrames, double frameSeconds)
        => frame >= totalFrames
            ? (totalFrames * frameSeconds) + Fingerprint.FrameSpanSeconds
            : (frame * frameSeconds) + TailSeconds;

    private static bool IsDense(int[] prefix, int index, int count)
    {
        int from = Math.Max(0, index - DensityRadiusFrames);
        int to = Math.Min(count, index + DensityRadiusFrames + 1);
        return prefix[to] - prefix[from] >= (to - from) * DenseShare;
    }

    /// <summary>
    /// The density test blurs a run's edges by a few frames. Grow the run over directly adjoining
    /// matches, then pull each edge in until it is solid.
    /// </summary>
    private static (int Start, int End) SettleEdges(bool[] similar, int[] prefix, int start, int end, int count)
    {
        while (start > 0 && similar[start - 1])
            start--;

        while (end < count && similar[end])
            end++;

        while (start < end && !SolidFrom(similar, prefix, start, end))
            start++;

        while (end > start && !SolidUpTo(similar, prefix, start, end))
            end--;

        return (start, end);
    }

    private static bool SolidFrom(bool[] similar, int[] prefix, int start, int end)
    {
        int to = Math.Min(end, start + EdgeFrames);
        return similar[start] && (prefix[to] - prefix[start]) * EdgeFrames >= (to - start) * EdgeMatches;
    }

    private static bool SolidUpTo(bool[] similar, int[] prefix, int start, int end)
    {
        int from = Math.Max(start, end - EdgeFrames);
        return similar[end - 1] && (prefix[end] - prefix[from]) * EdgeFrames >= (end - from) * EdgeMatches;
    }

    private static bool Similar(uint x, uint y, int maxBitDifference)
    {
        // chromaprint stamps every all-silence frame with one constant (measured via
        // fpcalc -raw on anullsrc). Many files contain silent stretches at identical
        // offsets — silence must never count as shared content, or aligned pauses
        // fabricate whole intro/credits sections.
        if (x == SilenceFingerprintFrame && y == SilenceFingerprintFrame)
            return false;

        return BitOperations.PopCount(x ^ y) <= maxBitDifference;
    }

    /// <summary>The raw-frame constant chromaprint emits for digital silence.</summary>
    public const uint SilenceFingerprintFrame = 627964279;
}
