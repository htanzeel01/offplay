using Android.Content;
using OffPlay.Core.Settings;
using OffPlay.Store;

namespace OffPlay.Droid;

/// <summary>
/// The one store of the app (the same SQLite format as on Windows), in the app's private folder.
/// Every use goes through <see cref="Use{T}"/>, one at a time, from any thread.
/// </summary>
internal static class AppServices
{
    private static readonly object Gate = new();
    private static MediaDatabase? _database;

    /// <summary>Why the store could not be opened, or null. Playback works without it.</summary>
    public static string? StoreError { get; private set; }

    public static void Init(Context context)
    {
        AppLog.Init(context);
        lock (Gate)
        {
            if (_database is not null || StoreError is not null)
                return;

            string path = Path.Combine(context.FilesDir!.AbsolutePath, "offplay.db");
            try
            {
                _database = new MediaDatabase(path);
                AppLog.Info($"Store opened: {path}");
            }
            catch (Exception ex)
            {
                StoreError = ex.Message;
                AppLog.Info("Store could not be opened: " + ex.Message);
            }
        }
    }

    /// <summary>
    /// The store itself, for intro detection's long runs: it keeps each statement to itself
    /// (MediaDatabase locks per statement), so detection need not hold <see cref="Use{T}"/>'s
    /// gate, which the screen's thread waits on.
    /// </summary>
    public static MediaDatabase? Database
    {
        get
        {
            lock (Gate)
                return _database;
        }
    }

    public static T Use<T>(Func<MediaDatabase, T> work, T fallback)
    {
        lock (Gate)
        {
            if (_database is null)
                return fallback;
            try
            {
                return work(_database);
            }
            catch (Exception ex)
            {
                AppLog.Info("Store: " + ex.Message);
                return fallback;
            }
        }
    }

    public static void Use(Action<MediaDatabase> work)
        => Use(database => { work(database); return true; }, false);

    public static PlayerSettings LoadSettings(string? seriesId)
        => Use(database =>
        {
            var repository = new SettingsRepository(database);
            var global = PlayerSettingsCodec.ToOverlay(repository.GetGlobal(), new PlayerSettings());
            return seriesId is null ? global : PlayerSettingsCodec.ToOverlay(repository.GetSeries(seriesId), global);
        }, new PlayerSettings());

    // Phone-only setting, stored beside the shared ones: video decoded by the phone's video chip.
    private const string KeyHardwareDecoding = "android_hardware_decoding";

    public static bool HardwareDecoding
    {
        get => Use(db => !new SettingsRepository(db).GetGlobal().TryGetValue(KeyHardwareDecoding, out var v)
                         || !bool.TryParse(v, out var on) || on, true);
        set => Use(db => new SettingsRepository(db).SetGlobalValue(KeyHardwareDecoding, value.ToString()));
    }

    public static void SaveGlobalSettings(PlayerSettings settings)
        => Use(database =>
        {
            var repository = new SettingsRepository(database);
            foreach (var (key, value) in PlayerSettingsCodec.FromGlobal(settings))
                repository.SetGlobalValue(key, value);
        });
}
