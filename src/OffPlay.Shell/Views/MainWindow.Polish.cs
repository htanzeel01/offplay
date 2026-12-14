using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using OffPlay.Core.Markers;
using OffPlay.Core.Playlists;

namespace OffPlay.Shell.Views;

/// <summary>
/// What a local player can do that a streaming site cannot, or does worse: pictures on the
/// timeline, subtitle and audio adjustments remembered per series, a mini player, screenshots,
/// frame stepping, a sleep timer, and a window that reopens where it was left.
/// </summary>
public partial class MainWindow
{
    // ---- timeline: sections and pictures ----------------------------------------------------

    private readonly TimelinePictures _pictures = new(Path.Combine(AppPaths.DataDirectory, "thumbs"));

    private IReadOnlyList<OverlayWindow.TimelineMark> TimelineMarks()
    {
        var marks = _skipCoordinator?.Markers
            .Select(marker => new OverlayWindow.TimelineMark(
                marker.StartSeconds,
                marker.EndSeconds,
                marker.Kind == MarkerKind.Intro ? "Intro" : "Credits"))
            .ToList() ?? [];

        if (_recap is { } recap)
        {
            marks.Add(new OverlayWindow.TimelineMark(recap.Start, recap.End, "Recap"));
            marks.Sort((a, b) => a.Start.CompareTo(b.Start));
        }

        return marks;
    }

    /// <summary>A few seconds after a file starts, so the pass does not compete with the start or with finding the intro.</summary>
    private void StartTimelinePictures()
    {
        _pictures.Stop();

        if (_currentPath is not { } path)
            return;

        DispatcherTimer.RunOnce(
            () =>
            {
                if (_currentPath == path && Player is { HasMedia: true, DurationSeconds: > 0 } player)
                    _pictures.Start(path, player.DurationSeconds);
            },
            TimeSpan.FromSeconds(5));
    }

    // ---- subtitle and audio adjustments, remembered per series -------------------------------

    private const string KeySubtitleDelay = "sub_delay";
    private const string KeyAudioDelay = "audio_delay";
    private const string KeySubtitleScale = "sub_scale";
    private const string KeySubtitleRaise = "sub_raise";

    private double _subtitleDelay;
    private double _audioDelay;
    private double _subtitleScale = 1;

    /// <summary>How far above the file's own place the subtitles sit, in percent of the picture height.</summary>
    private int _subtitleRaise;

    private int SubtitlePosition(bool controlsShowing)
        => Math.Min(100 - _subtitleRaise, controlsShowing ? RaisedSubtitlePosition : 100);

    /// <summary>Reads the series' adjustments (or the neutral ones) and puts them on the engine.</summary>
    private void LoadAdjustments()
    {
        _subtitleDelay = SeriesNumber(KeySubtitleDelay, 0);
        _audioDelay = SeriesNumber(KeyAudioDelay, 0);
        _subtitleScale = SeriesNumber(KeySubtitleScale, 1);
        _subtitleRaise = (int)SeriesNumber(KeySubtitleRaise, 0);
        ApplyAdjustments();
    }

    private double SeriesNumber(string key, double fallback)
        => _seriesValues.TryGetValue(key, out string? raw)
            && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            ? value
            : fallback;

    private void ApplyAdjustments()
        => Engine(p =>
        {
            p.SetSubtitleDelay(_subtitleDelay);
            p.SetAudioDelay(_audioDelay);
            p.SetSubtitleScale(_subtitleScale);
            p.SetSubtitlePosition(SubtitlePosition(_subtitlesRaised));
        });

