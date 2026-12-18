using Android.App;
using Android.OS;
using Android.Views;
using OffPlay.Core.Markers;
using OffPlay.Core.Media;
using OffPlay.Core.Playback;
using OffPlay.Core.Playlists;
using OffPlay.Core.Settings;
using OffPlay.Engine;
using OffPlay.Store;

namespace OffPlay.Droid;

/// <summary>
/// Playback, with the Windows player's rules: the folder plays in episode order from the file
/// opened; each file resumes where it was left; Skip Intro / Skip Credits from chapters, hand
/// marks and the sections detection finds (PlayerActivity.Detection), Skip Recap from the
/// recap search (PlayerActivity.Recap); Up next when trusted credits start or the
/// file ends; a file counts as watched at 95% or inside credits that run to its end.
/// </summary>
public sealed partial class PlayerActivity
{
    private enum UpNextState
    {
        None,
        AtCredits,
        AtEnd,
        Cancelled,
    }

    private const double ResumeMinimumSeconds = 5;
    private const long SaveEveryMs = 5000;

    private PlaylistSession? _session;
    private AutoNextCoordinator _autoNext = new(0);
    private PlayerSettings _settings = new();
    private string? _path;
    private string? _hash;
    private string? _seriesId;
    private bool _loading;
    private double? _pendingResume;
    private int _loadToken;
    private bool _announced;
    private bool _markedWatched;
    private long _lastSaveAt;
    private long _lastStateAt;

    private SkipCoordinator? _skip;
    private readonly HashSet<MarkerKind> _autoSkippedKinds = [];
    private double? _skipTarget;
    private string? _skipLabel;

    private UpNextState _upNext;
    private int _countdownLeft;
    private long _nextTickAt;

    private (MarkerKind Kind, double Start)? _pendingMark;

    // ---- opening ---------------------------------------------------------------------------

    /// <summary>What opening a file needs from the disk and the store, read off the screen's thread.</summary>
    private sealed record OpenPlan(string Path, string Folder, FolderPlaylist Playlist, string? SeriesId, PlayerSettings Settings);

    private int _openToken;

    /// <summary>Reads the folder and the series' settings. Slow on a big folder or a busy card: never on the screen's thread.</summary>
    private static OpenPlan Prepare(string path)
    {
        FolderPlaylist playlist;
        try
        {
            playlist = new PlaylistBuilder().Build(path);
        }
        catch (Exception ex)
        {
            AppLog.Info($"Folder could not be read ({ex.Message}); playing the file alone.");
            playlist = new FolderPlaylist([new VideoFile(path, Path.GetFileName(path))], 0);
        }

        string folder = Path.GetDirectoryName(path) ?? "";
        string? knownSeries = AppServices.Use(db => new SeriesIdentityRepository(db).Find(folder), null);
        return new OpenPlan(path, folder, playlist, knownSeries, AppServices.LoadSettings(knownSeries));
    }

    /// <summary>Another video, while the player is open (from the gallery or a file manager).</summary>
    private void Open(string path)
    {
        int token = ++_openToken;
        _spinner.Visibility = ViewStates.Visible;
        Task.Run(() =>
        {
            var plan = Prepare(path);
            OnUi(() =>
            {
                if (token == _openToken)
                    Start(plan);
            });
        });
    }

    private void Start(OpenPlan plan)
    {
        _session = new PlaylistSession(plan.Playlist);
        _seriesId = plan.SeriesId;
        _settings = plan.Settings;
        _autoNext = new AutoNextCoordinator(_settings.EffectiveStillWatchingAfter);
        _autoNext.RegisterManualPlay();

        string path = plan.Path, folder = plan.Folder;
        AppLog.Info($"Open {path} ({_session.CurrentIndex + 1} of {_session.Items.Count} in {folder}); " +
                    $"auto-next={_settings.AutoNext}, up-next-at-credits={_settings.UpNextAtCredits}, " +
                    $"auto-skip intro={_settings.AutoSkipIntro} credits={_settings.AutoSkipCredits} recap={_settings.AutoSkipRecap}.");
        LoadCurrent();
        StartDetection();
    }

