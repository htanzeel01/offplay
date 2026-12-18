using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Threading;
using OffPlay.Core.Files;
using OffPlay.Core.Playback;
using OffPlay.Core.Playlists;
using OffPlay.Core.Settings;
using OffPlay.Engine;
using OffPlay.Shell.Interop;
using OffPlay.Store;

namespace OffPlay.Shell.Views;

/// <summary>
/// Playback lifecycle: folder playlists, the store (resume & watched),
/// background content hashing, and the overlay window above the video.
/// </summary>
public partial class MainWindow
{
    private PlayerSettings _settings = new PlayerSettings();
    private AutoNextCoordinator _autoNext = new(new PlayerSettings().EffectiveStillWatchingAfter);
    private PlaylistSession? _session;
    private MediaDatabase? _database;
    private FilesRepository? _files;
    private ResumeRepository? _resume;
    private WatchedRepository? _watched;
    private SeriesIdentityRepository? _identity;

    /// <summary>The series the open folder is, once known (see <see cref="CurrentSeriesId"/>).</summary>
    private string? _seriesId;

    /// <summary>Set when the store could not be opened: shown to the viewer, because nothing is being saved.</summary>
    private string? _storeWarning;
    private bool _storeWarningTold;
    private string? _currentPath;
    private string? _currentHash;
    private double? _pendingResumeSeconds;
    private DispatcherTimer? _resumeSaveTimer;
    private DispatcherTimer? _overlaySyncTimer;

    internal OverlayWindow? PlaybackOverlay { get; private set; }

    private void InitializePlaybackServices()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            _database = new MediaDatabase(AppPaths.DatabasePath);
            _files = new FilesRepository(_database);
            _resume = new ResumeRepository(_database);
            _watched = new WatchedRepository(_database);
            _identity = new SeriesIdentityRepository(_database);
            _library = new LibraryRepository(_database);
            _globalValues = new Dictionary<string, string>(new SettingsRepository(_database).GetGlobal());
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Store init failed — continuing WITHOUT persistence: " + ex);

