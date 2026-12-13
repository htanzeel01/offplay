using System.Diagnostics;
using System.Globalization;

namespace OffPlay.Detection;

/// <summary>A raw chromaprint fingerprint plus the time step from one frame to the next.</summary>
public sealed record Fingerprint(uint[] Frames, double FrameSeconds)
{
    /// <summary>
    /// chromaprint's fixed step between frames: 4096-sample windows at 11025 Hz, two thirds
    /// overlapped. It does not depend on how much audio was analysed.
    /// </summary>
    public const double ChromaprintFrameSeconds = 4096.0 / 3 / 11025;

    /// <summary>Audio one frame summarises: 16 overlapped windows, about 2.2 s.</summary>
    public const double FrameSpanSeconds = (15 * ChromaprintFrameSeconds) + (4096.0 / 11025);

    public double TotalSeconds => Frames.Length * FrameSeconds;
}

/// <summary>
/// A media tool could not run (start failure, non-zero exit for environmental reasons).
/// Distinct from "the file simply has no stream of that kind" — callers treat the latter
/// as a benign no-find and must not negative-cache real failures.
/// </summary>
public sealed class MediaToolException : Exception
{
    public MediaToolException(string message) : base(message) { }
}

/// <summary>ffmpeg / ffprobe / fpcalc process wrappers for the detection pipeline.</summary>
public static class MediaTools
{
    private static readonly IFormatProvider Invariant = CultureInfo.InvariantCulture;

    /// <summary>Duration in seconds, or null when the container reports nothing usable.</summary>
    public static async Task<double?> TryProbeDurationSecondsAsync(string ffprobe, string mediaPath, CancellationToken cancellationToken = default)
    {
        var (stdout, _) = await RunAsync(ffprobe, cancellationToken,
            "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", mediaPath);

        return double.TryParse(stdout.Trim(), NumberStyles.Float, Invariant, out double seconds) && seconds > 0
            ? seconds
            : null;
    }

    /// <summary>
    /// Saves one frame of the video as a small JPEG: the library's poster for a series that
    /// has no picture of its own. Seeks before decoding, so it costs a fraction of a second.
    /// </summary>
    public static async Task GrabFrameAsync(string ffmpeg, string mediaPath, double atSeconds, string outputJpeg, int width = 480, CancellationToken cancellationToken = default)
    {
        await RunAsync(ffmpeg, cancellationToken,
            "-hide_banner", "-loglevel", "error", "-y",
            "-ss", atSeconds.ToString("0.###", Invariant),
            "-i", mediaPath, "-map", "0:v:0", "-an", "-sn", "-frames:v", "1",
            "-vf", "scale=" + width.ToString(Invariant) + ":-2", "-q:v", "4", outputJpeg);
    }

    /// <summary>
    /// Writes one small picture every <paramref name="stepSeconds"/> of the video into
    /// <paramref name="outputDirectory"/> as 00001.jpg, 00002.jpg, … (picture n shows second
    /// (n − 1) × step): the previews for the timeline. Only key frames are decoded, so a whole
    /// episode takes seconds, and each picture is the nearest key frame, not the exact second.
    /// </summary>
    public static async Task WriteTimelinePicturesAsync(string ffmpeg, string mediaPath, double stepSeconds, string outputDirectory, int width = 240, CancellationToken cancellationToken = default)
    {
        await RunAsync(ffmpeg, cancellationToken,
            "-hide_banner", "-loglevel", "error", "-y",
            "-skip_frame", "nokey",
            "-i", mediaPath, "-map", "0:v:0", "-an", "-sn",
            "-vf", "fps=1/" + stepSeconds.ToString("0.###", Invariant) + ",scale=" + width.ToString(Invariant) + ":-2",
            "-q:v", "6", Path.Combine(outputDirectory, "%05d.jpg"));
    }

    /// <summary>
    /// Reads two frames a second of the video, each shrunk to 9×8 grey pixels, from
    /// <paramref name="startSeconds"/> for <paramref name="lengthSeconds"/> (to the end when null):
    /// the raw material for <see cref="RecapFinder"/>. Frames nothing else depends on are not
    /// decoded and the smoothing filter is left off: a 9×8 picture cannot tell, and a whole
    /// episode is read in well under a minute. <paramref name="threads"/> 0 lets ffmpeg choose.
    /// </summary>
    public static async Task<byte[]> ReadFrameSignaturesAsync(string ffmpeg, string mediaPath, double startSeconds, double? lengthSeconds, string scratchFile, int threads = 0, CancellationToken cancellationToken = default)
    {
        var arguments = new List<string> { "-hide_banner", "-loglevel", "error", "-y" };
        if (threads > 0)
            arguments.AddRange(["-threads", threads.ToString(Invariant)]);

        arguments.AddRange(["-skip_loop_filter", "all", "-skip_frame", "noref", "-ss", startSeconds.ToString("0.###", Invariant)]);
        if (lengthSeconds is { } length)
            arguments.AddRange(["-t", length.ToString("0.###", Invariant)]);

        arguments.AddRange(
        [
            "-i", mediaPath, "-map", "0:v:0", "-an", "-sn",
            "-vf", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"fps={RecapFinder.SamplesPerSecond},scale={RecapFinder.FrameWidth}:{RecapFinder.FrameHeight}:flags=area,format=gray"),
            "-f", "rawvideo", scratchFile,
        ]);