    private void LoadCurrent()
    {
        if (_player is not { } player || _session is null)
            return;

        var file = _session.Current;
        _path = file.Path;
        _hash = null;
        _skip = null;
        StopRecapSearch();
        _autoSkippedKinds.Clear();
        _pendingResume = null;
        _pendingMark = null;
        _announced = false;
        _markedWatched = false;
        _upNext = UpNextState.None;
        _lastSaveAt = SystemClock.UptimeMillis();
        HideUpNext();
        HideMessage();
        HideSkip();
        HideToast();

        _titleText.Text = DisplayTitle.FromFileName(file.FileName);
        _detailText.Text = $"{Path.GetFileName(Path.GetDirectoryName(file.Path))} · {_session.CurrentIndex + 1} of {_session.Items.Count}";
        _previous.Alpha = _session.Previous is null ? 0.35f : 1f;
        _next.Alpha = _session.Next is null ? 0.35f : 1f;
        _positionText.Text = "0:00";
        _durationText.Text = "0:00";
        _seek.Progress = 0;

        _loading = true;
        _spinner.Visibility = ViewStates.Visible;
        int token = ++_loadToken;
        RefocusDetection();

        try
        {
            player.PlayFile(file.Path);
        }
        catch (Exception ex)
        {
            AppLog.Info($"Load failed: {file.FileName}: {ex.Message}");
            OnLoadFailed();
            return;
        }

        // Who this file is (content hash), its series, and where it was left: read off the screen's thread.
        string path = file.Path;
        string folder = Path.GetDirectoryName(path) ?? "";
        Task.Run(() =>
        {
            // Reading the file (about 10 MiB) happens outside the store's lock: the screen's thread
            // waits on that lock when it saves the position, and must never wait on a disk read.
            string? hash = AppServices.Use<string?>(db => new FilesRepository(db).TryGetKnownHash(path), null);
            if (hash is null)
            {
                string? computed = null;
                try
                {
                    computed = Core.Files.FileHasher.ComputeHash(path);
                }
                catch (Exception ex)
                {
                    AppLog.Info($"Could not read {Path.GetFileName(path)} for its fingerprint: {ex.Message}");
                }

                if (computed is not null)
                    hash = AppServices.Use<string?>(db => new FilesRepository(db).GetOrComputeHash(path, computed), null);
            }
            string? seriesId = hash is null ? null
                : AppServices.Use<string?>(db => new SeriesIdentityRepository(db).Resolve(folder, hash), null);
            ResumePosition? resume = hash is null ? null
                : AppServices.Use<ResumePosition?>(db => new ResumeRepository(db).Get(hash), null);
            AppServices.Use(db => new LibraryRepository(db).RecordRecent(path));
            var settings = AppServices.LoadSettings(seriesId);
            var seriesValues = seriesId is null ? new Dictionary<string, string>()
                : AppServices.Use(db => new SettingsRepository(db).GetSeries(seriesId), new Dictionary<string, string>());

            OnUi(() =>
            {
                if (token != _loadToken)
                    return; // another episode was opened meanwhile

                _hash = hash;
                _seriesId = seriesId ?? _seriesId;
                _settings = settings;
                _skip = null; // rebuilt with this series' marks
                _audioPreference = TrackPreference.Parse(seriesValues.GetValueOrDefault(KeyAudioTrack));
                _subtitlePreference = TrackPreference.Parse(seriesValues.GetValueOrDefault(KeySubtitleTrack));
                AppLog.Info($"Identified {Path.GetFileName(path)}: {hash ?? "no hash"}, series {seriesId ?? "none"}.");
                if (hash is not null)
                    StartRecapSearch(path, hash);
                if (_announced)
                    ApplyTrackPreferences();

                bool startedLate = !_loading && _player is { } p && p.PositionSeconds > 10;
                if (resume is not null && !startedLate
                    && resume.PositionSeconds >= ResumeMinimumSeconds
                    && resume.PositionSeconds < resume.DurationSeconds * 0.95)
                {
                    _pendingResume = resume.PositionSeconds;
                    TryApplyResume();
                }
            });
        });
    }

    private void OnFileLoaded()
    {
        _loading = false;
        _spinner.Visibility = ViewStates.Gone;
        UpdatePlayPause();
        TryApplyResume();
    }

    private void TryApplyResume()
    {
        if (_loading || _pendingResume is not { } seconds || _player is not { HasMedia: true } player)
            return;

        _pendingResume = null;
        try
        {
            player.SeekAbsolute(seconds);
        }
        catch (MpvException ex)
        {
            AppLog.Info("Resume seek failed: " + ex.Message);
            return;
        }

        AppLog.Info($"Resumed {Path.GetFileName(_path)} at {seconds:F1} s.");
        ShowToast($"Resumed at {Ui.Time(seconds)}", "Start over", () => SeekTo(0, "start over"));
    }

    // ---- the clock -------------------------------------------------------------------------

    private void StartPolling()
    {
        if (_polling || _destroyed)
            return;
        _polling = true;
        _handler.PostDelayed(Poll, PollMs);
    }

    private void Poll()
    {
        if (!_polling || _destroyed)
            return;

        try
        {
            Tick();
        }
        catch (Exception ex)
        {
            AppLog.Info("Player tick: " + ex);
        }

        _handler.PostDelayed(Poll, PollMs);
    }