    private void ChangeAdjustment(string key, double value)
    {
        switch (key)
        {
            case KeySubtitleDelay:
                _subtitleDelay = Math.Round(Math.Clamp(value, -30, 30), 1);
                value = _subtitleDelay;
                break;
            case KeyAudioDelay:
                _audioDelay = Math.Round(Math.Clamp(value, -30, 30), 1);
                value = _audioDelay;
                break;
            case KeySubtitleScale:
                _subtitleScale = Math.Round(Math.Clamp(value, 0.5, 2.5), 1);
                value = _subtitleScale;
                break;
            case KeySubtitleRaise:
                _subtitleRaise = (int)Math.Clamp(value, 0, 50);
                value = _subtitleRaise;
                break;
        }

        ApplyAdjustments();
        PersistSeriesValue(key, value.ToString("0.#", CultureInfo.InvariantCulture));
    }

    private static string Signed(double seconds)
        => seconds == 0 ? "0 s" : seconds.ToString("+0.0;−0.0", CultureInfo.InvariantCulture) + " s";

    private IReadOnlyList<OverlayWindow.AdjustRow> GetAdjustRows(bool subtitles)
        => subtitles
            ?
            [
                new("Delay", () => Signed(_subtitleDelay),
                    () => ChangeAdjustment(KeySubtitleDelay, _subtitleDelay - 0.1),
                    () => ChangeAdjustment(KeySubtitleDelay, _subtitleDelay + 0.1)),
                new("Size", () => (_subtitleScale * 100).ToString("0", CultureInfo.InvariantCulture) + "%",
                    () => ChangeAdjustment(KeySubtitleScale, _subtitleScale - 0.1),
                    () => ChangeAdjustment(KeySubtitleScale, _subtitleScale + 0.1)),
                new("Raise", () => _subtitleRaise + "%",
                    () => ChangeAdjustment(KeySubtitleRaise, _subtitleRaise - 5),
                    () => ChangeAdjustment(KeySubtitleRaise, _subtitleRaise + 5)),
            ]
            :
            [
                new("Delay", () => Signed(_audioDelay),
                    () => ChangeAdjustment(KeyAudioDelay, _audioDelay - 0.1),
                    () => ChangeAdjustment(KeyAudioDelay, _audioDelay + 0.1)),
            ];

    private void NudgeDelay(bool audio, double by)
    {
        if (audio)
        {
            ChangeAdjustment(KeyAudioDelay, _audioDelay + by);
            PlaybackOverlay?.ShowToast("Audio delay " + Signed(_audioDelay), "OK", () => { }, seconds: 2);
        }
        else
        {
            ChangeAdjustment(KeySubtitleDelay, _subtitleDelay + by);
            PlaybackOverlay?.ShowToast("Subtitle delay " + Signed(_subtitleDelay), "OK", () => { }, seconds: 2);
        }
    }

    // ---- the More menu: mini player, screenshot, sleep timer ---------------------------------

    private static readonly int[] SleepMinutes = [30, 60, 90];

    /// <summary>Episodes still to play after the one on screen before the player stops; 0 = stop after this one.</summary>
    private int? _sleepEpisodes;
    private DateTime? _sleepAt;

    private IReadOnlyList<OverlayWindow.MenuEntry> GetMoreMenu()
    {
        var entries = new List<OverlayWindow.MenuEntry>
        {
            new(_mini ? "Leave the mini player" : "Mini player", _mini, ToggleMini, "I"),
            new("Take a screenshot", false, TakeScreenshot, "Ctrl+S"),
            new("Stop playing", false, () => { }, IsHeader: true),
            new("Never", _sleepEpisodes is null && _sleepAt is null, () => SetSleep(null, null)),
            new("After this episode", _sleepEpisodes == 0, () => SetSleep(0, null)),
        };

        foreach (int more in new[] { 1, 2, 3 })
        {
            entries.Add(new(
                more == 1 ? "After one more episode" : $"After {more} more episodes",
                _sleepEpisodes == more,
                () => SetSleep(more, null)));
        }

        // A timer already running shows what is left of it on the row it was started from.
        int? left = _sleepAt is { } at ? (int)Math.Ceiling((at - DateTime.UtcNow).TotalMinutes) : null;
        int? chosen = left is { } l ? SleepMinutes.FirstOrDefault(m => m >= l, SleepMinutes[^1]) : null;
        foreach (int minutes in SleepMinutes)
        {
            entries.Add(new(
                $"In {minutes} minutes",
                chosen == minutes,
                () => SetSleep(null, DateTime.UtcNow.AddMinutes(minutes)),
                chosen == minutes ? left + " min left" : null));
        }

        return entries;
    }

