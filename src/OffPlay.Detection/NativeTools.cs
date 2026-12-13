namespace OffPlay.Detection;

/// <summary>
/// Locates the native analysis tools. Order: environment override, then a
/// walk-up from the executable to the repository's lib\ folder (development
/// layout), then beside the executable (installed layout).
/// </summary>
public static class NativeTools
{
    public static readonly string? Ffmpeg = Resolve("OFFPLAY_FFMPEG", "ffmpeg\\bin\\ffmpeg.exe", "ffmpeg.exe");

    public static readonly string? Ffprobe = Resolve("OFFPLAY_FFPROBE", "ffmpeg\\bin\\ffprobe.exe", "ffprobe.exe");

    public static readonly string? Fpcalc = Resolve("OFFPLAY_FPCALC", "chromaprint\\fpcalc.exe", "fpcalc.exe");

    public static bool AllPresent => Ffmpeg is not null && Ffprobe is not null && Fpcalc is not null;

    private static string? Resolve(string environmentVariable, string repoRelativePath, string fileName)
    {
        string? fromEnvironment = Environment.GetEnvironmentVariable(environmentVariable);
        if (!string.IsNullOrEmpty(fromEnvironment) && File.Exists(fromEnvironment))
            return fromEnvironment;

        string? directory = AppContext.BaseDirectory;
        for (int depth = 0; directory is not null && depth < 10; depth++)
        {
            string candidate = Path.Combine(directory, "lib", repoRelativePath);
            if (File.Exists(candidate))
                return candidate;

            string besideExe = Path.Combine(directory, fileName);
            if (File.Exists(besideExe))
                return besideExe;

            directory = Path.GetDirectoryName(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }

        return null;
    }
}