    private void Tick()
    {
        UpdateTransients();
        UpdateControlsTimeout();
        TickUpNext();

        if (_player is not { } player)
            return;

        double position = player.PositionSeconds;
        double duration = player.DurationSeconds;

        if (!_dragging && duration > 0)
        {
            _positionText.Text = Ui.Time(position);
            _durationText.Text = Ui.Time(duration);
            _seek.Progress = (int)Math.Clamp(position / duration * 1000, 0, 1000);
        }

        LogState(player, position, duration);

        if (_loading || !player.HasMedia || duration <= 0)
            return;

        if (!_announced)
        {
            _announced = true;
            AppLog.Info($"Playing {Path.GetFileName(_path)}: {duration:F1} s, {player.Chapters.Count} chapters, " +
                        $"video {player.GetProperty("video-codec") ?? "none"} ({player.GetProperty("width")}x{player.GetProperty("height")}), " +
                        $"decoder {player.HardwareDecoder ?? "?"}, output {player.GetProperty("current-vo") ?? "none"}, " +
                        $"audio {player.GetProperty("current-ao") ?? "none"}.");
            ApplyTrackPreferences();
            var tracks = player.GetTracks();
            AppLog.Info($"Tracks of {Path.GetFileName(_path)}: " +
                        $"audio {DescribeTracks(tracks, MediaTrackKind.Audio)}; " +
                        $"subtitles {DescribeTracks(tracks, MediaTrackKind.Subtitle)}.");
        }

        UpdateSkips(player, position, duration);

        if (!player.IsPaused && SystemClock.UptimeMillis() - _lastSaveAt >= SaveEveryMs)
            SaveCurrentPosition();
    }

    private void LogState(MpvPlayer player, double position, double duration)
    {
        long now = SystemClock.UptimeMillis();
        if (now - _lastStateAt < 500)
            return;
        _lastStateAt = now;
        // How long the controls stay up by themselves (they stay while paused or dragging).
        long hideIn = !_controlsVisible ? 0
            : player.IsPaused || _dragging || _messageCard.Visibility == ViewStates.Visible ? 99999
            : Math.Max(0, _hideControlsAt - now);
        AppLog.State(string.Join('|',
            $"load={_loadToken}",
            $"index={_session?.CurrentIndex ?? -1}",
            $"file={Path.GetFileName(_path)}",
            $"pos={position.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}",
            $"dur={duration.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}",
            $"paused={player.IsPaused}",
            $"loading={_loading}",
            $"controls={_controlsVisible}",
            $"hidein={hideIn}",
            $"skip={(_skipButton.Visibility == ViewStates.Visible ? _skipLabel : "-")}",
            $"upnext={_upNext}:{(_upNextCard.Visibility == ViewStates.Visible ? _countdownLeft : -1)}",
            $"message={(_messageCard.Visibility == ViewStates.Visible ? _messageTitle.Text : "-")}",
            $"toast={(_toast.Visibility == ViewStates.Visible ? _toastText.Text : "-")}",
            $"watched={_markedWatched}",
            $"surface={_surface?.IsAttached ?? false}",
            $"vol={SwipeState()}",
            "taps=" + TapTargets()));
    }

    /// <summary>
    /// Where each control that can be touched now sits on the screen, "label@x,y" (its centre),
    /// so the emulator tests can press it with a real touch.
    /// </summary>
    private string TapTargets()
    {
        var targets = new List<string>();
        void Add(View view)
        {
            if (view.Visibility != ViewStates.Visible || !view.IsShown || view.Width == 0)
                return;
            int[] at = new int[2];
            view.GetLocationOnScreen(at);
            string target = $"{view.ContentDescription}@{at[0] + view.Width / 2},{at[1] + view.Height / 2}";
            if (view == _seek) // and where its track runs, so a drag can aim at a time
                target += $",{at[0] + view.PaddingLeft},{view.Width - view.PaddingLeft - view.PaddingRight}";
            targets.Add(target);
        }

        foreach (var view in new View[] { _skipButton, _upNextPlay, _upNextCancel, _toastAction, _playPause, _previous, _next, _seek })
            Add(view);
        foreach (var view in _tapExtras)
            Add(view);
        for (int i = 0; i < _messageButtons.ChildCount; i++)
            Add(_messageButtons.GetChildAt(i)!);
        return string.Join(';', targets);
    }

    // ---- skips -----------------------------------------------------------------------------