    private void SetSleep(int? episodes, DateTime? at)
    {
        _sleepEpisodes = episodes;
        _sleepAt = at;

        string said = episodes switch
        {
            0 => "Stops after this episode",
            1 => "Stops after one more episode",
            > 1 => $"Stops after {episodes} more episodes",
            _ => at is { } time ? $"Stops in {Math.Round((time - DateTime.UtcNow).TotalMinutes)} minutes" : "Sleep timer off",
        };
        PlaybackOverlay?.ShowToast(said, "OK", () => { }, seconds: 3);
        Diagnostics.Log("Sleep timer: " + said + ".");
    }

    /// <summary>A short note for the title strip while a sleep timer is set.</summary>
    private string? SleepNote()
        => _sleepEpisodes switch
        {
            0 => "stops after this episode",
            1 => "stops after one more episode",
            > 1 => $"stops after {_sleepEpisodes} more episodes",
            _ => _sleepAt is { } at ? $"stops in {Math.Max(1, (int)Math.Ceiling((at - DateTime.UtcNow).TotalMinutes))} min" : null,
        };

    /// <summary>The clock half of the sleep timer; runs on the skip poll.</summary>
    private void PollSleepTimer()
    {
        if (_sleepAt is not { } at || DateTime.UtcNow < at)
            return;

        _sleepAt = null;
        PlaybackOverlay?.HideCards(); // a countdown must not start the next episode after this
        _creditsOffer = CreditsOffer.Declined;

        if (Player is { HasMedia: true, IsPaused: false })
            Engine(p => p.Pause());

        PlaybackOverlay?.ShowToast("Sleep timer: paused", "OK", () => { }, seconds: 3600);
        Diagnostics.Log("Sleep timer: time is up, paused.");
    }

    /// <summary>
    /// Asked when the next episode would be offered. True when the sleep timer says this episode
    /// was the last: nothing is offered, and the timer is spent.
    /// </summary>
    private bool SleepStopsHere()
    {
        if (_sleepEpisodes != 0)
            return false;

        _sleepEpisodes = null;
        PlaybackOverlay?.ShowToast("Sleep timer: stopped after this episode", "OK", () => { }, seconds: 3600);
        Diagnostics.Log("Sleep timer: stopped after the episode.");
        return true;
    }

    private void TakeScreenshot()
    {
        if (Player is not { HasMedia: true } player)
            return;

        try
        {
            string folder = ScreenshotFolder();
            Directory.CreateDirectory(folder);

            var at = TimeSpan.FromSeconds(Math.Floor(player.PositionSeconds));
            string name = (_currentTitle ?? "OffPlay") + $" {(int)at.TotalHours}h{at.Minutes:00}m{at.Seconds:00}s";
            foreach (char bad in Path.GetInvalidFileNameChars())
                name = name.Replace(bad, '_');

            string path = Path.Combine(folder, name + ".png");

            // Writing a full-size PNG takes a second or more; the engine does it on a worker
            // thread so the controls keep answering (found Dec 7: they froze while it wrote).
            Task.Run(() =>
            {
                try
                {
                    player.ScreenshotToFile(path);
                    Diagnostics.Log("Screenshot: " + path);
                    Dispatcher.UIThread.Post(() =>
                        PlaybackOverlay?.ShowToast("Screenshot saved", "Show", () => RevealInExplorer(path), seconds: 5));
                }
                catch (Exception ex)
                {
                    Diagnostics.Log("Screenshot failed: " + ex.Message);
                    Dispatcher.UIThread.Post(() => PlaybackOverlay?.ShowToast("Could not save a screenshot", "OK", () => { }));
                }
            });
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Screenshot failed: " + ex.Message);
            PlaybackOverlay?.ShowToast("Could not save a screenshot", "OK", () => { });
        }
    }

