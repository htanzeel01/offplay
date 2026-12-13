namespace OffPlay.Shell;

/// <summary>
/// Minimal Phase-1 startup log (replaced by real logging later):
/// append-only, never throws, lives next to the database.
/// </summary>
internal static class Diagnostics
{
    private static readonly object Sync = new();

    internal static string LogPath => Path.Combine(AppPaths.DataDirectory, "offplay.log");

    internal static void Log(string message)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                File.AppendAllText(LogPath, $"{DateTime.UtcNow:O} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never take the player down.
        }
    }
}