    private void UpdateSkips(MpvPlayer player, double position, double duration)
    {
        var skip = _skip ??= BuildSkipCoordinator(player, duration);

        PollCreditsOffer(skip, position, duration);

        var marker = skip.MarkerAt(position);
        if (marker is not null && !(marker.Kind == MarkerKind.Credits && _upNext == UpNextState.AtCredits))
            ShowSkip(marker.Kind == MarkerKind.Intro ? "Skip Intro" : "Skip Credits", marker.EndSeconds);
        else if (!ShowRecapSkip(position))
            HideSkip();

        if (skip.EvaluateAutoSkip(position) is { } auto)
        {
            skip.MarkAutoSkipped(auto);
            _autoSkippedKinds.Add(auto.Kind);
            string what = auto.Kind == MarkerKind.Intro ? "intro" : "credits";
            AppLog.Info($"Auto-skip {what}: {auto.StartSeconds:F1} -> {auto.EndSeconds:F1} s.");
            double back = auto.StartSeconds;
            SeekTo(auto.EndSeconds, "auto-skip " + what);
            ShowToast($"Skipped {what}", "Undo", () => SeekTo(back, "undo"));
        }
    }

    private SkipCoordinator BuildSkipCoordinator(MpvPlayer player, double duration)
    {
        var embedded = ChapterMarkerReader.WithDuration(
            ChapterMarkerReader.ReadMarkers(_hash ?? "", player.Chapters), duration);

        string? seriesId = _seriesId;
        var manual = seriesId is null ? [] : AppServices.Use(
            db => new SeriesMarkerRepository(db).GetFor(seriesId).Select(m => m.ToMarker()).ToList(), []);

        string? hash = _hash;
        var stored = hash is null ? [] : AppServices.Use(db => new MarkerRepository(db).GetFor(hash).ToList(), []);
        var fingerprints = stored.Where(m => m.Source == MarkerSource.AudioFingerprint).ToList();
        var blackTail = stored.Where(m => m.Source == MarkerSource.BlackFrameSilence).ToList();

        var markers = MarkerSet.Compose(embedded, fingerprints, manual, blackTail);
        var coordinator = new SkipCoordinator(
            markers,
            new SkipOptions(_settings.AutoSkipIntro, _settings.AutoSkipCredits, _settings.SkipIntroInFirstEpisodeOfSeason),
            IsFirstEpisodeOfSeason());

        foreach (var done in markers.Where(m => _autoSkippedKinds.Contains(m.Kind)))
            coordinator.MarkAutoSkipped(done);

        AppLog.Info($"Skip markers: {markers.Count}" +
                    string.Concat(markers.Select(m => $"; {m.Kind} {m.StartSeconds:F1}-{m.EndSeconds:F1} ({m.Source}{(m.IsTrustedForAutoSkip ? ", trusted" : "")})")) +
                    $" (auto-skip intro={_settings.AutoSkipIntro}, credits={_settings.AutoSkipCredits}).");
        return coordinator;
    }

    private bool IsFirstEpisodeOfSeason()
    {
        if (_session is null)
            return false;

        var parsed = new EpisodeParser().ParseFolder(_session.Items.Select(item => item.FileName).ToList());
        var current = parsed[_session.CurrentIndex];
        if (!current.Info.IsParsed)
            return false;

        int season = current.Info.Season ?? 1;
        for (int i = 0; i < _session.CurrentIndex; i++)
        {
            if (parsed[i].Info.IsParsed && (parsed[i].Info.Season ?? 1) == season)
                return false;
        }
        return true;
    }

    private void ShowSkip(string label, double target)
    {
        _skipTarget = target;
        if (_skipButton.Visibility == ViewStates.Visible && _skipLabel == label)
            return;
        _skipLabel = label;
        _skipButton.Text = label;
        _skipButton.ContentDescription = label;
        _skipButton.Visibility = ViewStates.Visible;
        AppLog.Info($"Skip button shown: {label}.");
    }

    private void HideSkip()
    {
        if (_skipButton.Visibility == ViewStates.Gone)
            return;
        _skipButton.Visibility = ViewStates.Gone;
        _skipTarget = null;
    }

    private void PressSkip()
    {
        if (_skipTarget is not { } target)
            return;
        AppLog.Info($"Skip pressed: {_skipLabel} -> {target:F1} s.");
        SeekTo(target, _skipLabel ?? "skip");
        HideSkip();
    }

    // ---- watched and resume ----------------------------------------------------------------

    /// <summary>At 95%, or inside trusted credits that run to the end of the file (as on Windows).</summary>
    private bool IsFinishedAt(double position, double duration)
        => position >= duration * 0.95
           || (_skip?.Markers.Any(marker =>
                   marker.Kind == MarkerKind.Credits
                   && marker.IsTrustedForAutoSkip
                   && position >= marker.StartSeconds
                   && marker.EndSeconds >= duration - 5) ?? false);

    private void SaveCurrentPosition(bool ended = false)
    {
        _lastSaveAt = SystemClock.UptimeMillis();
        if (_player is not { HasMedia: true } player || _hash is not { } hash || _loading)
            return;

        double duration = player.DurationSeconds;
        double position = ended ? duration : player.PositionSeconds;
        if (duration <= 0)
            return;

        bool finished = ended || IsFinishedAt(position, duration);
        string name = Path.GetFileName(_path) ?? "";
        if (finished && !_markedWatched)
            AppLog.Info($"Watched {name}.");
        _markedWatched |= finished;

        Task.Run(() => AppServices.Use(db =>
        {
            if (finished)
            {
                new WatchedRepository(db).MarkWatched(hash);
                new ResumeRepository(db).Clear(hash);
            }
            else
            {
                new ResumeRepository(db).Save(hash, position, duration);
            }
        }));
    }

