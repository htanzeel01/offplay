using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OffPlay.Core.Library;
using OffPlay.Core.Playback;
using OffPlay.Core.Playlists;
using OffPlay.Core.Settings;
using OffPlay.Detection;
using OffPlay.Store;

namespace OffPlay.Shell.Views;

/// <summary>
/// The library (plan Phase 4): which folders it reads, the background scan that turns them
/// into series, a poster for each, and the way in and out of the home screen. The home screen
/// itself is drawn by <see cref="OverlayWindow"/>; this side feeds it from the store.
///
/// Nothing on disk is touched: the library is a reading of the folders as they are. A series
/// comes in when the viewer adds its folder, or by itself the first time an episode is played.
/// </summary>
public partial class MainWindow
{
    private const int RecentShown = 12;
    private const int PosterTries = 3;

    private static readonly string[] ArtNames = ["poster", "folder", "cover", "fanart", "backdrop", "thumb"];
    private static readonly string[] ArtExtensions = [".jpg", ".jpeg", ".png", ".webp"];

    private readonly object _libraryScanLock = new();
    private readonly HashSet<string> _posterFailed = new(StringComparer.OrdinalIgnoreCase);
    private LibraryRepository? _library;
    private Thread? _libraryScanThread;
    private bool _libraryScanRunning;
    private bool _libraryScanAgain;
    private volatile bool _closing;

    /// <summary>The first episode of the season after the open folder, when there is one.</summary>
    private VideoFile? _nextSeasonEpisode;

    private void InitializeLibrary()
    {
        if (PlaybackOverlay is not { } overlay)
            return;

        overlay.Home = new OverlayWindow.HomeCallbacks(
            Play: PlayFromLibrary,
            AddFolder: AddFolderFromPicker,
            OpenFile: OpenFileFromPicker,
            RemoveSeries: RemoveSeriesFromLibrary,
            RemoveRecent: RemoveRecentFile,
            RenameSeries: RenameSeries,
            ChoosePoster: ChoosePosterFromPicker,
            ResetPoster: UseAutomaticPoster,
            SplitSeries: path => Arrange("A series was split into its seasons.", library => library.SplitSeries(path)),
            JoinSeries: path => Arrange("A split series was joined again.", library => library.JoinSeries(path)),
            MergeSeries: (child, parent) => Arrange("A series was added to another.", library => library.MergeSeries(child, parent)),
            SeparateSeries: path => Arrange("Merged series were separated.", library => library.SeparateSeries(path)));

        RefreshHome();
        ScanLibrary();
    }