    /// <summary>Pictures\OffPlay; with a data folder of its own (a test run, a second copy), inside that.</summary>
    internal static string ScreenshotFolder()
        => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OFFPLAY_DATA_DIR"))
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "OffPlay")
            : Path.Combine(AppPaths.DataDirectory, "screenshots");

    private static void RevealInExplorer(string path)
    {
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            start.ArgumentList.Add("/select," + path);
            System.Diagnostics.Process.Start(start)?.Dispose();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Could not open Explorer: " + ex.Message);
        }
    }

    private void StepFrame(bool forward)
    {
        if (Player is { HasMedia: true })
            Engine(p => p.FrameStep(forward));
    }

    // ---- media keys while another window is in front ---------------------------------------------

    private uint _shellHookMessage;
    private IntPtr _shellHookWindow;
    private OffPlay.Shell.Interop.MediaOverlay? _mediaOverlay;
    private int _lastMediaKind = -1;
    private long _lastMediaAt;

    /// <summary>
    /// With the player in front, the keyboard's media keys arrive as ordinary keys. With another
    /// window in front, Windows passes a media key that window did not use to "shell hook"
    /// windows; registering as one lets play/pause, next and previous on a keyboard or headset
    /// work while the player is in the background.
    /// </summary>
    private void StartBackgroundMediaKeys(IntPtr handle)
    {
        _mediaOverlay = OffPlay.Shell.Interop.MediaOverlay.TryCreate(handle, OnOverlayButton, Diagnostics.Log);
        if (_mediaOverlay is not null)
            Diagnostics.Log("Windows media overlay: joined.");

        try
        {
            _shellHookMessage = OffPlay.Shell.Interop.Win32Native.RegisterWindowMessage("SHELLHOOK");
            if (_shellHookMessage == 0 || !OffPlay.Shell.Interop.Win32Native.RegisterShellHookWindow(handle))
            {
                Diagnostics.Log("Media keys in the background are not available.");
                return;
            }

            _shellHookWindow = handle;
            Win32Properties.AddWndProcHookCallback(this, OnWindowMessage);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Media keys in the background are not available: " + ex.Message);
        }
    }

    private void StopBackgroundMediaKeys()
    {
        _mediaOverlay?.Dispose();
        _mediaOverlay = null;

        if (_shellHookWindow != IntPtr.Zero)
            OffPlay.Shell.Interop.Win32Native.DeregisterShellHookWindow(_shellHookWindow);

        _shellHookWindow = IntPtr.Zero;
    }

    private IntPtr OnWindowMessage(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != _shellHookMessage || _shellHookMessage == 0 || wParam.ToInt64() != OffPlay.Shell.Interop.Win32Native.HShellAppCommand)
            return IntPtr.Zero;

        // In front, the same press has already arrived as a key.
        IntPtr front = OffPlay.Shell.Interop.Win32Native.GetForegroundWindow();
        if (front == hWnd || front == (PlaybackOverlay?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero))
            return IntPtr.Zero;

        int command = (int)((lParam.ToInt64() >> 16) & 0x0FFF);
        HandleMediaCommand(command, "Media key from the background");
        return IntPtr.Zero;
    }

    /// <summary>A button of Windows' media overlay; it arrives on a thread of Windows' own.</summary>
    private void OnOverlayButton(int button)
    {
        int command = button switch
        {
            OffPlay.Shell.Interop.MediaOverlay.ButtonPlay => 46,
            OffPlay.Shell.Interop.MediaOverlay.ButtonPause => 47,
            OffPlay.Shell.Interop.MediaOverlay.ButtonStop => 13,
            OffPlay.Shell.Interop.MediaOverlay.ButtonNext => 11,
            OffPlay.Shell.Interop.MediaOverlay.ButtonPrevious => 12,
            _ => 0,
        };

        if (command != 0)
            Dispatcher.UIThread.Post(() => HandleMediaCommand(command, "Media overlay button"));
    }

    /// <summary>What Windows' media overlay shows: the episode while one is loaded, nothing otherwise.</summary>
    private void UpdateMediaOverlay()
    {
        if (_mediaOverlay is not { } overlay)
            return;

        if (Player is { HasMedia: true } player)
        {
            overlay.Show(
                string.IsNullOrEmpty(_currentTitle) ? "OffPlay" : _currentTitle,
                _currentDetail ?? string.Empty,
                playing: !player.IsPaused,
                hasNext: _session?.Next is not null,
                hasPrevious: true);
        }
        else
        {
            overlay.Hide();
        }
    }

    /// <summary>
    /// One press of a media key can reach the player by more than one road: as a key, through the
    /// media overlay, and as a message passed on by Windows. Only the first within a moment counts.
    /// Kinds: 0 play, pause and stop; 1 next; 2 previous.
    /// </summary>
    private bool FirstOfItsKind(int kind)
    {
        long now = Environment.TickCount64;
        if (kind == _lastMediaKind && now - _lastMediaAt < 400)
            return false;

        _lastMediaKind = kind;
        _lastMediaAt = now;
        return true;
    }

    private static int? MediaKind(Avalonia.Input.Key key) => key switch
    {
        Avalonia.Input.Key.MediaPlayPause or Avalonia.Input.Key.MediaStop => 0,
        Avalonia.Input.Key.MediaNextTrack => 1,
        Avalonia.Input.Key.MediaPreviousTrack => 2,
        _ => null,
    };

    /// <summary>True when this media key is the echo of a press the player has already acted on.</summary>
    private bool IsRepeatedMediaKey(Avalonia.Input.Key key) => MediaKind(key) is { } kind && !FirstOfItsKind(kind);

    /// <summary>An APPCOMMAND_MEDIA_* number from Windows. True when it was one of ours.</summary>
    internal bool HandleMediaCommand(int command, string from)
    {
        const int NextTrack = 11, PreviousTrack = 12, Stop = 13, PlayPause = 14, Play = 46, Pause = 47;
        bool playing = Player is { HasMedia: true };
        bool paused = Player is { HasMedia: true, IsPaused: true };

        int kind = command switch
        {
            NextTrack => 1,
            PreviousTrack => 2,
            Stop or PlayPause or Play or Pause => 0,
            _ => -1,
        };

        if (kind < 0)
            return false;
        if (!FirstOfItsKind(kind))
            return true;

        switch (command)
        {
            case PlayPause when playing:
                TogglePause();
                break;
            case Play when paused:
            case Pause or Stop when playing && !paused:
                TogglePause();
                break;
            case NextTrack when _session is not null:
                if (PlaybackOverlay?.ConfirmEndCard() != true)
                    PlayNextManually();
                break;
            case PreviousTrack when _session is not null:
                PlayPreviousEpisode();
                break;
            default:
                return false;
        }

        Diagnostics.Log(from + ": " + command + ".");
        return true;
    }

    // ---- mini player ----------------------------------------------------------------------------

    private const double MiniWidth = 480;
    private const double MiniHeight = 270;

    private bool _mini;
    private WindowState _stateBeforeMini = WindowState.Normal;
    private PixelPoint _positionBeforeMini;
    private Size _sizeBeforeMini;

    /// <summary>A small window that stays above the others, in the screen's lower right corner; again to go back.</summary>
    private void ToggleMini()
    {
        if (_mini)
        {
            LeaveMini(restoreState: true);
            return;
        }

        if (Player is not { HasMedia: true })
            return;

        _stateBeforeMini = WindowState;
        if (WindowState != WindowState.Normal)
            WindowState = WindowState.Normal;

        _positionBeforeMini = _normalPosition ?? Position;
        _sizeBeforeMini = _normalSize ?? new Size(Width, Height);
        _mini = true;

        Size chrome = (FrameSize ?? ClientSize) - ClientSize;
        MinWidth = 320;
        MinHeight = 180;
        Width = MiniWidth;
        Height = MiniHeight;
        Topmost = true;

        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is { } screen)
        {
            double scale = screen.Scaling <= 0 ? 1 : screen.Scaling;
            int width = (int)Math.Ceiling((MiniWidth + chrome.Width) * scale);
            int height = (int)Math.Ceiling((MiniHeight + chrome.Height) * scale);
            Position = new PixelPoint(screen.WorkingArea.Right - width - 16, screen.WorkingArea.Bottom - height - 16);
        }

        PlaybackOverlay?.CloseMenu();
        PlaybackOverlay?.HideSettings();
        Diagnostics.Log("Mini player on.");
    }

    private void LeaveMini(bool restoreState)
    {
        if (!_mini)
            return;

        _mini = false;
        Topmost = false;
        MinWidth = 640;
        MinHeight = 400;
        Width = _sizeBeforeMini.Width;
        Height = _sizeBeforeMini.Height;
        Position = _positionBeforeMini;

        if (restoreState && _stateBeforeMini != WindowState.Normal)
            WindowState = _stateBeforeMini;

        Diagnostics.Log("Mini player off.");
    }

    // ---- the window reopens where it was left ---------------------------------------------------

    private sealed record WindowPlacement(int X, int Y, double Width, double Height, string State);

    private static string PlacementPath => Path.Combine(AppPaths.DataDirectory, "window.json");

    /// <summary>The window's place and size while it is an ordinary window (not maximised, fullscreen or mini).</summary>
    private PixelPoint? _normalPosition;
    private Size? _normalSize;
    private WindowState? _stateToRestore;

    /// <summary>Called from the constructor, before the window shows: no jump from the default place.</summary>
    private void RestoreWindowPlacement()
    {
        PositionChanged += (_, _) => NoteNormalPlacement();
        Resized += (_, _) => NoteNormalPlacement();

        try
        {
            if (!File.Exists(PlacementPath))
                return;

            var saved = JsonSerializer.Deserialize<WindowPlacement>(File.ReadAllText(PlacementPath));
            if (saved is null || saved.Width < MinWidth || saved.Height < MinHeight || saved.Width > 10000 || saved.Height > 10000)
                return;

            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(saved.X, saved.Y);
            Width = saved.Width;
            Height = saved.Height;

            if (Enum.TryParse(saved.State, out WindowState state) && state is WindowState.Maximized or WindowState.FullScreen)
                _stateToRestore = state;
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Window placement not restored: " + ex.Message);
        }
    }

    /// <summary>Maximised and fullscreen are applied once the window is up, from its remembered ordinary place.</summary>
    private void ApplyRestoredWindowState()
    {
        if (_stateToRestore is not { } state)
            return;

        _stateToRestore = null;
        if (state == WindowState.FullScreen)
            ToggleFullscreen();
        else
            WindowState = state;
    }

    private void NoteNormalPlacement()
    {
        if (WindowState != WindowState.Normal || _mini || !IsVisible)
            return;

        _normalPosition = Position;
        _normalSize = new Size(Width, Height);
    }

    private void SaveWindowPlacement()
    {
        try
        {
            PixelPoint position = _mini ? _positionBeforeMini : _normalPosition ?? Position;
            Size size = _mini ? _sizeBeforeMini : _normalSize ?? new Size(Width, Height);
            WindowState state = _mini ? _stateBeforeMini : WindowState;
            if (state == WindowState.Minimized)
                state = WindowState.Normal;

            if (double.IsNaN(size.Width) || double.IsNaN(size.Height))
                return;

            Directory.CreateDirectory(AppPaths.DataDirectory);
            File.WriteAllText(PlacementPath, JsonSerializer.Serialize(
                new WindowPlacement(position.X, position.Y, size.Width, size.Height, state.ToString())));
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Window placement not saved: " + ex.Message);
        }
    }
}