    // ---- moving around ---------------------------------------------------------------------

    private void SeekTo(double seconds, string why)
    {
        if (_player is not { HasMedia: true } player)
            return;
        try
        {
            player.SeekAbsolute(Math.Max(0, seconds));
            AppLog.Info($"Seek ({why}) to {seconds:F1} s.");
        }
        catch (MpvException ex)
        {
            AppLog.Info("Seek failed: " + ex.Message);
        }
    }

    private void SeekBy(double seconds)
    {
        if (_player is not { HasMedia: true } player || _loading)
            return;
        try
        {
            player.SeekRelative(seconds);
            ShowSeekHint(seconds < 0 ? $"− {Math.Abs(seconds):F0} s" : $"+ {seconds:F0} s");
            AppLog.Info($"Seek by {seconds:+0;-0} s.");
        }
        catch (MpvException ex)
        {
            AppLog.Info("Seek failed: " + ex.Message);
        }
    }

    private void TogglePause()
    {
        if (_player is not { HasMedia: true } player)
            return;
        try
        {
            player.TogglePause();
            AppLog.Info(player.IsPaused ? "Play." : "Pause.");
        }
        catch (MpvException ex)
        {
            AppLog.Info("Pause failed: " + ex.Message);
        }
    }

    private void PlayNext(bool auto)
    {
        if (_session?.Next is null)
            return;

        SaveCurrentPosition(ended: _upNext == UpNextState.AtEnd);
        _session.JumpToNext();
        if (auto)
            _autoNext.RegisterAutoPlay();
        else
            _autoNext.RegisterManualPlay();
        AppLog.Info($"Next ({(auto ? "auto" : "by hand")}): {_session.Current.FileName}.");
        LoadCurrent();
    }

    private void PlayPrevious()
    {
        if (_session?.Previous is null)
            return;
        SaveCurrentPosition();
        _session.JumpToPrevious();
        _autoNext.RegisterManualPlay();
        AppLog.Info($"Previous: {_session.Current.FileName}.");
        LoadCurrent();
    }

    // ---- the end of an episode -------------------------------------------------------------

    private void PollCreditsOffer(SkipCoordinator skip, double position, double duration)
    {
        var credits = skip.Markers.FirstOrDefault(m =>
            m.Kind == MarkerKind.Credits && m.IsTrustedForAutoSkip && m.EndSeconds >= duration - 5);

        if (_upNext == UpNextState.AtCredits && credits is not null && position < credits.StartSeconds - 1)
        {
            // Sought back out of the credits: the episode is not over after all.
            HideUpNext();
            _upNext = UpNextState.None;
            AppLog.Info("Up next withdrawn: back before the credits.");
            return;
        }

        if (_upNext != UpNextState.None || credits is null || _session?.Next is null
            || !_settings.AutoNext || !_settings.UpNextAtCredits)
            return;

        if (position >= credits.StartSeconds && position < duration - 1
            && _autoNext.OnEpisodeEnded(hasNextEpisode: true) == AutoNextDecision.AutoAdvanceCountdown)
            ShowUpNext(UpNextState.AtCredits);
    }

    private void OnEndReached()
    {
        if (_session is null)
            return;

        SaveCurrentPosition(ended: true);
        AppLog.Info($"End of {_session.Current.FileName}.");

        if (_upNext == UpNextState.AtCredits)
        {
            PlayNext(auto: true); // the credits ran out before the countdown
            return;
        }

        HideSkip();
        if (_session.Next is null)
        {
            HideUpNext();
            AppLog.Info("End of folder.");
            ShowMessage("That was the last episode in this folder", "",
                ("Back to folders", BackToFolders),
                ("Watch again", () => LoadCurrent()));
            return;
        }

        if (!_settings.AutoNext)
        {
            ShowMessage("Episode finished", "Next: " + DisplayTitle.FromFileName(_session.Next.FileName),
                ("Play next", () => PlayNext(auto: false)),
                ("Back to folders", BackToFolders));
            return;
        }

        switch (_autoNext.OnEpisodeEnded(hasNextEpisode: true))
        {
            case AutoNextDecision.ShowStillWatchingPrompt:
                AppLog.Info("Still watching? asked.");
                ShowMessage("Still watching?", "Next: " + DisplayTitle.FromFileName(_session.Next.FileName),
                    ("Continue", () => { _autoNext.RegisterManualPlay(); PlayNext(auto: false); }),
                    ("Back to folders", BackToFolders));
                break;
            default:
                ShowUpNext(UpNextState.AtEnd);
                break;
        }
    }

