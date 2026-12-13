using System.Globalization;
using System.Runtime.InteropServices;
using OffPlay.Detection;

namespace OffPlay.Engine;

/// <summary>
/// Intro and credits detection with the playback engine instead of separate programs (the phone
/// cannot start ffmpeg or fpcalc): a second, windowless libmpv decodes the stretch of audio
/// detection asks for into a mono 11025 Hz WAV as fast as it can (its PCM audio output), and
/// <see cref="Chromaprint"/> fingerprints it, bit for bit as fpcalc would.
/// </summary>
public sealed class MpvAnalysisTools : IAnalysisTools
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>A file the engine has not opened within this time is taken as unreadable.</summary>
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Decoding stops after this long whatever happens (a 10-minute window takes seconds).</summary>
    private static readonly TimeSpan DecodeTimeout = TimeSpan.FromMinutes(5);

    public bool Available => true;

    public bool CanAnalyzeTail => false;

    public Task<double?> TryProbeDurationSecondsAsync(string mediaPath, CancellationToken cancellationToken)
        => Task.Run(() => ProbeDuration(mediaPath, cancellationToken), cancellationToken);

    public Task<Fingerprint> FingerprintAsync(string mediaPath, double startSeconds, double lengthSeconds, int audioTrack, string scratchFolder, CancellationToken cancellationToken)
        => Task.Run(() => ComputeFingerprint(mediaPath, startSeconds, lengthSeconds, audioTrack, scratchFolder, cancellationToken), cancellationToken);

    /// <summary>
    /// <see cref="FingerprintAsync"/> on the calling thread. The engine's own decoding threads
    /// inherit that thread's priority, so a caller on a low-priority thread keeps all of it there.
    /// </summary>
    public Fingerprint ComputeFingerprint(string mediaPath, double startSeconds, double lengthSeconds, int audioTrack, string scratchFolder, CancellationToken cancellationToken)
        {
            string wav = Path.Combine(scratchFolder, "seg-" + Guid.NewGuid().ToString("N") + ".wav");
            try
            {
                Decode(mediaPath, startSeconds, lengthSeconds, audioTrack, wav, cancellationToken);
                if (!File.Exists(wav))
                    throw new MediaToolException($"no audio track {audioTrack + 1} in {Path.GetFileName(mediaPath)}");

                short[] samples = Chromaprint.ReadWavSamples(wav, out int rate, out _);
                if (rate != Chromaprint.SampleRate)
                    throw new MediaToolException($"audio came out at {rate} Hz, not {Chromaprint.SampleRate}");

                uint[] frames = Chromaprint.Compute(samples);
                if (frames.Length == 0)
                    throw new MediaToolException("too little audio to fingerprint in " + Path.GetFileName(mediaPath));

                return new Fingerprint(frames, Fingerprint.ChromaprintFrameSeconds);
            }
            finally
            {
                try { File.Delete(wav); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

    /// <summary><see cref="TryProbeDurationSecondsAsync"/> on the calling thread.</summary>
    public double? ProbeDuration(string mediaPath, CancellationToken cancellationToken)
    {
        // Paused, with its sound going nowhere: with every stream switched off the engine ends the
        // file before saying it is loaded.
        IntPtr ctx = Create(
            ("vid", "no"), ("sid", "no"), ("ao", "null"), ("pause", "yes"));
        try
        {
            LoadFile(ctx, mediaPath);
            var deadline = DateTime.UtcNow + OpenTimeout;
            while (DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var e = Marshal.PtrToStructure<MpvEvent>(MpvNative.mpv_wait_event(ctx, 0.2));
                if (e.EventId == MpvNative.EventFileLoaded)
                {
                    double duration = GetDouble(ctx, "duration");
                    return duration > 0 ? duration : null;
                }
                if (e.EventId is MpvNative.EventEndFile or MpvNative.EventShutdown)
                    return null; // could not be opened
            }
            return null;
        }
        finally
        {
            MpvNative.mpv_terminate_destroy(ctx);
        }
    }

    private static void Decode(string mediaPath, double startSeconds, double lengthSeconds, int audioTrack, string outputWav, CancellationToken cancellationToken)
    {
        IntPtr ctx = Create(
            ("vid", "no"), ("sid", "no"),
            ("aid", (audioTrack + 1).ToString(Invariant)),
            ("ao", "pcm"), ("ao-pcm-file", outputWav), ("ao-pcm-waveheader", "yes"),
            ("audio-format", "s16"), ("audio-channels", "mono"),
            ("audio-samplerate", Chromaprint.SampleRate.ToString(Invariant)),
            ("start", startSeconds.ToString("0.###", Invariant)),
            ("end", (startSeconds + lengthSeconds).ToString("0.###", Invariant)),
            ("hr-seek", "yes"), ("audio-display", "no"), ("gapless-audio", "no"));
        try
        {
            LoadFile(ctx, mediaPath);
            var deadline = DateTime.UtcNow + DecodeTimeout;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (DateTime.UtcNow > deadline)
                    throw new MediaToolException("decoding took too long: " + Path.GetFileName(mediaPath));

                var e = Marshal.PtrToStructure<MpvEvent>(MpvNative.mpv_wait_event(ctx, 0.2));
                if (e.EventId == MpvNative.EventShutdown)
                    return;
                if (e.EventId == MpvNative.EventFileLoaded
                    && GetInt64(ctx, "current-tracks/audio/id") != audioTrack + 1)
                {
                    // That track does not exist: the engine plays another one, or none.
                    throw new MediaToolException($"no audio track {audioTrack + 1} in {Path.GetFileName(mediaPath)}");
                }
                if (e.EventId == MpvNative.EventEndFile)
                {
                    var end = Marshal.PtrToStructure<MpvEventEndFile>(e.Data);
                    if (end.Reason == MpvNative.EndFileReasonError)
                        throw new MediaToolException("could not decode " + Path.GetFileName(mediaPath) + ": "
                                                     + (Utf8Buffer.Read(MpvNative.mpv_error_string(end.Error)) ?? "error"));
                    return;
                }
            }
        }
        finally
        {
            MpvNative.mpv_terminate_destroy(ctx); // closes the WAV and writes its final header
        }
    }

    private static IntPtr Create(params (string Name, string Value)[] options)
    {
        IntPtr ctx = MpvNative.mpv_create();
        if (ctx == IntPtr.Zero)
            throw new MediaToolException("the engine could not be created");

        try
        {
            (string, string)[] common =
            [
                ("config", "no"), ("terminal", "no"), ("idle", "yes"), ("load-scripts", "no"),
                ("ytdl", "no"), ("input-default-bindings", "no"), ("hwdec", "no"), ("cache", "no"),
            ];
            foreach (var (name, value) in common.Concat(options))
                SetOption(ctx, name, value);

            int result = MpvNative.mpv_initialize(ctx);
            if (result < MpvNative.Success)
                throw new MediaToolException("the engine could not start: " + Utf8Buffer.Read(MpvNative.mpv_error_string(result)));
            return ctx;
        }
        catch
        {
            MpvNative.mpv_terminate_destroy(ctx);
            throw;
        }
    }

    private static void SetOption(IntPtr ctx, string name, string value)
    {
        IntPtr n = Utf8Buffer.Alloc(name), v = Utf8Buffer.Alloc(value);
        try
        {
            int result = MpvNative.mpv_set_option_string(ctx, n, v);
            if (result < MpvNative.Success)
                throw new MediaToolException($"engine option {name}={value} refused: {Utf8Buffer.Read(MpvNative.mpv_error_string(result))}");
        }
        finally
        {
            Utf8Buffer.Free(n);
            Utf8Buffer.Free(v);
        }
    }

    private static void LoadFile(IntPtr ctx, string path)
    {
        string[] arguments = ["loadfile", path];
        var pointers = arguments.Select(Utf8Buffer.Alloc).ToArray();
        IntPtr array = Marshal.AllocHGlobal(IntPtr.Size * (pointers.Length + 1));
        try
        {
            for (int i = 0; i < pointers.Length; i++)
                Marshal.WriteIntPtr(array, i * IntPtr.Size, pointers[i]);
            Marshal.WriteIntPtr(array, pointers.Length * IntPtr.Size, IntPtr.Zero);

            int result = MpvNative.mpv_command(ctx, array);
            if (result < MpvNative.Success)
                throw new MediaToolException("could not open " + Path.GetFileName(path) + ": " + Utf8Buffer.Read(MpvNative.mpv_error_string(result)));
        }
        finally
        {
            foreach (IntPtr pointer in pointers)
                Utf8Buffer.Free(pointer);
            Marshal.FreeHGlobal(array);
        }
    }

    private static long GetInt64(IntPtr ctx, string name)
    {
        IntPtr n = Utf8Buffer.Alloc(name);
        IntPtr data = Marshal.AllocHGlobal(sizeof(long));
        try
        {
            return MpvNative.mpv_get_property(ctx, n, MpvNative.FormatInt64, data) >= MpvNative.Success
                ? Marshal.ReadInt64(data)
                : -1;
        }
        finally
        {
            Utf8Buffer.Free(n);
            Marshal.FreeHGlobal(data);
        }
    }

    private static double GetDouble(IntPtr ctx, string name)
    {
        IntPtr n = Utf8Buffer.Alloc(name);
        IntPtr data = Marshal.AllocHGlobal(sizeof(double));
        try
        {
            return MpvNative.mpv_get_property(ctx, n, MpvNative.FormatDouble, data) >= MpvNative.Success
                ? Marshal.PtrToStructure<double>(data)
                : 0;
        }
        finally
        {
            Utf8Buffer.Free(n);
            Marshal.FreeHGlobal(data);
        }
    }
}
