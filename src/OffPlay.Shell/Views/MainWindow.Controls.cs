using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using OffPlay.Core.Media;
using OffPlay.Core.Playlists;
using OffPlay.Engine;
using OffPlay.Store;

namespace OffPlay.Shell.Views;

/// <summary>
/// What the control bar, the idle card and the keyboard do: pause, seek, volume, speed,
/// fullscreen, previous / next / any episode, audio and subtitle tracks (remembered per series).
/// </summary>
public partial class MainWindow
{
    private const string KeyVolume = "volume";
    private const string KeyMuted = "muted";
    private const int RaisedSubtitlePosition = 80;

    private bool _subtitlesRaised;
    private const string KeyAudioTrack = "audio_track";
    private const string KeySubtitleTrack = "subtitle_track";

    private const double SeekStepSeconds = 10;
    private const double LongSeekStepSeconds = 60;
    private const double VolumeStep = 5;
    private const double WayBackSeconds = 30;

    /// <summary>The way back to the episode just left, offered when the one chosen has loaded.</summary>
    private (string Title, Action Undo)? _toastWhenLoaded;

    private static readonly double[] SpeedSteps = [0.25, 0.5, 0.75, 1, 1.25, 1.5, 1.75, 2, 2.5, 3];

    private static readonly FilePickerFileType VideoFiles = new("Video files")
    {
        Patterns = VideoFileScanner.VideoExtensions.Select(extension => "*" + extension).ToList(),
    };

    private bool _loading;
    private string? _currentTitle;
    private string? _currentDetail;
    private string? _playFromStartPath;
    private WindowState _stateBeforeFullscreen = WindowState.Normal;
    private TrackPreference? _audioPreference;
    private TrackPreference? _subtitlePreference;

    private OverlayWindow.PlayerCallbacks BuildPlayerCallbacks() => new(
        TogglePause: TogglePause,
        SeekTo: SeekTo,
        SeekBy: SeekBy,
        SetVolume: SetVolume,
        ToggleMute: ToggleMute,
        SetSpeed: SetSpeed,
        ToggleFullscreen: ToggleFullscreen,
        Next: PlayNextManually,
        Previous: PlayPreviousEpisode,
        Replay: () => PlayEpisodeAt(_session?.CurrentIndex ?? -1, fromStart: true),
        OpenFile: OpenFileFromPicker,
        OpenPath: OpenPath,
        GetTracks: () => Player?.GetTracks() ?? [],
        SelectAudio: SelectAudio,
        SelectSubtitle: SelectSubtitle,
        GetEpisodeTitles: () => _session?.Items.Select(v => DisplayTitle.FromFileName(v.FileName)).ToList() ?? [],
        GetCurrentEpisodeIndex: () => _session?.CurrentIndex ?? -1,
        JumpToEpisode: index => PlayEpisodeAt(index),
        HandleKey: HandlePlayerKey,
        GetEpisodeMarks: GetEpisodeMarks,
        PlayNextSeason: () => PlayNextSeason(viewerInitiated: true),
        GoHome: GoHome,
        GetThumbnail: _pictures.Get,
        GetMoreMenu: GetMoreMenu,
        GetAdjustRows: GetAdjustRows);

    private void PushPlaybackState()
    {
        if (PlaybackOverlay is not { } overlay)
            return;

        var player = Player;
        var session = _session;

        overlay.UpdatePlayback(new OverlayWindow.PlaybackState(
            HasMedia: player is { HasMedia: true },
            IsLoading: _loading || _pendingStartFile is not null,
            Paused: player is { IsPaused: true },
            Position: player?.PositionSeconds ?? 0,
            Duration: player?.DurationSeconds ?? 0,
            Volume: player?.Volume ?? 100,
            Muted: player is { IsMuted: true },
            Speed: player?.Speed ?? 1,
            Title: _currentTitle,
            Detail: SleepNote() is { } note
                ? (string.IsNullOrEmpty(_currentDetail) ? note : _currentDetail + " · " + note)
                : _currentDetail,
            HasSession: session is not null,
            HasPrevious: session?.Previous is not null,
            HasNext: session?.Next is not null,
            IsFullscreen: WindowState == WindowState.FullScreen,
            NextSeason: NextSeasonName(),
            Marks: TimelineMarks(),
            IsMini: _mini));

        UpdateMediaOverlay();

        // Subtitles move up out of the control bar's way while it is showing.
        bool raise = overlay.AreControlsVisible && player is { HasMedia: true };
        if (raise != _subtitlesRaised)
        {
            _subtitlesRaised = raise;
            Engine(p => p.SetSubtitlePosition(SubtitlePosition(raise)));
        }
    }