    private void OnLoadFailed()
    {
        _loading = false;
        _spinner.Visibility = ViewStates.Gone;
        string name = _session?.Current.FileName ?? "";
        AppLog.Info($"Cannot play {name}.");

        if (_session?.Next is { } next)
            ShowMessage("This file cannot be played", name,
                ("Play next", () => PlayNext(auto: false)),
                ("Back to folders", BackToFolders));
        else
            ShowMessage("This file cannot be played", name, ("Back to folders", BackToFolders));
    }

    private void ShowUpNext(UpNextState reason)
    {
        if (_session?.Next is not { } next)
            return;

        _upNext = reason;
        _countdownLeft = Math.Max(1, _settings.UpNextCountdownSeconds);
        _nextTickAt = SystemClock.UptimeMillis() + 1000;
        _upNextName.Text = DisplayTitle.FromFileName(next.FileName);
        _upNextCancel.Text = reason == UpNextState.AtCredits ? "Watch credits" : "Cancel";
        _upNextCancel.ContentDescription = _upNextCancel.Text;
        _upNextCountdown.Text = $"UP NEXT IN {_countdownLeft}";
        _upNextCard.Visibility = ViewStates.Visible;
        HideSkip();
        AppLog.Info($"Up next shown ({(reason == UpNextState.AtCredits ? "credits" : "end")}): {next.FileName} in {_countdownLeft} s.");
    }

    private void TickUpNext()
    {
        if (_upNextCard.Visibility != ViewStates.Visible || SystemClock.UptimeMillis() < _nextTickAt)
            return;
        _nextTickAt += 1000;

        // During the credits the count waits while the video is paused.
        if (_upNext == UpNextState.AtCredits && _player is { IsPaused: true })
            return;

        _countdownLeft--;
        _upNextCountdown.Text = $"UP NEXT IN {Math.Max(0, _countdownLeft)}";
        if (_countdownLeft <= 0)
        {
            HideUpNext();
            PlayNext(auto: true);
        }
    }

    private void CancelUpNext()
    {
        var reason = _upNext;
        HideUpNext();
        _upNext = UpNextState.Cancelled;
        AppLog.Info(reason == UpNextState.AtCredits ? "Up next: watching the credits." : "Up next cancelled.");

        if (reason == UpNextState.AtEnd && _session?.Next is { } next)
            ShowMessage("Episode finished", "Next: " + DisplayTitle.FromFileName(next.FileName),
                ("Play next", () => PlayNext(auto: false)),
                ("Back to folders", BackToFolders));
    }

    private void HideUpNext() => _upNextCard.Visibility = ViewStates.Gone;

    /// <summary>
    /// Shows OffPlay's own list of this episode's folder, also when the video was opened from
    /// another app (a file manager, the gallery): just closing the player would go back there.
    /// </summary>
    private void BackToFolders()
    {
        var folder = Path.GetDirectoryName(_session?.Current.Path ?? _path ?? "");
        var intent = new Android.Content.Intent(this, typeof(MainActivity))
            .PutExtra(MainActivity.FolderExtra, folder)
            .AddFlags(Android.Content.ActivityFlags.ClearTop | Android.Content.ActivityFlags.SingleTop);
        AppLog.Info($"Back to folders: {folder}.");
        StartActivity(intent);
        Finish();
    }

    // ---- settings and hand marks -----------------------------------------------------------

