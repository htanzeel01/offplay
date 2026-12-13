namespace OffPlay.Detection;

/// <summary>
/// What detection needs from the platform: a file's length, and the chromaprint fingerprint of
/// one stretch of one audio track. Windows runs ffprobe, ffmpeg and fpcalc
/// (<see cref="ProcessAnalysisTools"/>); the phone decodes with its playback engine and
/// fingerprints with <see cref="Chromaprint"/>.
/// </summary>
public interface IAnalysisTools
{
    bool Available { get; }

    /// <summary>
    /// Whether the end-of-file black-frame and silence analysis (tier 4, a credits button only)
    /// can run here. It needs ffmpeg's filters.
    /// </summary>
    bool CanAnalyzeTail { get; }

    /// <summary>Duration in seconds, or null when the file reports nothing usable.</summary>
    Task<double?> TryProbeDurationSecondsAsync(string mediaPath, CancellationToken cancellationToken);

    /// <summary>
    /// The fingerprint of <paramref name="lengthSeconds"/> from <paramref name="startSeconds"/> of
    /// audio track <paramref name="audioTrack"/> (0 = the first). Throws
    /// <see cref="MediaToolException"/> when the file or that track cannot be read.
    /// <paramref name="scratchFolder"/> is this run's own folder for intermediate files.
    /// </summary>
    Task<Fingerprint> FingerprintAsync(string mediaPath, double startSeconds, double lengthSeconds, int audioTrack, string scratchFolder, CancellationToken cancellationToken);
}

/// <summary>The Windows tools: ffprobe, ffmpeg and fpcalc, run as low-priority processes.</summary>
public sealed class ProcessAnalysisTools : IAnalysisTools
{
    public static readonly ProcessAnalysisTools Instance = new();

    public bool Available => NativeTools.AllPresent;

    public bool CanAnalyzeTail => NativeTools.Ffmpeg is not null;

    public Task<double?> TryProbeDurationSecondsAsync(string mediaPath, CancellationToken cancellationToken)
        => MediaTools.TryProbeDurationSecondsAsync(NativeTools.Ffprobe!, mediaPath, cancellationToken);

    public async Task<Fingerprint> FingerprintAsync(string mediaPath, double startSeconds, double lengthSeconds, int audioTrack, string scratchFolder, CancellationToken cancellationToken)
    {
        string wav = Path.Combine(scratchFolder, "seg-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            await MediaTools.ExtractAudioSegmentAsync(NativeTools.Ffmpeg!, mediaPath, startSeconds, lengthSeconds, wav, audioTrack, cancellationToken);
            return await MediaTools.FingerprintAsync(NativeTools.Fpcalc!, wav, lengthSeconds, cancellationToken);
        }
        finally
        {
            try { File.Delete(wav); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
