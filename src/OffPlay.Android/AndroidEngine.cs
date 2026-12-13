using System.Runtime.InteropServices;
using Android.Graphics;
using Android.Runtime;
using Android.Views;
using OffPlay.Engine;

namespace OffPlay.Droid;

/// <summary>
/// libmpv on Android: FFmpeg is told which Java VM to use (for MediaCodec decoding and the
/// AudioTrack output), the engine starts with no picture, and the picture goes to a SurfaceView
/// while one exists. The options follow mpv-android's, the reference player built on this engine.
/// </summary>
internal static class AndroidEngine
{
    public const string VideoOutput = "gpu";

    [DllImport("libavcodec.so")]
    private static extern int av_jni_set_java_vm(IntPtr javaVm, IntPtr logContext);

    private static bool _javaVmSet;

    // The phone's own text fonts, in order of preference (a static font first, it loads fastest).
    private static readonly string[] SystemFonts =
    [
        "/system/fonts/RobotoStatic-Regular.ttf",
        "/system/fonts/Roboto-Regular.ttf",
        "/system/fonts/DroidSans.ttf",
        "/system/fonts/NotoSans-Regular.ttf",
    ];

    public static MpvPlayer Create(Android.Content.Context context)
    {
        if (!_javaVmSet)
        {
            int result = av_jni_set_java_vm(Java.Interop.JniEnvironment.Runtime.InvocationPointer, IntPtr.Zero);
            _javaVmSet = true;
            AppLog.Info($"Engine: Java VM handed to FFmpeg ({result}).");
        }

        string configDir = PrepareConfigDir(context);

        var player = new MpvPlayer(
        [
            // Subtitles need a font: Android has no font lookup the engine can use, so the engine's
            // folder gets a copy of the phone's own as its default ("subfont.ttf"). Fonts carried
            // inside a file (most anime releases) are still used first.
            new("config", "yes"),
            new("config-dir", configDir),
            new("sub-fonts-dir", configDir),
            new("osd-fonts-dir", configDir),
            // Subtitles in the phone's language come on by themselves when the audio is in
            // another one (Japanese audio, English subtitles); never for audio in that language.
            new("slang", PhoneLanguages()),
            new("vo", "null"),                 // no picture until a surface is attached
            new("force-window", "no"),
            new("gpu-context", "android"),
            new("opengl-es", "yes"),
            // The phone's video chip first (the engine falls back to the processor by itself),
            // unless the viewer switched that off in the settings.
            new("hwdec", HardwareDecoder(AppServices.HardwareDecoding)),
            new("hwdec-codecs", "h264,hevc,mpeg4,mpeg2video,vp8,vp9,av1"),
            new("ao", "audiotrack,opensles"),
            new("ytdl", "no"),
        ]);

        AppLog.Info($"Engine: mpv {player.GetProperty("mpv-version")}, ffmpeg {player.GetProperty("ffmpeg-version")}.");
        return player;
    }

    /// <summary>The engine's hwdec value for the setting "Decode video in hardware".</summary>
    public static string HardwareDecoder(bool on) => on ? "mediacodec,mediacodec-copy" : "no";

    /// <summary>The phone's language as track tags: "eng,en" for English.</summary>
    private static string PhoneLanguages()
    {
        var locale = Java.Util.Locale.Default;
        var tags = new List<string>();
        try { tags.Add(locale.ISO3Language); } catch (Java.Util.MissingResourceException) { }
        tags.Add(locale.Language);
        tags = tags.Where(t => !string.IsNullOrEmpty(t)).Distinct().ToList();
        return tags.Count > 0 ? string.Join(",", tags) : "eng,en";
    }

    /// <summary>The engine's own folder, holding the subtitle font; an empty mpv.conf keeps it quiet.</summary>
    private static string PrepareConfigDir(Android.Content.Context context)
    {
        string dir = System.IO.Path.Combine(context.FilesDir!.AbsolutePath, "mpv");
        Directory.CreateDirectory(dir);
        string font = System.IO.Path.Combine(dir, "subfont.ttf");
        if (!File.Exists(font) || new FileInfo(font).Length == 0)
        {
            string? source = SystemFonts.FirstOrDefault(File.Exists);
            if (source is not null)
            {
                File.Copy(source, font, overwrite: true);
                AppLog.Info($"Engine: subtitle font from {source}.");
            }
            else
            {
                AppLog.Info("Engine: no system font found for subtitles.");
            }
        }

        string conf = System.IO.Path.Combine(dir, "mpv.conf");
        if (!File.Exists(conf))
            File.WriteAllText(conf, "# OffPlay sets its options itself.\n");
        return dir;
    }
}

/// <summary>Hands a SurfaceView's surface to the engine and takes it back before it goes away.</summary>
internal sealed class VideoSurface : Java.Lang.Object, ISurfaceHolderCallback
{
    private readonly Func<MpvPlayer?> _player;
    private IntPtr _surfaceRef;
    private ISurfaceHolder? _holder;
    private string? _size;

    public VideoSurface(Func<MpvPlayer?> player) => _player = player;

    public bool IsAttached => _surfaceRef != IntPtr.Zero;

    public void SurfaceCreated(ISurfaceHolder holder)
    {
        _holder = holder;
        Attach();
    }

    /// <summary>The engine started after the surface appeared (it starts off the screen's thread).</summary>
    public void PlayerReady()
    {
        Attach();
        ApplySize();
    }

    private void Attach()
    {
        if (_surfaceRef != IntPtr.Zero || _player() is not { } player || _holder?.Surface is not { IsValid: true } surface)
            return;

        _surfaceRef = JNIEnv.NewGlobalRef(surface.Handle);
        try
        {
            player.AttachSurface(_surfaceRef.ToInt64(), AndroidEngine.VideoOutput);
            AppLog.Info("Video surface attached.");
        }
        catch (Exception ex)
        {
            AppLog.Info("Video surface could not be attached: " + ex.Message);
        }
    }

    public void SurfaceChanged(ISurfaceHolder holder, Format format, int width, int height)
    {
        _size = $"{width}x{height}";
        ApplySize();
    }

    private void ApplySize()
    {
        if (_size is null || _surfaceRef == IntPtr.Zero || _player() is not { } player)
            return;
        try
        {
            player.SetProperty("android-surface-size", _size);
        }
        catch (Exception ex)
        {
            AppLog.Info("Surface size not set: " + ex.Message);
        }
    }

    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        Detach();
        _holder = null;
        _size = null;
    }

    public void Detach()
    {
        if (_surfaceRef == IntPtr.Zero)
            return;

        try
        {
            _player()?.DetachSurface();
        }
        catch (Exception ex)
        {
            AppLog.Info("Video surface detach: " + ex.Message);
        }

        JNIEnv.DeleteGlobalRef(_surfaceRef);
        _surfaceRef = IntPtr.Zero;
        AppLog.Info("Video surface detached.");
    }
}