    private void ShowSettings()
    {
        var global = AppServices.LoadSettings(null);
        string[] items =
        [
            "Play the next episode automatically",
            "Show Up next when the credits start",
            "Skip intros automatically",
            "Skip credits automatically",
            "Skip recaps automatically",
            "Skip the intro in a season's first episode too",
            "Ask \"Still watching?\" after 3 episodes",
            "Decode video in hardware (faster, saves battery)",
        ];
        bool hardware = AppServices.HardwareDecoding;
        bool[] on =
        [
            global.AutoNext, global.UpNextAtCredits, global.AutoSkipIntro,
            global.AutoSkipCredits, global.AutoSkipRecap, global.SkipIntroInFirstEpisodeOfSeason,
            global.StillWatchingPrompt, hardware,
        ];

        new AlertDialog.Builder(this, Android.Resource.Style.ThemeMaterialDialogAlert)
            .SetTitle("Playback")!
            .SetMultiChoiceItems(items, on, (_, e) => on[e.Which] = e.IsChecked)!
            .SetPositiveButton("Done", (_, _) =>
            {
                var changed = global with
                {
                    AutoNext = on[0],
                    UpNextAtCredits = on[1],
                    AutoSkipIntro = on[2],
                    AutoSkipCredits = on[3],
                    AutoSkipRecap = on[4],
                    SkipIntroInFirstEpisodeOfSeason = on[5],
                    StillWatchingPrompt = on[6],
                };
                AppServices.SaveGlobalSettings(changed);
                if (on[7] != hardware)
                {
                    AppServices.HardwareDecoding = on[7];
                    try
                    {
                        _player?.SetProperty("hwdec", AndroidEngine.HardwareDecoder(on[7]));
                    }
                    catch (Exception ex)
                    {
                        AppLog.Info("Decoder not switched: " + ex.Message);
                    }
                    AppLog.Info($"Hardware decoding: {(on[7] ? "on" : "off")}.");
                }
                _settings = AppServices.LoadSettings(_seriesId);
                _autoNext = new AutoNextCoordinator(_settings.EffectiveStillWatchingAfter);
                _skip = null;
                AppLog.Info($"Settings: auto-next={changed.AutoNext}, up-next-at-credits={changed.UpNextAtCredits}, " +
                            $"auto-skip intro={changed.AutoSkipIntro} credits={changed.AutoSkipCredits} recap={changed.AutoSkipRecap}, " +
                            $"first-episode={changed.SkipIntroInFirstEpisodeOfSeason}, still-watching={changed.StillWatchingPrompt}.");
                HideSystemBars();
            })!
            .SetNeutralButton("Mark intro or credits", (_, _) => ShowMarks())!
            .SetNegativeButton("Audio and subtitles", (_, _) => ShowTracks())!
            .SetOnDismissListener(new DismissListener(HideSystemBars))!
            .Show();
    }

    // The viewer's audio and subtitle choice, kept per series under the Windows player's keys.
    private const string KeyAudioTrack = "audio_track";
    private const string KeySubtitleTrack = "subtitle_track";
    private TrackPreference? _audioPreference;
    private TrackPreference? _subtitlePreference;

    /// <summary>Each new file starts with the engine's default tracks; put the viewer's choice back.</summary>
    private void ApplyTrackPreferences()
    {
        if (_player is not { HasMedia: true } player || (_audioPreference is null && _subtitlePreference is null))
            return;

        try
        {
            var tracks = player.GetTracks();
            if (_audioPreference?.Resolve(tracks, MediaTrackKind.Audio) is { Selected: false } audio)
            {
                player.SetAudioTrack(audio.Id);
                AppLog.Info($"Audio track (this series' choice): {audio.Label}.");
            }

            if (_subtitlePreference is { Off: true })
            {
                if (tracks.Any(t => t.Kind == MediaTrackKind.Subtitle && t.Selected))
                {
                    player.SetSubtitleTrack(null);
                    AppLog.Info("Subtitles off (this series' choice).");
                }
            }
            else if (_subtitlePreference?.Resolve(tracks, MediaTrackKind.Subtitle) is { Selected: false } subtitle)
            {
                player.SetSubtitleTrack(subtitle.Id);
                AppLog.Info($"Subtitles (this series' choice): {subtitle.Label}.");
            }
        }
        catch (Exception ex)
        {
            AppLog.Info("Track choice not applied: " + ex.Message);
        }
    }

    private void SaveSeriesValue(string key, string value)
    {
        if (_seriesId is not { } seriesId)
            return;
        string? name = Path.GetFileName(Path.GetDirectoryName(_path ?? ""));
        AppServices.Use(db => new SettingsRepository(db).SetSeriesValue(seriesId, name, key, value));
    }

    private static string DescribeTracks(IReadOnlyList<MediaTrack> tracks, MediaTrackKind kind)
    {
        var list = tracks.Where(t => t.Kind == kind).ToList();
        if (list.Count == 0)
            return "none";
        var selected = list.FirstOrDefault(t => t.Selected);
        return $"{list.Count} ({(selected is null ? "none on" : selected.Label + " on")})";
    }

