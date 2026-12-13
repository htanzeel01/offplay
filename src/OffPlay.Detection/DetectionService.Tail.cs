using System.Globalization;
using OffPlay.Core.Markers;

namespace OffPlay.Detection;

public sealed partial class DetectionService
{
    private static readonly IFormatProvider Invariant = CultureInfo.InvariantCulture;

    /// <summary>Black-run floor for blackdetect (seconds) — anything shorter is a edit blip, not credits.</summary>
    private const double MinBlackRunSeconds = 1;

    /// <summary>Silence floor for silencedetect (seconds, at -35 dB) — scene pauses are shorter than this.</summary>
    private const double MinSilenceRunSeconds = 0.5;

    private const string SilenceNoiseFloor = "-35dB";

    /// <summary>
    /// Plan tier 4 — "black frames / silence: credits found near the end of the file;
    /// button only". Analyzes one file's credits window (independent of neighbours,
    /// so single files qualify) and returns a conservative end-of-file credits marker
    /// when a sustained trailing black and/or silent section exists. Callers persist it
    /// as <see cref="MarkerSource.BlackFrameSilence"/>, which the skip coordinator treats
    /// as button-only — never auto-skip. A missing stream is a benign no-find; real tool
    /// failures throw <see cref="MediaToolException"/> so nothing gets negative-cached.
    /// </summary>
    private async Task<Marker?> AnalyzeTailAsync(EpisodeAudio episode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var (startOffset, length) = CreditsWindowOf(episode.DurationSeconds);
        if (length < SectionHeuristics.Credits.MinLengthSeconds)
            return null;

        string ffmpeg = NativeTools.Ffmpeg!;
        string start = startOffset.ToString(Invariant);
        string span = length.ToString(Invariant);

        // Key frames only, one thread: enough to find a sustained black tail, and a fraction of
        // the work of decoding every frame while something is playing.
        string? blackLog = await MediaTools.TryRunAnalysisAsync(ffmpeg, cancellationToken,
            "-hide_banner", "-nostdin", "-threads", "1", "-skip_frame", "nokey",
            "-ss", start, "-t", span,
            "-i", episode.Path, "-map", "0:v:0",
            "-vf", $"blackdetect=d={MinBlackRunSeconds.ToString(Invariant)}:pix_th=0.10:pic_th=0.98",
            "-an", "-f", "null", "-");

        // The first audio track only: with every track mapped, ffmpeg interleaves one silence
        // report per track and the runs cannot be told apart.
        string? silenceLog = await MediaTools.TryRunAnalysisAsync(ffmpeg, cancellationToken,
            "-hide_banner", "-nostdin", "-threads", "1",
            "-ss", start, "-t", span,
            "-i", episode.Path, "-map", "0:a:0",
            "-af", $"silencedetect=noise={SilenceNoiseFloor}:d={MinSilenceRunSeconds.ToString(Invariant)}",
            "-vn", "-f", "null", "-");

        if (blackLog is null && silenceLog is null)
        {
            Console.Error.WriteLine(
                "  tier-4: no analysable streams in " + System.IO.Path.GetFileName(episode.Path));
            return null;
        }

        var candidate = TailCreditsAnalyzer.SelectCreditsCandidate(
            TailCreditsAnalyzer.ParseBlackRuns(blackLog ?? string.Empty),
            TailCreditsAnalyzer.ParseSilenceRuns(silenceLog ?? string.Empty, length),
            length,
            SectionHeuristics.Credits);

        if (candidate is not { } section)
            return null;

        return new Marker(
            episode.Hash,
            MarkerKind.Credits,
            MarkerSource.BlackFrameSilence,
            startOffset + section.StartSeconds,
            startOffset + section.EndSeconds,
            Confidence: null);
    }
}