    /// <summary>Runs an engine command; an engine refusal (nothing loaded, bad state) is logged, not thrown.</summary>
    private void Engine(Action<MpvPlayer> command)
    {
        if (Player is not { } player)
            return;

        try
        {
            command(player);
        }
        catch (MpvException ex)
        {
            Diagnostics.Log("Engine command failed: " + ex.Message);
        }
    }

    private void TogglePause()
    {
        if (Player is { HasMedia: true })
            Engine(p => p.TogglePause());
    }

    private void SeekTo(double seconds)
    {
        if (Player is { HasMedia: true })
            Engine(p => p.SeekAbsolute(seconds));
    }

    private void SeekBy(double seconds)
    {
        if (Player is { HasMedia: true })
            Engine(p => p.SeekRelative(seconds));
    }

    private void SetVolume(double volume)
        => Engine(p =>
        {
            p.SetVolume(volume);
            if (p.IsMuted && volume > 0)
                p.SetMuted(false);
        });

    private void ToggleMute() => Engine(p => p.SetMuted(!p.IsMuted));

    private void SetSpeed(double speed) => Engine(p => p.SetSpeed(speed));

    private void StepSpeed(int direction)
    {
        double current = Player?.Speed ?? 1;
        int index = Array.FindIndex(SpeedSteps, step => Math.Abs(step - current) < 0.01);
        if (index < 0)
            index = Array.IndexOf(SpeedSteps, 1.0);

        SetSpeed(SpeedSteps[Math.Clamp(index + direction, 0, SpeedSteps.Length - 1)]);
    }

    private void ToggleFullscreen()
    {
        if (_mini)
            LeaveMini(restoreState: false);

        if (WindowState == WindowState.FullScreen)
        {
            WindowState = _stateBeforeFullscreen;
        }
        else
        {
            _stateBeforeFullscreen = WindowState;
            WindowState = WindowState.FullScreen;
        }
    }

    // ---- moving between episodes ----------------------------------------------------------

    /// <summary>The viewer picked an episode (next, previous, the list, Play again).</summary>
    private void PlayEpisodeAt(int index, bool fromStart = false)
    {
        if (_session is not { } session || index < 0 || index >= session.Items.Count)
            return;

        FlushCurrentPosition(); // keep the place in the file being left
        session.JumpTo(index);
        _autoNext.RegisterManualPlay();
        _playFromStartPath = fromStart ? session.Current.Path : null;
        LoadCurrentFile();
    }

    private void PlayNextManually()
    {
        if (_session?.Next is not null)
            LeaveForEpisode(_session.CurrentIndex + 1, "Next episode: ");
        else if (_session is not null && _nextSeasonEpisode is not null)
            PlayNextSeason(viewerInitiated: true); // after a season's last episode, Next is the next season
    }

    /// <summary>
    /// One press, the previous episode. In a series, Back means the episode before: the
    /// music-player habit of starting the track over first made it take two quick presses.
    /// Starting this one over is Home (or the timeline); with no episode before, so is this.
    /// </summary>
    private void PlayPreviousEpisode()
    {
        if (_session is not { } session)
            return;

        if (session.Previous is not null)
            LeaveForEpisode(session.CurrentIndex - 1, "Previous episode: ");
        else if (Player is { HasMedia: true })
            SeekTo(0);
    }

    /// <summary>
    /// Plays another episode at the viewer's word. Left in the middle, the place is kept and a
    /// toast offers the way back to it (Undo, or U), so a press by mistake costs nothing.
    /// </summary>
    private void LeaveForEpisode(int index, string said)
    {
        if (_session is not { } session || index < 0 || index >= session.Items.Count)
            return;

        int left = session.CurrentIndex;
        bool midway = Player is { HasMedia: true } player
            && player.DurationSeconds > 0
            && player.PositionSeconds > WayBackSeconds
            && !IsFinishedAt(player.PositionSeconds, player.DurationSeconds);

        // Shown once the episode has loaded: loading it takes down the toasts of the one before.
        _toastWhenLoaded = midway
            ? (said + DisplayTitle.FromFileName(session.Items[index].FileName), () => PlayEpisodeAt(left))
            : null;
        PlayEpisodeAt(index);
    }

    private async void OpenFileFromPicker()
    {
        try
        {
            var files = await (PlaybackOverlay ?? (TopLevel)this).StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open a video",
                AllowMultiple = false,
                FileTypeFilter = [VideoFiles, FilePickerFileTypes.All],
            });