    /// <summary>Reads the library from the store and hands it to the home screen.</summary>
    private void RefreshHome()
    {
        if (PlaybackOverlay is not { } overlay)
            return;

        IReadOnlyList<SeriesProgress> series = [];
        IReadOnlyList<EpisodeProgress> recent = [];

        try
        {
            if (_library is not null)
            {
                series = _library.GetSeries();
                recent = _library.GetRecent(RecentShown);
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Library read failed: " + ex.Message);
        }

        bool scanning;
        lock (_libraryScanLock)
            scanning = _libraryScanRunning;

        overlay.SetHomeData(new OverlayWindow.HomeData(series, recent, scanning, StoreAvailable: _library is not null));
    }

    // ---- the background scan ----------------------------------------------------------------

    /// <summary>
    /// Reads the library's folders again, on its own thread at low priority, and makes any
    /// missing posters. Asked for while a scan is running, it runs once more afterwards.
    /// </summary>
    private void ScanLibrary()
    {
        if (_library is null || _closing)
            return;

        lock (_libraryScanLock)
        {
            if (_libraryScanRunning)
            {
                _libraryScanAgain = true;
                return;
            }

            _libraryScanRunning = true;
        }

        _libraryScanThread = new Thread(RunLibraryScan)
        {
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
            Name = "OffPlay library scan",
        };
        _libraryScanThread.Start();
    }

    private void RunLibraryScan()
    {
        while (true)
        {
            try
            {
                var started = DateTime.UtcNow;
                int series = ScanFoldersOnce();
                if (series >= 0)
                    Diagnostics.Log($"Library scan: {series} series in {(DateTime.UtcNow - started).TotalSeconds:F1} s.");

                Dispatcher.UIThread.Post(RefreshHome);
                MakePosters();
            }
            catch (Exception ex)
            {
                if (!_closing)
                    Diagnostics.Log("Library scan failed: " + ex.Message);
            }

            lock (_libraryScanLock)
            {
                if (!_libraryScanAgain || _closing)
                {
                    _libraryScanRunning = false;
                    break;
                }

                _libraryScanAgain = false;
            }
        }

        if (!_closing)
            Dispatcher.UIThread.Post(RefreshHome);
    }

    /// <summary>Returns how many series the folders hold, or -1 when the scan was cut short.</summary>
    private int ScanFoldersOnce()
    {
        if (_library is not { } library)
            return -1;

        var scanner = new LibraryScanner();
        var arrangement = library.GetArrangement();
        int count = 0;

        foreach (var folder in library.GetFolders())
        {
            if (_closing)
                return -1;

            // A drive that is not connected: keep what is known about it, greyed out by nothing,
            // ready for when it is back.
            if (!Directory.Exists(folder.Path))
                continue;

            IReadOnlyList<ScannedSeries> found = LibraryArrangement.Apply(
                folder.Added
                    ? scanner.Scan(folder.Path)
                    : scanner.ScanSeries(folder.Path) is { } one ? [one] : [],
                arrangement);

            library.ReplaceSeries(folder.Path, found);
            count += found.Count;
        }

        library.DropOrphans();
        return count;
    }

    // ---- posters ----------------------------------------------------------------------------

    /// <summary>
    /// Offline first: a picture the viewer keeps in the series folder (poster.jpg, folder.jpg…)
    /// wins; otherwise one frame from an early episode. Nothing is looked up on the internet.
    /// </summary>
    private void MakePosters()
    {
        if (_library is not { } library)
            return;

        bool changed = false;

        foreach (var series in library.GetSeries())
        {
            if (_closing)
                return;

            if (series.HasOwnPoster)
                continue; // the viewer chose one

            string? art = FindLocalArt(series);
            if (art is not null)
            {
                if (!string.Equals(art, series.PosterPath, StringComparison.OrdinalIgnoreCase))
                {
                    library.SetPoster(series.Path, art);
                    changed = true;
                }

                continue;
            }

            if (series.PosterPath is { Length: > 0 } existing && File.Exists(existing))
                continue;

            if (GrabPoster(series) is { } grabbed)
            {
                library.SetPoster(series.Path, grabbed);
                changed = true;
            }
        }

        if (changed && !_closing)
            Dispatcher.UIThread.Post(RefreshHome);
    }

    private static string? FindLocalArt(SeriesProgress series)
    {
        var folders = new List<string> { series.Path };
        if (series.Episodes.Count > 0 && !string.Equals(series.Episodes[0].SeasonPath, series.Path, StringComparison.OrdinalIgnoreCase))
            folders.Add(series.Episodes[0].SeasonPath);

        foreach (string folder in folders)
        {
            foreach (string name in ArtNames)
            {
                foreach (string extension in ArtExtensions)
                {
                    string candidate = Path.Combine(folder, name + extension);
                    if (File.Exists(candidate))
                        return candidate;
                }
            }
        }

        return null;
    }

    /// <summary>A frame from about a third of the way into an early episode: past the opening, inside the story.</summary>
    private string? GrabPoster(SeriesProgress series)
    {
        if (NativeTools.Ffmpeg is not { } ffmpeg || _posterFailed.Contains(series.Path))
            return null;

        string folder = Path.Combine(AppPaths.DataDirectory, "posters");
        string name = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(series.Path.ToLowerInvariant())))[..20] + ".jpg";
        string output = Path.Combine(folder, name);

        if (File.Exists(output) && new FileInfo(output).Length > 0)
            return output;

        Directory.CreateDirectory(folder);

