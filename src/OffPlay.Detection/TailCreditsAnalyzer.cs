using System.Globalization;
using System.Text.RegularExpressions;
using OffPlay.Core.Markers;

namespace OffPlay.Detection;

/// <summary>A continuous black (video) or silent (audio) run, in seconds relative to the analyzed window.</summary>
public sealed record AnalysisRun(double StartSeconds, double EndSeconds);

/// <summary>
/// Plan tier 4 — "black frames / silence: credits found near the end of the file; button only".
/// Parses ffmpeg's <c>blackdetect</c> and <c>silencedetect</c> reports and selects the
/// <b>trailing</b> black and/or silent section as a conservative end-of-episode credits hint.
/// Mid-file blackouts never qualify; only runs that reach the end of the file do.
/// </summary>
public static class TailCreditsAnalyzer
{
    private static readonly Regex BlackPair = new(
        @"black_start:\s*(?<start>[\d.]+)\s+black_end:\s*(?<end>[\d.]+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SilenceStart = new(
        @"silence_start:\s*(?<start>[\d.]+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SilenceEnd = new(
        @"silence_end:\s*(?<end>[\d.]+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>ffmpeg prints each black section as one black_start/black_end pair.</summary>
    public static IReadOnlyList<AnalysisRun> ParseBlackRuns(string ffmpegLog)
    {
        var runs = new List<AnalysisRun>();
        foreach (Match match in BlackPair.Matches(ffmpegLog))
        {
            runs.Add(new AnalysisRun(
                double.Parse(match.Groups["start"].Value, CultureInfo.InvariantCulture),
                double.Parse(match.Groups["end"].Value, CultureInfo.InvariantCulture)));
        }

        return runs;
    }

    /// <summary>
    /// silencedetect prints silence_start on one line and silence_end later; a run still open
    /// at EOF has no end line, so it closes at the analyzed window's end. The report must come
    /// from ONE audio track.
    /// </summary>
    public static IReadOnlyList<AnalysisRun> ParseSilenceRuns(string ffmpegLog, double windowLengthSeconds)
    {
        var runs = new List<AnalysisRun>();
        double? pendingStart = null;

        foreach (string line in ffmpegLog.Split('\n'))
        {
            Match m = SilenceStart.Match(line);
            if (m.Success)
            {
                // A second start with no end between means the first was never closed in this
                // report. Where it ended is unknown, so it is dropped rather than stretched
                // to the end of the file.
                pendingStart = double.Parse(m.Groups["start"].Value, CultureInfo.InvariantCulture);
                continue;
            }

            Match e = SilenceEnd.Match(line);
            if (e.Success && pendingStart is { } start)
            {
                runs.Add(new AnalysisRun(start, double.Parse(e.Groups["end"].Value, CultureInfo.InvariantCulture)));
                pendingStart = null;
            }
        }

        if (pendingStart is { } openStart)
            runs.Add(new AnalysisRun(openStart, windowLengthSeconds)); // open at EOF → runs to the end

        return runs;
    }

    /// <summary>
    /// The credits candidate: the section beginning at the EARLIEST onset of a trailing
    /// black and/or silent run (where the ending sequence starts) and running to the end
    /// of the analyzed window — provided it fits the credits length heuristics.
    /// Null when the file has no qualifying tail.
    /// </summary>
    public static (double StartSeconds, double EndSeconds)? SelectCreditsCandidate(
        IReadOnlyList<AnalysisRun> blackRuns,
        IReadOnlyList<AnalysisRun> silenceRuns,
        double windowLengthSeconds,
        SectionHeuristics heuristics,
        double trailingToleranceSeconds = 2)
    {
        double? bestStart = null;

        void Consider(IReadOnlyList<AnalysisRun> runs)
        {
            foreach (AnalysisRun run in runs)
            {
                if (run.EndSeconds < windowLengthSeconds - trailingToleranceSeconds)
                    continue; // not a trailing section — credits live at the end of the file

                if (bestStart is null || run.StartSeconds < bestStart)
                    bestStart = run.StartSeconds; // earliest trailing onset = the ending sequence begins here
            }
        }

        Consider(blackRuns);
        Consider(silenceRuns);

        if (bestStart is not { } start)
            return null;

        double length = windowLengthSeconds - start;
        if (length < heuristics.MinLengthSeconds || length > heuristics.MaxLengthSeconds)
            return null; // the plan bounds credits: heuristics reject both blips and whole-file darkness

        return (start, windowLengthSeconds);
    }
}