    /// <summary>The file's audio and subtitle tracks, the playing ones ticked; a tap switches.</summary>
    private void ShowTracks()
    {
        if (_player is not { } player)
            return;

        var tracks = player.GetTracks();
        var labels = new List<string>();
        var actions = new List<Action>();

        foreach (var track in tracks.Where(t => t.Kind == MediaTrackKind.Audio))
        {
            labels.Add($"{(track.Selected ? "✓ " : "")}Audio: {track.Label}");
            var chosen = track;
            actions.Add(() =>
            {
                player.SetAudioTrack(chosen.Id);
                _audioPreference = TrackPreference.From(chosen);
                SaveSeriesValue(KeyAudioTrack, _audioPreference.Serialize());
                AppLog.Info($"Audio track: {chosen.Label}.");
            });
        }

        var subtitles = tracks.Where(t => t.Kind == MediaTrackKind.Subtitle).ToList();
        if (subtitles.Count > 0)
        {
            labels.Add($"{(subtitles.Any(t => t.Selected) ? "" : "✓ ")}Subtitles: off");
            actions.Add(() =>
            {
                player.SetSubtitleTrack(null);
                _subtitlePreference = TrackPreference.Disabled;
                SaveSeriesValue(KeySubtitleTrack, _subtitlePreference.Serialize());
                AppLog.Info("Subtitles: off.");
            });
            foreach (var track in subtitles)
            {
                labels.Add($"{(track.Selected ? "✓ " : "")}Subtitles: {track.Label}");
                var chosen = track;
                actions.Add(() =>
                {
                    player.SetSubtitleTrack(chosen.Id);
                    _subtitlePreference = TrackPreference.From(chosen);
                    SaveSeriesValue(KeySubtitleTrack, _subtitlePreference.Serialize());
                    AppLog.Info($"Subtitles: {chosen.Label}.");
                });
            }
        }

        if (labels.Count == 0)
            labels.Add("This file has no other audio or subtitles");

        new AlertDialog.Builder(this, Android.Resource.Style.ThemeMaterialDialogAlert)
            .SetTitle("Audio and subtitles")!
            .SetItems(labels.ToArray(), (_, e) =>
            {
                try
                {
                    if (e.Which < actions.Count)
                        actions[e.Which]();
                }
                catch (Exception ex)
                {
                    AppLog.Info("Track not switched: " + ex.Message);
                }
            })!
            .SetOnDismissListener(new DismissListener(HideSystemBars))!
            .Show();
    }

    private void ShowMarks()
    {
        double at = _player?.PositionSeconds ?? 0;
        string time = Ui.Time(at);
        string[] items =
        [
            $"Intro starts here ({time})",
            $"Intro ends here ({time})",
            $"Credits start here ({time})",
            $"Credits end here ({time})",
            "Remove this series' intro mark",
            "Remove this series' credits mark",
        ];

        new AlertDialog.Builder(this, Android.Resource.Style.ThemeMaterialDialogAlert)
            .SetTitle("Mark for the whole series")!
            .SetItems(items, (_, e) =>
            {
                switch (e.Which)
                {
                    case 0: MarkStart(MarkerKind.Intro, at); break;
                    case 1: MarkEnd(MarkerKind.Intro, at); break;
                    case 2: MarkStart(MarkerKind.Credits, at); break;
                    case 3: MarkEnd(MarkerKind.Credits, at); break;
                    case 4: ClearMark(MarkerKind.Intro); break;
                    case 5: ClearMark(MarkerKind.Credits); break;
                }
            })!
            .SetOnDismissListener(new DismissListener(HideSystemBars))!
            .Show();
    }

    private void MarkStart(MarkerKind kind, double at)
    {
        _pendingMark = (kind, at);
        string label = kind == MarkerKind.Intro ? "Intro" : "Credits";
        ShowToast($"{label} start set at {Ui.Time(at)}. Go to its end, then choose \"{label} ends here\".", milliseconds: 6000);
        AppLog.Info($"Mark start: {label} at {at:F1} s.");
    }

    private void MarkEnd(MarkerKind kind, double end)
    {
        string label = kind == MarkerKind.Intro ? "intro" : "credits";
        if (_pendingMark is not { } pending || pending.Kind != kind)
        {
            ShowToast($"Choose \"{(kind == MarkerKind.Intro ? "Intro starts" : "Credits start")} here\" at the {label}'s beginning first.");
            return;
        }
        if (_seriesId is not { } seriesId)
        {
            ShowToast("Still reading this file. Try again in a moment.");
            return;
        }
        if (end - pending.Start < 5)
        {
            ShowToast($"That {label} is too short: at least 5 seconds.");
            return;
        }

        AppServices.Use(db => new SeriesMarkerRepository(db).Upsert(
            new SeriesMarker(seriesId, kind, MarkerSource.Manual, pending.Start, end)));
        _pendingMark = null;
        _skip = null;
        ShowToast($"The {label} is marked for this series.");
        AppLog.Info($"Manual {label} mark saved for series '{seriesId}' ({pending.Start:F1}-{end:F1} s).");
    }

    private void ClearMark(MarkerKind kind)
    {
        if (_seriesId is not { } seriesId)
            return;
        AppServices.Use(db => new SeriesMarkerRepository(db).Delete(seriesId, kind, MarkerSource.Manual));
        _skip = null;
        string label = kind == MarkerKind.Intro ? "intro" : "credits";
        ShowToast($"The {label} mark is removed.");
        AppLog.Info($"Manual {label} mark removed for series '{seriesId}'.");
    }

    private sealed class DismissListener(Action action) : Java.Lang.Object, Android.Content.IDialogInterfaceOnDismissListener
    {
        public void OnDismiss(Android.Content.IDialogInterface? dialog) => action();
    }
}
