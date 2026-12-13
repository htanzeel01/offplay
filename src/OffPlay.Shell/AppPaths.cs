namespace OffPlay.Shell;

/// <summary>Where OffPlay keeps its data on this machine.</summary>
public static class AppPaths
{
    /// <summary>The name of an optional file beside the program that names another data folder.</summary>
    public const string DataDirectoryFileName = "datadir.txt";

    /// <summary>
    /// %APPDATA%\OffPlay, unless OFFPLAY_DATA_DIR names another folder, or a <c>datadir.txt</c>
    /// beside the program does (its first line; %VARIABLES% are expanded). The override lets a
    /// test run, a test install or a second copy keep its own store and log without touching
    /// the viewer's.
    /// </summary>
    public static string DataDirectory { get; } = ResolveDataDirectory();

    public static string DatabasePath => Path.Combine(DataDirectory, "offplay.db");

    private static string ResolveDataDirectory()
    {
        string? overridden = Environment.GetEnvironmentVariable("OFFPLAY_DATA_DIR");
        if (string.IsNullOrWhiteSpace(overridden))
            overridden = ReadDataDirectoryFile();

        return string.IsNullOrWhiteSpace(overridden)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OffPlay")
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(overridden.Trim()));
    }

    private static string? ReadDataDirectoryFile()
    {
        try
        {
            string file = Path.Combine(AppContext.BaseDirectory, DataDirectoryFileName);
            return File.Exists(file)
                ? File.ReadLines(file).FirstOrDefault(line => !string.IsNullOrWhiteSpace(line))
                : null;
        }
        catch
        {
            return null;
        }
    }
}