            string? path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
            if (!string.IsNullOrEmpty(path))
                StartManualPlayback(path);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Open dialog failed: " + ex.Message);
        }
    }

    private void OpenPath(string path)
    {
        if (File.Exists(path))
            StartManualPlayback(path);
        else if (Directory.Exists(path))
            AddLibraryFolder(path); // a folder dropped on the player joins the library
    }

    // ---- audio and subtitle tracks ----------------------------------------------------------

    private void SelectAudio(MediaTrack track)
    {
        Engine(p => p.SetAudioTrack(track.Id));
        _audioPreference = TrackPreference.From(track);
        PersistSeriesValue(KeyAudioTrack, _audioPreference.Serialize());
    }

    private void SelectSubtitle(MediaTrack? track)
    {
        Engine(p => p.SetSubtitleTrack(track?.Id));
        _subtitlePreference = track is null ? TrackPreference.Disabled : TrackPreference.From(track);
        PersistSeriesValue(KeySubtitleTrack, _subtitlePreference.Serialize());
    }

    private void CycleAudio()
    {
        var tracks = (Player?.GetTracks() ?? []).Where(t => t.Kind == MediaTrackKind.Audio).ToList();
        if (tracks.Count < 2)
            return;

        int current = tracks.FindIndex(t => t.Selected);
        var next = tracks[(current + 1) % tracks.Count];
        SelectAudio(next);
        PlaybackOverlay?.ShowToast("Audio: " + next.Label, "OK", () => { });
    }

    private void CycleSubtitles()
    {
        var tracks = (Player?.GetTracks() ?? []).Where(t => t.Kind == MediaTrackKind.Subtitle).ToList();
        if (tracks.Count == 0)
            return;

        int current = tracks.FindIndex(t => t.Selected);
        var next = current + 1 < tracks.Count ? tracks[current + 1] : null; // after the last one: off
        SelectSubtitle(next);
        PlaybackOverlay?.ShowToast("Subtitles: " + (next?.Label ?? "Off"), "OK", () => { });
    }

    /// <summary>The series folder's remembered audio and subtitle choice, read when a folder is opened.</summary>
    private void LoadTrackPreferences()
    {
        _audioPreference = TrackPreference.Parse(_seriesValues.GetValueOrDefault(KeyAudioTrack));
        _subtitlePreference = TrackPreference.Parse(_seriesValues.GetValueOrDefault(KeySubtitleTrack));
    }

    /// <summary>Each new file starts with the engine's default tracks; put the viewer's choice back.</summary>
    private void ApplyTrackPreferences()
    {
        if (Player is not { HasMedia: true } player || (_audioPreference is null && _subtitlePreference is null))
            return;

        var tracks = player.GetTracks();

        if (_audioPreference?.Resolve(tracks, MediaTrackKind.Audio) is { Selected: false } audio)
            Engine(p => p.SetAudioTrack(audio.Id));

        if (_subtitlePreference is { Off: true })
        {
            if (tracks.Any(t => t.Kind == MediaTrackKind.Subtitle && t.Selected))
                Engine(p => p.SetSubtitleTrack(null));
        }
        else if (_subtitlePreference?.Resolve(tracks, MediaTrackKind.Subtitle) is { Selected: false } subtitle)
        {
            Engine(p => p.SetSubtitleTrack(subtitle.Id));
        }
    }

    private void PersistSeriesValue(string key, string value)
    {
        if (_database is null || _session is null || CurrentSeriesId() is not { } seriesId)
            return;

        _seriesValues[key] = value;

        try
        {
            string folder = Path.GetDirectoryName(_session.Current.Path) ?? string.Empty;
            string target = _seriesSettingsId ?? seriesId;
            if (target != seriesId)
                folder = Path.GetDirectoryName(folder) ?? folder; // the series' root, above its seasons

            new SettingsRepository(_database).SetSeriesValue(target, Path.GetFileName(folder) ?? string.Empty, key, value);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Series setting save failed: " + ex.Message);
        }
    }

    // ---- volume memory ------------------------------------------------------------------------

    private void RestoreVolume()
    {
        if (_database is null || Player is null)
            return;

        try
        {
            var global = new SettingsRepository(_database).GetGlobal();
            if (global.TryGetValue(KeyVolume, out var rawVolume)
                && double.TryParse(rawVolume, NumberStyles.Float, CultureInfo.InvariantCulture, out double volume))
            {
                Engine(p => p.SetVolume(volume));
            }

            if (global.TryGetValue(KeyMuted, out var rawMuted) && bool.TryParse(rawMuted, out bool muted))
                Engine(p => p.SetMuted(muted));
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Volume restore failed: " + ex.Message);
        }
    }

    private void PersistVolume()
    {
        if (_database is null || Player is not { } player)
            return;

        try
        {
            var settings = new SettingsRepository(_database);
            settings.SetGlobalValue(KeyVolume, player.Volume.ToString("0.#", CultureInfo.InvariantCulture));
            settings.SetGlobalValue(KeyMuted, player.IsMuted.ToString());
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Volume save failed: " + ex.Message);
        }
    }

    // ---- keyboard -----------------------------------------------------------------------------

    /// <summary>The player's keyboard map. Returns true when the key was used.</summary>
    internal bool HandlePlayerKey(Key key, KeyModifiers modifiers)
    {
        if (IsRepeatedMediaKey(key))
            return true;

        if ((modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0)
        {
            if (modifiers == KeyModifiers.Control && key == Key.O)
            {
                OpenFileFromPicker();
                return true;
            }

            if (modifiers == KeyModifiers.Control && key == Key.Z)
                return PlaybackOverlay?.PressUndo() == true;

            if (modifiers == KeyModifiers.Control && key == Key.S && Player is { HasMedia: true })
            {
                TakeScreenshot();
                return true;
            }

            return false;
        }

        var overlay = PlaybackOverlay;

        switch (key)
        {
            case Key.F or Key.F11:
                ToggleFullscreen();
                return true;

            case Key.Escape:
                if (overlay?.IsMenuOpen == true)
                    overlay.CloseMenu();
                else if (overlay?.IsSettingsOpen == true)
                    overlay.HideSettings();
                else if (overlay?.DismissEndCard() == true)
                { }
                else if (_mini)
                    LeaveMini(restoreState: true);
                else if (WindowState == WindowState.FullScreen)
                    ToggleFullscreen();
                else
                    return false;
                return true;

            case Key.N or Key.MediaNextTrack:
                if (overlay?.ConfirmEndCard() != true)
                    PlayNextManually();
                return true;

            case Key.H when _session is not null || Player is { HasMedia: true }:
                GoHome();
                return true;
        }

        // Up next at the credits, the video still playing: Enter takes it, every other key is the player's.
        if (overlay?.IsEndCardVisible == true && Player is { HasMedia: true } && key == Key.Enter)
        {
            overlay.ConfirmEndCard();
            return true;
        }

        // An end card is up and nothing plays: Enter or Space answers it.
        if (overlay?.IsEndCardVisible == true && Player is not { HasMedia: true })
        {
            if (key is Key.Enter or Key.Space)
            {
                overlay.ConfirmEndCard();
                return true;
            }

            return false;
        }

        if (Player is not { HasMedia: true } player)
        {
            // Nothing playing: the idle card's actions.
            switch (key)
            {
                case Key.Enter or Key.Space when _session is not null:
                    PlayEpisodeAt(_session.CurrentIndex, fromStart: true);
                    return true;
                case Key.P or Key.MediaPreviousTrack when _session?.Previous is not null:
                    PlayEpisodeAt(_session.CurrentIndex - 1);
                    return true;
                default:
                    return false;
            }
        }

        bool shift = (modifiers & KeyModifiers.Shift) != 0;
        double step = shift ? LongSeekStepSeconds : SeekStepSeconds;

        switch (key)
        {
            case Key.Space or Key.K or Key.MediaPlayPause:
                TogglePause();
                return true;

            case Key.MediaStop:
                if (!player.IsPaused)
                    TogglePause();
                return true;

            case Key.Left or Key.J:
                SeekBy(-step);
                return true;

            case Key.Right or Key.L:
                SeekBy(step);
                return true;

            case Key.Up:
                SetVolume(Math.Min(MpvPlayer.MaxVolume, (player.IsMuted ? 0 : player.Volume) + VolumeStep));
                return true;

            case Key.Down:
                SetVolume(Math.Max(0, (player.IsMuted ? 0 : player.Volume) - VolumeStep));
                return true;

            case Key.M or Key.VolumeMute:
                ToggleMute();
                return true;

            case Key.P or Key.MediaPreviousTrack:
                PlayPreviousEpisode();
                return true;

            case Key.S or Key.Enter:
                return overlay?.PressSkipButton() == true;

            case Key.U:
                return overlay?.PressUndo() == true;

            case Key.OemOpenBrackets:
                StepSpeed(-1);
                return true;

            case Key.OemCloseBrackets:
                StepSpeed(1);
                return true;

            case Key.Back:
                SetSpeed(1);
                return true;

            case Key.A:
                CycleAudio();
                return true;

            case Key.I:
                ToggleMini();
                return true;

            case Key.OemPeriod:
                StepFrame(forward: true);
                return true;

            case Key.OemComma:
                StepFrame(forward: false);
                return true;

            case Key.Z:
                NudgeDelay(audio: shift, by: -0.1);
                return true;

            case Key.X:
                NudgeDelay(audio: shift, by: 0.1);
                return true;

            case Key.C:
                CycleSubtitles();
                return true;

            case Key.Home:
                SeekTo(0);
                return true;

            case >= Key.D0 and <= Key.D9 when !shift && player.DurationSeconds > 0:
                SeekTo(player.DurationSeconds * (key - Key.D0) / 10);
                return true;

            case >= Key.NumPad0 and <= Key.NumPad9 when player.DurationSeconds > 0:
                SeekTo(player.DurationSeconds * (key - Key.NumPad0) / 10);
                return true;

            default:
                return false;
        }
    }
}