        await RunAsync(ffmpeg, cancellationToken, arguments.ToArray());
        return await File.ReadAllBytesAsync(scratchFile, cancellationToken);
    }

    /// <summary>
    /// Extracts a mono 11025 Hz wav segment of the file's first audio track — small, and plenty
    /// for chromaprint. Always the first track, so every episode of a series is compared in the
    /// same language.
    /// </summary>
    public static async Task ExtractAudioSegmentAsync(string ffmpeg, string mediaPath, double startSeconds, double lengthSeconds, string outputWav, int audioTrack = 0, CancellationToken cancellationToken = default)
    {
        await RunAsync(ffmpeg, cancellationToken,
            "-hide_banner", "-loglevel", "error", "-y",
            "-ss", startSeconds.ToString(Invariant), "-t", lengthSeconds.ToString(Invariant),
            "-i", mediaPath, "-map", "0:a:" + audioTrack.ToString(Invariant), "-vn", "-ac", "1", "-ar", "11025", outputWav);
    }

    /// <summary>
    /// Fingerprints a wav of <paramref name="lengthSeconds"/>. fpcalc reads only the first 120 s
    /// unless told the length, so the length is always passed.
    /// </summary>
    public static async Task<Fingerprint> FingerprintAsync(string fpcalc, string wavPath, double lengthSeconds, CancellationToken cancellationToken = default)
    {
        string length = ((int)Math.Ceiling(lengthSeconds) + 5).ToString(Invariant);
        var (output, _) = await RunAsync(fpcalc, cancellationToken, "-raw", "-length", length, wavPath);

        return ParseFingerprint(output)
            ?? throw new MediaToolException("fpcalc produced no fingerprint for " + wavPath);
    }

    /// <summary>Reads <c>fpcalc -raw</c> output; null when it holds no frames.</summary>
    public static Fingerprint? ParseFingerprint(string fpcalcOutput)
    {
        foreach (string line in fpcalcOutput.Split('\n'))
        {
            if (!line.StartsWith("FINGERPRINT=", StringComparison.Ordinal))
                continue;

            var frames = new List<uint>();
            foreach (string part in line["FINGERPRINT=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!uint.TryParse(part, NumberStyles.None, Invariant, out uint frame))
                    return null;

                frames.Add(frame);
            }

            return frames.Count == 0 ? null : new Fingerprint(frames.ToArray(), Fingerprint.ChromaprintFrameSeconds);
        }

        return null;
    }

    /// <summary>
    /// Runs ffmpeg analysis filters (blackdetect/silencedetect) on a segment and returns the
    /// report ffmpeg writes to <b>stderr</b>. Returns null when the file simply has no stream
    /// of the requested kind ("matches no streams") — a benign no-find; real failures throw
    /// <see cref="MediaToolException"/> so nothing gets negative-cached on environmental errors.
    /// </summary>
    public static async Task<string?> TryRunAnalysisAsync(string toolPath, CancellationToken cancellationToken, params string[] arguments)
    {
        try
        {
            var (_, stderr) = await RunAsync(toolPath, cancellationToken, arguments);
            return stderr;
        }
        catch (MediaToolException ex) when (ex.Message.Contains("matches no streams", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
    }

    private static async Task<(string Stdout, string Stderr)> RunAsync(string toolPath, CancellationToken cancellationToken, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo(toolPath)
        {
            // Input is a pipe of its own, closed at once: ffmpeg reads its input for keys, and
            // when it inherited the worker's (the player's command pipe) it waited there for
            // good (found Dec 7, build 0.9).
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument); // no hand-quoting: paths with spaces/quotes just work

        using var process = Process.Start(startInfo) ?? throw new MediaToolException("Failed to start " + toolPath);
        process.StandardInput.Close();
        TryLowerPriority(process); // analysis must never compete with playback


        try
        {
            // Drain BOTH pipes concurrently — reading one to EOF first can deadlock when the
            // child fills the other, which ffmpeg does routinely (analysis logs on stderr).
            Task<string> stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            Task<string> stderr = process.StandardError.ReadToEndAsync(cancellationToken);
            await Task.WhenAll(stdout, stderr);
            await process.WaitForExitAsync(cancellationToken);

            if (process.ExitCode != 0)
                throw new MediaToolException(
                    $"{Path.GetFileName(toolPath)} failed (exit {process.ExitCode}): {stderr.Result.Trim()}");

            return (stdout.Result, stderr.Result);
        }
        catch
        {
            TryKill(process); // cancellation or failure must not leak a running decoder
            throw;
        }
    }

    private static void TryLowerPriority(Process process)
    {
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (InvalidOperationException) { /* already exited */ }
        catch (System.ComponentModel.Win32Exception) { /* best effort */ }
        catch (NotSupportedException) { /* best effort */ }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { /* already exited */ }
        catch (System.ComponentModel.Win32Exception) { /* best effort */ }
    }
}
