// OffPlay.Worker - headless detection CLI: finds intros and credits for one series folder.
using OffPlay.Core.Markers;
using OffPlay.Core.Playlists;
using OffPlay.Detection;
using OffPlay.Store;

const string Usage =
    """
    Usage: OffPlay.Worker analyze <folder> [--fresh] [--db <file>]
           OffPlay.Worker order <folder>
           OffPlay.Worker session --db <file>

      analyze      find intros and credits for the folder's episodes
      order        print the folder's videos in the order the player plays them, and nothing else
      session      the player's own background analysis (paths on standard input; see SessionCommand)

      --fresh      look at every file again, ignoring earlier results
      --db <file>  write to this store instead of the player's own
                   (%APPDATA%\OffPlay\offplay.db, or offplay.db in OFFPLAY_DATA_DIR when that is set)

    Exit code: 0 done, 1 bad arguments or tools missing, 2 no file could be analysed, 3 cancelled.
    """;

if (args.Length >= 1 && args[0] == "session")
    return await OffPlay.Worker.SessionCommand.RunAsync(args);

if (args.Length == 2 && args[0] == "order")
{
    string orderFolder = Path.GetFullPath(args[1]);
    var videos = Directory.Exists(orderFolder) ? new VideoFileScanner().ScanFolder(orderFolder) : [];
    if (videos.Count == 0)
    {
        Console.WriteLine("No video files in " + orderFolder);
        return 2;
    }

    foreach (var video in new PlaylistBuilder().Build(videos[0].Path).Items)
        Console.WriteLine(video.FileName);

    return 0;
}

if (args.Length < 2 || args[0] != "analyze")
{
    Console.WriteLine(Usage);
    return 1;
}

string folder = Path.GetFullPath(args[1]);
bool force = false;
string? databasePath = null;

for (int i = 2; i < args.Length; i++)
{
    if (string.Equals(args[i], "--fresh", StringComparison.OrdinalIgnoreCase))
    {
        force = true;
    }
    else if (string.Equals(args[i], "--db", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
    {
        databasePath = Path.GetFullPath(args[++i]);
    }
    else
    {
        Console.WriteLine("Unknown argument: " + args[i]);
        Console.WriteLine(Usage);
        return 1;
    }
}

if (!Directory.Exists(folder))
{
    Console.WriteLine("Folder not found: " + folder);
    return 1;
}

string? dataDirectory = Environment.GetEnvironmentVariable("OFFPLAY_DATA_DIR");
databasePath ??= Path.Combine(
    string.IsNullOrWhiteSpace(dataDirectory)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OffPlay")
        : Path.GetFullPath(dataDirectory),
    "offplay.db");
Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);

using var database = new MediaDatabase(databasePath);
var detection = new DetectionService(database);

if (!detection.ToolsAvailable)
{
    Console.WriteLine("Analysis tools not found (expected lib/ffmpeg/bin and lib/chromaprint, or OFFPLAY_FFMPEG / OFFPLAY_FFPROBE / OFFPLAY_FPCALC overrides).");
    return 1;
}

// The same order the player uses, so "neighbours" here are the episodes played back to back.
var scanned = new VideoFileScanner().ScanFolder(folder).ToList();
if (scanned.Count == 0)
{
    Console.WriteLine("No video files in " + folder);
    return 2;
}

var paths = new PlaylistBuilder().Build(scanned[0].Path).Items.Select(v => v.Path).ToList();

using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true; // let the run stop its helper processes and clear its temp folder
    cancel.Cancel();
};

Console.WriteLine($"Analyzing {paths.Count} files in {folder} (db: {databasePath}, fresh: {force})");

FolderAnalysis result;
try
{
    result = await detection.AnalyzeFolderAsync(
        paths,
        path => Console.WriteLine("  markers written for " + Path.GetFileName(path)),
        force,
        startIndex: 0,
        cancel.Token);
}
catch (OperationCanceledException)
{
    Console.WriteLine("Cancelled.");
    return 3;
}

var markerRepository = new MarkerRepository(database);
int found = 0;

static string Describe(Marker marker)
{
    string range = $"{marker.Kind} {marker.StartSeconds:F1}s-{marker.EndSeconds:F1}s";
    return marker.Confidence is { } confidence
        ? $"  fingerprint {range} (confidence {confidence:F2})"
        : $"  black-frames {range} (button only)";
}

foreach (string path in paths)
{
    if (!result.Hashes.TryGetValue(path, out string? hash))
        continue; // unreadable this run - nothing to print

    var fileMarkers = markerRepository.GetFor(hash)
        .Where(m => m.Source is MarkerSource.AudioFingerprint or MarkerSource.BlackFrameSilence)
        .OrderBy(m => m.StartSeconds)
        .ToList();

    if (fileMarkers.Count == 0)
        continue;

    found++;
    Console.WriteLine(Path.GetFileName(path) + ":");
    foreach (var marker in fileMarkers)
        Console.WriteLine(Describe(marker));
}

Console.WriteLine($"Done - {found} of {paths.Count} file(s) with detected sections; analysed {result.Analyzed}, already done {result.AlreadyDone}, failed {result.Failed}.");
return result.Failed >= paths.Count ? 2 : 0;