        var candidates = series.Episodes.Where(episode => !episode.IsExtras).DefaultIfEmpty(series.Episodes.FirstOrDefault()).Take(PosterTries);
        foreach (var episode in candidates)
        {
            if (episode is null || _closing)
                break;

            try
            {
                double? duration = NativeTools.Ffprobe is { } ffprobe
                    ? MediaTools.TryProbeDurationSecondsAsync(ffprobe, episode.Path).GetAwaiter().GetResult()
                    : null;
                double at = duration is { } length ? Math.Min(length * 0.3, 420) : 60;

                MediaTools.GrabFrameAsync(ffmpeg, episode.Path, at, output).GetAwaiter().GetResult();
                if (File.Exists(output) && new FileInfo(output).Length > 0)
                    return output;
            }
            catch (Exception ex) when (ex is MediaToolException or IOException or UnauthorizedAccessException)
            {
                Diagnostics.Log("No poster frame from '" + episode.FileName + "': " + FirstLine(ex.Message));
            }
        }

        _posterFailed.Add(series.Path); // not again this run
        return null;
    }

    // ---- adding and removing ----------------------------------------------------------------

    private async void AddFolderFromPicker()
    {
        try
        {
            var folders = await (PlaybackOverlay ?? (TopLevel)this).StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Add a folder of series",
                AllowMultiple = false,
            });

            string? path = folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
            if (!string.IsNullOrEmpty(path))
                AddLibraryFolder(path);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Folder dialog failed: " + ex.Message);
        }
    }

    /// <summary>The viewer adds a folder: every series in it, however deep, joins the library.</summary>
    private void AddLibraryFolder(string path)
    {
        if (_library is not { } library)
        {
            PlaybackOverlay?.ShowToast("The library is off — the data file could not be opened", "OK", () => { });
            return;
        }

        try
        {
            string folder = Path.GetFullPath(path);

            // Series that came in one by one, by being played, now belong to this folder.
            foreach (var known in library.GetFolders().Where(known => !known.Added && IsInside(known.Path, folder)))
                library.ForgetFolder(known.Path);

            library.AddFolder(folder, added: true);
            library.ShowAllIn(folder); // adding a folder brings back what was removed from it
            Diagnostics.Log("Library folder added: " + folder);

            PlaybackOverlay?.ShowToast("Added " + LibraryScanner.FolderTitle(folder) + " — looking for series…", "OK", () => { }, seconds: 5);
            ScanLibrary();
            RefreshHome();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Adding a library folder failed: " + ex.Message);
            PlaybackOverlay?.ShowToast("Can't add that folder", "OK", () => { });
        }
    }

    private static bool IsInside(string path, string folder)
    {
        string root = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return string.Equals(path.TrimEnd(Path.DirectorySeparatorChar), folder.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Takes a series off the home screen. Its files, its watch history and its settings stay.</summary>
    private static readonly FilePickerFileType PictureFiles = new("Pictures")
    {
        Patterns = ["*.jpg", "*.jpeg", "*.png", "*.webp", "*.bmp"],
    };

    /// <summary>A change to how folders are read into series: stored, then the library is read again.</summary>
    private void Arrange(string what, Action<LibraryRepository> change)
    {
        if (_library is not { } library)
            return;

        try
        {
            change(library);
            Diagnostics.Log(what);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Changing how the library reads its folders failed: " + ex.Message);
        }

        RefreshHome();
        ScanLibrary();
    }

    private void RenameSeries(string seriesPath, string? title)
    {
        try
        {
            _library?.SetTitle(seriesPath, title);
            Diagnostics.Log(string.IsNullOrWhiteSpace(title) ? "A series has its folder's name again." : "A series was renamed.");
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Renaming a series failed: " + ex.Message);
        }

        RefreshHome();
    }

    private async void ChoosePosterFromPicker(string seriesPath)
    {
        try
        {
            var files = await (PlaybackOverlay ?? (TopLevel)this).StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose a poster",
                AllowMultiple = false,
                FileTypeFilter = [PictureFiles],
            });

            string? path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
            if (!string.IsNullOrEmpty(path))
                UseOwnPoster(seriesPath, path);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Choosing a poster failed: " + ex.Message);
        }
    }

    private static string OwnPosterStem(string seriesPath)
        => "own-" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(seriesPath.ToLowerInvariant())))[..20];

    /// <summary>
    /// A copy of the picture is kept with the player's data, so the poster stays when the
    /// picture is later moved or deleted, and nothing is written into the series' folder.
    /// </summary>
    private void UseOwnPoster(string seriesPath, string picturePath)
    {
        if (_library is not { } library)
            return;

        try
        {
            using (var probe = File.OpenRead(picturePath))
            using (Avalonia.Media.Imaging.Bitmap.DecodeToWidth(probe, 64))
            {
                // it opens as a picture
            }

            string folder = Path.Combine(AppPaths.DataDirectory, "posters");
            Directory.CreateDirectory(folder);

            string stem = OwnPosterStem(seriesPath);
            foreach (string old in Directory.GetFiles(folder, stem + ".*"))
            {
                PlaybackOverlay?.ForgetPoster(old);
                File.Delete(old);
            }

            string kept = Path.Combine(folder, stem + Path.GetExtension(picturePath).ToLowerInvariant());
            File.Copy(picturePath, kept, overwrite: true);
            library.SetOwnPoster(seriesPath, kept);
            PlaybackOverlay?.ForgetPoster(kept);
            Diagnostics.Log("A poster was chosen for a series.");
        }
        catch (Exception ex)
        {
            Diagnostics.Log("The chosen poster could not be used: " + ex.Message);
            PlaybackOverlay?.ShowToast("That file is not a picture the player can show", "OK", () => { });
        }

        RefreshHome();
    }

    private void UseAutomaticPoster(string seriesPath)
    {
        if (_library is not { } library)
            return;

        try
        {
            library.SetOwnPoster(seriesPath, null);

            string folder = Path.Combine(AppPaths.DataDirectory, "posters");
            if (Directory.Exists(folder))
            {
                foreach (string old in Directory.GetFiles(folder, OwnPosterStem(seriesPath) + ".*"))
                {
                    PlaybackOverlay?.ForgetPoster(old);
                    File.Delete(old);
                }
            }

            Diagnostics.Log("A series has its automatic poster again.");
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Going back to the automatic poster failed: " + ex.Message);
        }

        RefreshHome();
        ScanLibrary(); // makes the automatic poster if there was none yet
    }

    private void RemoveSeriesFromLibrary(string seriesPath)
    {
        if (_library is not { } library)
            return;

        try
        {
            library.SetHidden(seriesPath, hidden: true);
            RefreshHome();

            PlaybackOverlay?.ShowToast(
                "Removed from the library — the files are untouched",
                OverlayWindow.UndoLabel,
                () =>
                {
                    try
                    {
                        library.SetHidden(seriesPath, hidden: false);
                        RefreshHome();
                    }
                    catch (Exception ex)
                    {
                        Diagnostics.Log("Undo of a library removal failed: " + ex.Message);
                    }
                });
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Removing a series from the library failed: " + ex.Message);
        }
    }

    private void RemoveRecentFile(string path)
    {
        try
        {
            _library?.RemoveRecent(path);
            RefreshHome();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Recent-file removal failed: " + ex.Message);
        }
    }

    // ---- in and out of the home screen ------------------------------------------------------

    private void PlayFromLibrary(string path)
    {
        if (!File.Exists(path))
        {
            PlaybackOverlay?.ShowToast("Can't find " + Path.GetFileName(path) + " — is its drive connected?", "OK", () => { });
            return;
        }

        StartManualPlayback(path);
        PushPlaybackState(); // the library leaves the screen now, not at the next tick
    }

    /// <summary>
    /// Back to the library: the place in the episode is kept, playback stops, and the folder is
    /// closed. "Continue watching" then leads straight back to that second.
    /// </summary>
    private void GoHome()
    {
        if (_session is null && Player is not { HasMedia: true })
            return;

        FlushCurrentPosition();
        StopDetection(wait: false);

        var overlay = PlaybackOverlay;
        overlay?.HideCards();
        overlay?.HideSettings();
        overlay?.CloseMenu();

        LeaveMini(restoreState: false);
        _pictures.Stop();
        StopRecapSearch();
        _sleepEpisodes = null;
        _sleepAt = null;

        Engine(p => p.Stop());

        _session = null;
        _currentPath = null;
        _currentHash = null;
        _currentTitle = null;
        _currentDetail = null;
        _pendingResumeSeconds = null;
        _nextSeasonEpisode = null;
        _loading = false;
        _seriesId = null;
        _seriesSettingsId = null;
        _sessionOverrides = new SessionOverrides();
        LoadSeriesState();
        RebuildSkipData();
        Title = "OffPlay";

        if (WindowState == WindowState.FullScreen)
            ToggleFullscreen(); // a library is browsed in a window

        RefreshHome();
        PushPlaybackState();
        ScanLibrary(); // an episode added to a folder since the player started shows up now
        Diagnostics.Log("Back to the library.");
    }

    // ---- a folder was opened ----------------------------------------------------------------

    /// <summary>
    /// Runs when the viewer opens a file. Off the UI thread it finds where the series goes on
    /// after this folder (the next season's first episode), and, the first time a series is
    /// played, adds it to the library.
    /// </summary>
    private void NoteFolderOpened(string filePath)
    {
        _nextSeasonEpisode = null;

        string? folder = Path.GetDirectoryName(filePath);
        if (string.IsNullOrEmpty(folder))
            return;

        var library = _library;
        Task.Run(() =>
        {
            try
            {
                var scanner = new LibraryScanner();

                var next = scanner.FirstEpisodeOfNextSeason(folder);
                if (next is not null)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        // Only while that folder is still the one open.
                        if (_session is { } session && string.Equals(Path.GetDirectoryName(session.Current.Path), folder, StringComparison.OrdinalIgnoreCase))
                            _nextSeasonEpisode = next;
                    });
                }

                if (library is null)
                    return;

                string root = scanner.FindSeriesRoot(folder);
                if (library.Covers(root) || library.HasSeries(root))
                    return;

                // One video alone in a folder is a film, not a series: it shows under Recent files.
                if (scanner.ScanSeries(root) is not { } series || series.Episodes.Count() < 2)
                    return;

                library.AddFolder(root, added: false);
                library.ReplaceSeries(root, LibraryArrangement.Apply([series], library.GetArrangement()));
                Diagnostics.Log("Added to the library: " + series.Name + " (" + series.Episodes.Count() + " episodes).");
                Dispatcher.UIThread.Post(ScanLibrary); // makes its poster
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Library update for the opened folder failed: " + ex.Message);
            }
        });
    }

    /// <summary>The next season as the idle card and the Up next card name it: its folder's name.</summary>
    private string? NextSeasonName()
        => _nextSeasonEpisode is { } first ? Path.GetFileName(Path.GetDirectoryName(first.Path)) : null;

    /// <summary>
    /// Goes on into the next season's first episode. The "Still watching?" count and what was
    /// switched "for this session" carry over: to the viewer it is the same sitting.
    /// </summary>
    private void PlayNextSeason(bool viewerInitiated)
    {
        if (_nextSeasonEpisode is not { } first)
            return;

        var count = _autoNext;
        var overrides = _sessionOverrides;

        StartManualPlayback(first.Path);

        _sessionOverrides = overrides;
        ApplySettings();

        if (!viewerInitiated)
        {
            _autoNext = count;
            _autoNext.RegisterAutoPlay();
        }
    }

    /// <summary>
    /// For the in-player episode list: "✓" beside an episode already watched, the time left
    /// beside one stopped part-way, nothing beside the rest.
    /// </summary>
    private IReadOnlyList<string?> GetEpisodeMarks()
    {
        if (_session is not { } session || _library is not { } library)
            return [];

        try
        {
            var progress = library.GetProgress(session.Items.Select(item => item.Path).ToList());
            return session.Items
                .Select(item => progress.TryGetValue(item.Path, out var known)
                    ? known.InProgress ? MinutesLeft(known) : known.Watched ? "✓" : null
                    : null)
                .ToList();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Episode progress read failed: " + ex.Message);
            return [];
        }
    }

    private static string MinutesLeft(FileProgress progress)
    {
        if (progress.DurationSeconds <= 0)
            return "started";

        int minutes = (int)Math.Ceiling((progress.DurationSeconds - progress.ResumeSeconds) / 60);
        return minutes + " min left";
    }

    private void ShutdownLibrary()
    {
        _closing = true;

        // The scan writes to the store; give it a moment to finish its step before the store closes.
        if (_libraryScanThread is { IsAlive: true } thread)
            thread.Join(TimeSpan.FromSeconds(3));
    }
}
