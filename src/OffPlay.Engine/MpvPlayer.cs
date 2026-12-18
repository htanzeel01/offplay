using System.IO;

namespace OffPlay.Engine;

/// <summary>
/// libmpv playback session, embedded into an OS window via the "wid" option.
/// Events raised by <see cref="MpvPlayer"/> come from the mpv event thread —
/// marshal to the UI thread before touching Avalonia objects.
/// </summary>
public sealed partial class MpvPlayer : IDisposable
{
    public const double MaxVolume = 100;
    public const double MinSpeed = 0.25;
    public const double MaxSpeed = 3;

    /// <summary>Last reported playback position (seconds), updated by property events.</summary>
    public double PositionSeconds { get; private set; }

    public double DurationSeconds { get; private set; }

    public bool IsPaused { get; private set; }

    public bool HasMedia { get; private set; }

    /// <summary>Volume, 0 to <see cref="MaxVolume"/>.</summary>
    public double Volume { get; private set; } = 100;

    public bool IsMuted { get; private set; }

    /// <summary>Playback speed, 1 = normal.</summary>
    public double Speed { get; private set; } = 1;

    /// <summary>Raised when the current file plays to its end (EOF) — the auto-next trigger.</summary>
    public event EventHandler? EndReached;

    /// <summary>Raised once a newly loaded file is actually playing.</summary>
    public event EventHandler? FileLoaded;

    /// <summary>Raised when a file could not be opened or played.</summary>
    public event EventHandler? LoadFailed;

    public event EventHandler<bool>? PauseChanged;

