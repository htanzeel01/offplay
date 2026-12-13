using Android.Content;

namespace OffPlay.Droid;

/// <summary>
/// The app's diagnostics: Android's log under the tag "OffPlay" (what the emulator tests read,
/// as the Windows tests read offplay.log) and a file in the app's own folder on the phone,
/// Android/data/app.offplay.player/files/offplay.log.
/// </summary>
internal static class AppLog
{
    public const string Tag = "OffPlay";
    public const string StateTag = "OffPlayState";
    private const long MaxFileBytes = 1_000_000;

    private static readonly object Gate = new();
    private static string? _file;

    public static void Init(Context context)
    {
        lock (Gate)
        {
            if (_file is not null)
                return;

            try
            {
                string folder = context.GetExternalFilesDir(null)?.AbsolutePath ?? context.FilesDir!.AbsolutePath;
                _file = Path.Combine(folder, "offplay.log");
                if (File.Exists(_file) && new FileInfo(_file).Length > MaxFileBytes)
                    File.Delete(_file);
            }
            catch
            {
                _file = null; // the Android log still works
            }
        }
    }

    public static void Info(string message)
    {
        Android.Util.Log.Info(Tag, message);
        lock (Gate)
        {
            if (_file is null)
                return;
            try
            {
                File.AppendAllText(_file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{System.Environment.NewLine}");
            }
            catch
            {
                // a full or missing folder must never stop playback
            }
        }
    }

    /// <summary>A once-a-second picture of the player, for the tests; not written to the file.</summary>
    public static void State(string message) => Android.Util.Log.Debug(StateTag, message);
}