            // Everything that needs the store is switched off together, and the viewer is told (QA defect D-31).
            _database?.Dispose();
            _database = null;
            _files = null;
            _resume = null;
            _watched = null;
            _identity = null;
            _library = null;
            _storeWarning = "Watch history is off: OffPlay could not open its data file, so resume positions, "
                + "skip markers and settings are not being saved. (" + FirstLine(ex.Message) + ") Data folder: " + AppPaths.DataDirectory;
        }

        _settings = ComputeSettings();

        if (_database is not null)
        {
            Diagnostics.Log("Settings loaded: auto-skip intro=" + _settings.AutoSkipIntro + ", credits=" + _settings.AutoSkipCredits + ", recap=" + _settings.AutoSkipRecap + ".");
            RestoreVolume();
        }

        _autoNext = new AutoNextCoordinator(_settings.EffectiveStillWatchingAfter);

        Diagnostics.Log($"Playback services ready (db={(_database is null ? "unavailable" : AppPaths.DatabasePath)}).");

        // Owned transparent window above the video for the Up next / Still watching cards.
        PlaybackOverlay = new OverlayWindow();
        PlaybackOverlay.Player = BuildPlayerCallbacks();
        PlaybackOverlay.OpenSettingsRequested = OpenSettingsCard;
        SyncOverlayBounds();
        PlaybackOverlay.Show(this);

        // Keep the overlay glued to the (possibly moving) client area, and its controls current.
        _overlaySyncTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _overlaySyncTimer.Tick += (_, _) =>
        {
            SyncOverlayBounds();
            PushPlaybackState();
        };
        _overlaySyncTimer.Start();
        InitializeLibrary();
        PushPlaybackState();

        ShowStoreWarning(); // seen when the player starts without a file; said again over the first video

        // Periodic resume saves — "each file reopens where you stopped".
        _resumeSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _resumeSaveTimer.Tick += (_, _) => SaveCurrentPosition();
        _resumeSaveTimer.Start();

        StartSkipServices();
        InitializeDetection();
    }

    private void ShowStoreWarning()
    {
        if (_storeWarning is not null)
            PlaybackOverlay?.ShowToast("Watch history is off — the data file could not be opened. Details in ⚙", "OK", () => { }, seconds: 30);
    }

    /// <summary>The notice over the first video of a run; later files are not interrupted with it again.</summary>
    private void TellStoreWarningOnce()
    {
        if (_storeWarningTold)
            return;

        _storeWarningTold = true;
        ShowStoreWarning();
    }

    private void SyncOverlayBounds()
    {
        if (PlaybackOverlay is null)
            return;

        var handle = TryGetPlatformHandle();
        if (handle is null)
            return;

        var point = new Win32Native.POINT();
        if (Win32Native.GetClientRect(handle.Handle, out var rect) &&
            Win32Native.ClientToScreen(handle.Handle, ref point))
        {
            // Avalonia sizes windows in DIPs; Win32 GetClientRect reports PHYSICAL pixels.
            // Converting by RenderScaling keeps the overlay exactly over the client area on
            // scaled displays (at 125% the overlay was double-scaled and clipped the cards).
            double scaling = RenderScaling <= 0 ? 1.0 : RenderScaling;
            PlaybackOverlay.Position = new PixelPoint(point.X, point.Y);
            PlaybackOverlay.Width = (rect.Right - rect.Left) / scaling;

            // A transparent window that covers a whole monitor is composited differently by
            // Windows (the dark card and bar backgrounds wash out), so in fullscreen the overlay
            // stops one pixel short of the bottom edge.
            int trim = WindowState == Avalonia.Controls.WindowState.FullScreen ? 1 : 0;
            PlaybackOverlay.Height = (rect.Bottom - rect.Top - trim) / scaling;
        }
    }

    /// <summary>User opened a file: build its folder playlist and start at that file.</summary>
    private void StartManualPlayback(string path)
    {
        try
        {
            FlushCurrentPosition(); // keep the place in whatever was playing
            _session = new PlaylistSession(new PlaylistBuilder().Build(path));
            _sessionOverrides = new SessionOverrides(); // "for this session" ends with the folder
            _seriesId = FindKnownSeries(path);
            LoadSeriesState();
            _autoNext = new AutoNextCoordinator(_settings.EffectiveStillWatchingAfter);
            _autoNext.RegisterManualPlay();
            NoteFolderOpened(_session.Current.Path);
            StopDetection(wait: false); // the old folder's; started afresh below, once
            LoadCurrentFile();
            StartDetectionForSession();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Failed to start playback of '" + path + "': " + ex.Message);
            PlaybackOverlay?.ShowToast("Can't open " + Path.GetFileName(path), "OK", () => { });
        }
    }

    private void LoadCurrentFile()
    {
        if (_session is null || Player is null)
            return;

        var current = _session.Current;

        // "Stop after N more episodes" counts every episode started after the one it was set in.
        if (_sleepEpisodes is > 0 && _currentPath is not null && _currentPath != current.Path)
            _sleepEpisodes--;

        _creditsOffer = CreditsOffer.None;
        _pendingMarkStart = null; // a Start pressed in another episode does not belong to this one
        StopRecapSearch();
        _currentPath = current.Path;
        _currentHash = null;
        _pendingResumeSeconds = null;
        _currentTitle = DisplayTitle.FromFileName(current.FileName);
        _currentDetail = _session.Items.Count > 1
            ? $"{_session.CurrentIndex + 1} of {_session.Items.Count} · {Path.GetFileName(Path.GetDirectoryName(current.Path))}"
            : null;
        Title = "OffPlay — " + _currentTitle;
        PlaybackOverlay?.HideCards();
        RebuildSkipData();

        _loading = true;
        try
        {
            Player.PlayFile(current.Path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or MpvException)
        {
            Diagnostics.Log("Load failed: " + ex.Message);
            OnCurrentFileFailed();
            return;
        }

        PlaybackOverlay?.NotifyActivity(); // show the title and controls for a moment at each start
        RefocusDetection();

        // Content-hash on a background thread; the store keys everything by it.
        string path = current.Path;
        Task.Run(() =>
        {
            try
            {
                long sizeBytes = new FileInfo(path).Length;
                string hash = _files?.GetOrComputeHash(path) ?? FileHasher.ComputeHash(path);
                Dispatcher.UIThread.Post(() => OnFileHashReady(path, hash, sizeBytes));
                _library?.RecordRecent(new FileInfo(path).FullName);
            }
            catch (Exception ex)
            {
                Trace.WriteLine("OffPlay: hashing failed: " + ex.Message);
            }
        });
    }

    private void OnFileHashReady(string path, string hash, long sizeBytes)
    {
        if (_currentPath != path)
            return; // the viewer already moved on

        _currentHash = hash;
        _files?.Upsert(hash, sizeBytes, System.IO.Path.GetFileName(path));
        IdentifySeries(path, hash);
        StartRecapSearch(path, hash);

        bool fromStart = _playFromStartPath == path;
        _playFromStartPath = null;

        var resumePoint = fromStart ? null : _resume?.Get(hash);
        if (resumePoint is not null
            && resumePoint.PositionSeconds >= 5
            && resumePoint.PositionSeconds < resumePoint.DurationSeconds * 0.95)
        {
            _pendingResumeSeconds = resumePoint.PositionSeconds;
            TryApplyResumeSeek();
        }

        // Fingerprint markers are keyed by hash: the coordinator built at
        // FileLoaded (duration known, hash still pending) could not see them. Same playback,
        // so what was already auto-skipped (and perhaps undone) stays skipped.
        RebuildSkipData(preserveAutoSkips: true);
    }

    private void OnCurrentFileLoaded()
    {
        _loading = false;
        TryApplyResumeSeek();
        RebuildSkipData();
        TellStoreWarningOnce(); // after RebuildSkipData, which takes down whatever toast is up
        if (_toastWhenLoaded is { } wayBack)
        {
            _toastWhenLoaded = null;
            PlaybackOverlay?.ShowToast(wayBack.Title, OverlayWindow.UndoLabel, wayBack.Undo);
        }

        ApplyTrackPreferences();
        ApplyAdjustments();
        StartTimelinePictures();
        Diagnostics.Log("Playing '" + _currentTitle + "' (decoder: " + (Player?.HardwareDecoder ?? "unknown") + ").");
    }

    /// <summary>
    /// The file could not be opened or decoded: say so, and do not let one bad file end the
    /// evening — the next episode is offered exactly as if this one had finished (the viewer can
    /// cancel, and the Still watching? count still applies). The file is not marked watched.
    /// </summary>
    private void OnCurrentFileFailed()
    {
        _loading = false;
        Diagnostics.Log("Could not play '" + _currentPath + "'.");
        _toastWhenLoaded = null;
        RebuildSkipData();
        PlaybackOverlay?.ShowToast("Can't play " + (_currentTitle ?? "this file"), "OK", () => { });
        _keepToastThroughNextFile = true; // the next episode starts within seconds; the message stays its full time
        OfferNextEpisode();
    }

    /// <summary>
    /// "Resume — each file reopens where you stopped." Needs two things that arrive in either
    /// order: the content hash (to look the position up) and the engine having loaded the file.
    /// While the file is still loading the engine cannot seek — and may still report the previous
    /// file as playing — so the seek waits; <see cref="OnCurrentFileLoaded"/> calls this again.
    /// </summary>
    private void TryApplyResumeSeek()
    {
        if (_loading || _pendingResumeSeconds is not { } seconds || Player is not { HasMedia: true })
            return;

        _pendingResumeSeconds = null;
        Engine(p => p.SeekAbsolute(seconds));
    }

    private static string FirstLine(string text)
    {
        int end = text.IndexOfAny(['\r', '\n']);
        return end < 0 ? text : text[..end];
    }

    // ---- series identity (QA defect D-15) -----------------------------------------------------

    /// <summary>
    /// The series a folder is already known as, without reading a file. Null for a folder not
    /// opened before under this path: then the first file's hash decides (<see cref="IdentifySeries"/>),
    /// so a renamed or moved folder finds its settings, marks and track memory again.
    /// </summary>
    private string? FindKnownSeries(string filePath)
    {
        try
        {
            return _identity?.Find(Path.GetDirectoryName(filePath)!);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Series lookup failed: " + ex.Message);
            return null;
        }
    }

    /// <summary>A file's hash is known: settle which series this is, and load its state if that changed.</summary>
    private void IdentifySeries(string filePath, string fileHash)
    {
        if (_identity is null)
            return;

        try
        {
            string id = _identity.Resolve(Path.GetDirectoryName(filePath)!, fileHash);
            if (id == _seriesId)
                return;

            bool wasKnown = _seriesId is not null;
            _seriesId = id;
            LoadSeriesState();
            ApplyTrackPreferences();
            PlaybackOverlay?.RefreshSettings(BuildSettingsCardState());
            Diagnostics.Log(wasKnown ? "Series changed with this file." : "Series identified.");
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Series identification failed: " + ex.Message);
        }
    }

    /// <summary>
    /// The id that the open folder's marks, settings and track memory are stored under; null with
    /// no folder open or no store. If the first file's hash has not arrived yet it is worked out now.
    /// </summary>
    private string? CurrentSeriesId()
    {
        if (_session is null || _identity is null || _files is null)
            return null;

        if (_seriesId is null)
        {
            try
            {
                string path = _session.Current.Path;
                _seriesId = _identity.Resolve(Path.GetDirectoryName(path)!, _files.GetOrComputeHash(path));
                LoadSeriesState();
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Series identification failed: " + ex.Message);
            }
        }

        return _seriesId;
    }

    /// <summary>The id the series' settings are stored under: the series' root when the open folder is one of its seasons.</summary>
    private string? _seriesSettingsId;

    private readonly Dictionary<string, string> _seriesRoots = new(StringComparer.OrdinalIgnoreCase);

    private string? SettingsSeriesId()
    {
        if (_identity is null || _session is null || _seriesId is null)
            return _seriesId;

        string? folder = Path.GetDirectoryName(_session.Current.Path);
        if (string.IsNullOrEmpty(folder))
            return _seriesId;

        try
        {
            if (!_seriesRoots.TryGetValue(folder, out string? root))
            {
                root = new OffPlay.Core.Library.LibraryScanner().FindSeriesRoot(folder);
                _seriesRoots[folder] = root;
            }

            return string.Equals(root, folder, StringComparison.OrdinalIgnoreCase) ? _seriesId : _identity.ResolveFolder(root);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Series root not found, settings stay with the folder: " + ex.Message);
            return _seriesId;
        }
    }

    /// <summary>Reads what is stored for the series (its own settings and its track memory) and applies it.</summary>
    private void LoadSeriesState()
    {
        _seriesValues = new Dictionary<string, string>();
        _seriesSettingsId = _seriesId;

        if (_database is not null && _seriesId is not null)
        {
            try
            {
                var stored = new SettingsRepository(_database);
                _seriesValues = new Dictionary<string, string>(stored.GetSeries(_seriesId));

                // A season folder has an id of its own (its intro and credits are its own), but
                // "This series" means the whole series: what is stored for the series' root goes
                // over what an older build stored for the season alone.
                _seriesSettingsId = SettingsSeriesId();
                if (_seriesSettingsId is not null && _seriesSettingsId != _seriesId)
                {
                    foreach (var (key, value) in stored.GetSeries(_seriesSettingsId))
                        _seriesValues[key] = value;
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Series settings load failed — using the general ones: " + ex.Message);
            }
        }

        ApplySettings();
        LoadTrackPreferences();
        LoadAdjustments();
    }

    /// <summary>
    /// Best-effort synchronous position save at shutdown — the async timer path must not
    /// race the store's disposal.
    /// </summary>
    private void FlushCurrentPosition()
    {
        try
        {
            if (Player is not { HasMedia: true } player || _currentHash is not { } hash)
                return;

            double position = player.PositionSeconds;
            double duration = player.DurationSeconds;
            if (duration <= 0)
                return;

            if (IsFinishedAt(position, duration))
            {
                _watched?.MarkWatched(hash);
                _resume?.Clear(hash);
            }
            else
            {
                _resume?.Save(hash, position, duration);
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Shutdown position save failed: " + ex.Message);
        }
    }

    private void ShutdownPlaybackServices()
    {
        FlushCurrentPosition();
        PersistVolume();
        StopSkipServices();
        StopDetection(wait: true);
        ShutdownLibrary();
        _pictures.Shutdown();
        StopRecapSearch();

        _resumeSaveTimer?.Stop();
        _overlaySyncTimer?.Stop();

        PlaybackOverlay?.HideCards();
        PlaybackOverlay?.Close();
        PlaybackOverlay = null;

        _database?.Dispose();
    }
}