    public MpvPlayer(IntPtr videoWindowHandle)
        : this(
        [
            // Embed into the provided window — "wid" must be set before mpv_initialize.
            new("wid", videoWindowHandle.ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("force-window", "yes"), // keep the video surface alive between files
            new("hwdec", "auto-safe"), // decode on the GPU where that is known to be safe
        ])
    {
    }

    /// <summary>
    /// A session whose video output is chosen by the caller's options. Android starts with no
    /// surface and attaches one later (<see cref="AttachSurface"/>); its options pick the
    /// Android video and audio outputs. Options are applied in order, after the common ones.
    /// </summary>
    public MpvPlayer(IReadOnlyList<KeyValuePair<string, string>> platformOptions)
    {
        _ctx = MpvNative.mpv_create();
        if (_ctx == IntPtr.Zero)
            throw new MpvException("mpv_create failed (libmpv not found?).");

        SetOptionString("osc", "no"); // OffPlay draws its own controls

        // The shell owns every key and mouse action; the video surface takes none.
        SetOptionString("input-default-bindings", "no");
        SetOptionString("input-vo-keyboard", "no");
        SetOptionString("input-cursor", "no");
        SetOptionString("cursor-autohide", "no");
        SetOptionString("volume-max", Invariant(MaxVolume));

        foreach (var (name, value) in platformOptions)
            Check(SetOptionString(name, value), "set " + name);

        Check(MpvNative.mpv_initialize(_ctx), "mpv_initialize");

        ObserveProperty(1, "time-pos", MpvNative.FormatDouble);
        ObserveProperty(2, "duration", MpvNative.FormatDouble);
        ObserveProperty(3, "pause", MpvNative.FormatFlag);
        ObserveProperty(4, "volume", MpvNative.FormatDouble);
        ObserveProperty(5, "mute", MpvNative.FormatFlag);
        ObserveProperty(6, "speed", MpvNative.FormatDouble);

        _eventThread = new Thread(EventLoop)
        {
            Name = "offplay-mpv-events",
            IsBackground = true,
        };
        _eventThread.Start();
    }

    public void PlayFile(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Video file not found.", path);

        // The previous file's clock must not be read as this file's.
        PositionSeconds = 0;
        DurationSeconds = 0;

        Check(Command("loadfile", path, "replace"), "loadfile");
        Check(Command("set", "pause", "no"), "resume"); // a new file always starts playing
    }

    public void Pause() => Check(Command("set", "pause", "yes"), "pause");

    public void Resume() => Check(Command("set", "pause", "no"), "resume");

    public void TogglePause() => Check(Command("cycle", "pause"), "toggle pause");

    public void SeekAbsolute(double seconds)
        => Check(Command("seek", Invariant(Math.Max(0, seconds)), "absolute"), "seek");

    /// <summary>A quick jump to the nearest key frame, for following a finger or a drag; an exact seek should end it.</summary>
    public void SeekAbsoluteFast(double seconds)
        => Check(Command("seek", Invariant(Math.Max(0, seconds)), "absolute+keyframes"), "seek");

    /// <summary>Frame-accurate jump relative to the current position (the ±10 s buttons).</summary>
    public void SeekRelative(double seconds)
        => Check(Command("seek", Invariant(seconds), "relative+exact"), "seek");

    public void SetVolume(double volume)
        => Check(Command("set", "volume", Invariant(Math.Clamp(volume, 0, MaxVolume))), "set volume");

    public void SetMuted(bool muted)
        => Check(Command("set", "mute", muted ? "yes" : "no"), "set mute");

    /// <summary>Vertical place of the subtitles in percent of the picture height; 100 is where the file puts them.</summary>
    public void SetSubtitlePosition(int percent)
        => Check(Command("set", "sub-pos", Invariant(Math.Clamp(percent, 0, 100))), "set subtitle position");

    public void SetSpeed(double speed)
        => Check(Command("set", "speed", Invariant(Math.Clamp(speed, MinSpeed, MaxSpeed))), "set speed");

    /// <summary>Shifts the subtitles against the picture; positive shows them later.</summary>
    public void SetSubtitleDelay(double seconds)
        => Check(Command("set", "sub-delay", Invariant(Math.Clamp(seconds, -30, 30))), "set subtitle delay");

    /// <summary>Shifts the sound against the picture; positive plays it later.</summary>
    public void SetAudioDelay(double seconds)
        => Check(Command("set", "audio-delay", Invariant(Math.Clamp(seconds, -30, 30))), "set audio delay");

    /// <summary>Subtitle size as a factor of the file's own; 1 is unchanged.</summary>
    public void SetSubtitleScale(double factor)
        => Check(Command("set", "sub-scale", Invariant(Math.Clamp(factor, 0.5, 2.5))), "set subtitle size");

    /// <summary>One frame forward or back; leaves the video paused on that frame.</summary>
    public void FrameStep(bool forward)
        => Check(Command(forward ? "frame-step" : "frame-back-step"), "frame step");

    /// <summary>Writes the frame on screen, without subtitles or controls, to an image file.</summary>
    public void ScreenshotToFile(string path)
        => Check(Command("screenshot-to-file", path, "video"), "screenshot");

    public void Stop() => Check(Command("stop"), "stop");

    /// <summary>
    /// Points the video at a new drawing surface (on Android, a JNI global reference to an
    /// android.view.Surface) and starts the given video output on it.
    /// </summary>
    public void AttachSurface(long surfaceHandle, string videoOutput)
    {
        Check(SetOptionString("wid", surfaceHandle.ToString(System.Globalization.CultureInfo.InvariantCulture)), "attach surface");
        SetOptionString("force-window", "yes");
        Check(Command("set", "vo", videoOutput), "set vo");
    }

    /// <summary>Stops drawing before the surface goes away; playback and sound go on.</summary>
    public void DetachSurface()
    {
        Command("set", "vo", "null");
        SetOptionString("force-window", "no");
        SetOptionString("wid", "0");
    }

    /// <summary>Sets an engine property by name, e.g. Android's "android-surface-size".</summary>
    public void SetProperty(string name, string value) => Check(Command("set", name, value), "set " + name);

    /// <summary>Reads any engine property as text (diagnostics); null when it is unavailable.</summary>
    public string? GetProperty(string name) => GetPropertyString(name);

    /// <summary>The decoder in use for diagnostics, e.g. "d3d11va" or "no" (software).</summary>
    public string? HardwareDecoder => GetPropertyString("hwdec-current");

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _shuttingDown = true;
        _eventThread?.Join(TimeSpan.FromSeconds(2));

        if (_ctx != IntPtr.Zero)
        {
            MpvNative.mpv_terminate_destroy(_ctx);
            _ctx = IntPtr.Zero;
        }
    }
}
