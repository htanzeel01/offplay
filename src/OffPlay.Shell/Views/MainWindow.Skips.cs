using Avalonia.Threading;
using OffPlay.Core.Markers;
using OffPlay.Core.Playback;
using OffPlay.Core.Playlists;

namespace OffPlay.Shell.Views;

/// <summary>
/// Phase 2: skip intro/credits — the button appears inside known sections
/// (plan tier-1 chapter markers first); auto-skip runs for trusted markers
/// with an Undo toast, honouring the plan's guardrails.
/// </summary>
public partial class MainWindow
{
    private SkipCoordinator? _skipCoordinator;
    private DispatcherTimer? _skipPollTimer;

    /// <summary>Kinds of section auto-skipped during this playback — carried across coordinator
    /// rebuilds, so markers that arrive mid-episode (detection, the late content hash) cannot skip
    /// the same section again after the viewer pressed Undo. Kept by kind because a rebuilt
    /// marker is a new object with slightly different times.</summary>
    private readonly HashSet<MarkerKind> _autoSkippedKinds = new();

    /// <summary>The recap of the file on screen was skipped by itself once already (and perhaps undone).</summary>
    private bool _recapAutoSkipped;

    private void StartSkipServices()
    {
        _skipPollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _skipPollTimer.Tick += (_, _) => PollSkipState();
        _skipPollTimer.Start();
    }

    private void StopSkipServices()
    {
        _skipPollTimer?.Stop();
        _skipCoordinator = null;
        PlaybackOverlay?.HideSkipButton();
        PlaybackOverlay?.HideUndoToast();
    }

    /// <summary>New file playing — drop stale markers/cards; rebuild once the duration is known.
    /// <paramref name="preserveAutoSkips"/> keeps the "already auto-skipped this playback" set
    /// when detection delivers markers mid-playback, so an Undo is never undone by a rebuild.</summary>
    private void RebuildSkipData(bool preserveAutoSkips = false)
    {
        _skipCoordinator = null;

        if (preserveAutoSkips)
        {
            // Same playback: a showing Undo toast is still valid, and so, usually, is the Skip
            // button. Looking again at once keeps it from blinking off for a quarter of a second
            // (and from missing a click) each time detection or a setting changes the markers.
            PollSkipState();
            return;
        }

        PlaybackOverlay?.HideSkipButton(); // the next poll shows it again if it still applies
        _autoSkippedKinds.Clear();
        _recapAutoSkipped = false;
        if (_keepToastThroughNextFile)
            _keepToastThroughNextFile = false; // "Can't play …" outlives the switch to the next file
        else
            PlaybackOverlay?.HideUndoToast();
    }

    private bool _keepToastThroughNextFile;

    private void PollSkipState()
    {
        PollSleepTimer();

        if (Player is not { HasMedia: true } player)
        {
            PlaybackOverlay?.HideSkipButton(); // nothing is playing, so there is nothing to skip
            return;
        }

        if (_loading)
            return; // the engine still reports the previous file's position

        if (_skipCoordinator is null)
        {
            if (player.DurationSeconds <= 0)
                return; // patches the final chapter's end; chapters themselves are optional

            var embedded = ChapterMarkerReader.WithDuration(
                ChapterMarkerReader.ReadMarkers(_currentHash ?? "", player.Chapters),
                player.DurationSeconds);

            // Tier-2 manual marks outrank tier-1 chapters, which outrank tier-3 fingerprint detections.
            // Before the series is identified (the first file's hash is still being read) there are
            // no marks to show; identification rebuilds this.
            var manual = _seriesId is null ? new List<Marker>() : LoadSeriesManualMarkers(_seriesId);
            var fingerprints = _currentHash is null ? new List<Marker>() : LoadFingerprintMarkers(_currentHash);

            var markers = MarkerSet.Compose(embedded, fingerprints, manual, LoadBlackTailMarkers(_currentHash));

            _skipCoordinator = new SkipCoordinator(
                markers,
                new SkipOptions(
                    _settings.AutoSkipIntro,
                    _settings.AutoSkipCredits,
                    _settings.SkipIntroInFirstEpisodeOfSeason),
                DetermineIsFirstEpisodeOfSeason());

            Diagnostics.Log($"Skip markers: {markers.Count} (auto-skip intro={_settings.AutoSkipIntro}, credits={_settings.AutoSkipCredits}, recap={_settings.AutoSkipRecap}).");

            foreach (Marker alreadySkipped in markers.Where(m => _autoSkippedKinds.Contains(m.Kind)))
                _skipCoordinator.MarkAutoSkipped(alreadySkipped);
        }

        double position = player.PositionSeconds;
        var coordinator = _skipCoordinator;

        PollCreditsOffer(player, coordinator, position);

        // While Up next is up over the credits, its Play now is the way past them.
        var buttonMarker = coordinator.MarkerAt(position);
        if (buttonMarker is not null && !(buttonMarker.Kind == MarkerKind.Credits && _creditsOffer == CreditsOffer.Showing))
        {
            string label = buttonMarker.Kind == MarkerKind.Intro ? "Skip Intro" : "Skip Credits";
            double target = buttonMarker.EndSeconds;
            PlaybackOverlay?.ShowSkipButton(label, () => Engine(p => p.SeekAbsolute(target)));
        }
        else if (_recap is { } recap && position >= recap.Start && position < recap.End - 1)
        {
            double target = recap.End;
            if (_settings.AutoSkipRecap && !_recapAutoSkipped && position < recap.End - 3)
            {
                // Once per playing, as the intro: after Undo the recap plays.
                _recapAutoSkipped = true;
                double backTo = recap.Start;
                Engine(p => p.SeekAbsolute(target));
                PlaybackOverlay?.HideSkipButton();
                PlaybackOverlay?.ShowToast("Recap skipped", OverlayWindow.UndoLabel, () => Engine(p => p.SeekAbsolute(backTo)));
                Diagnostics.Log(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Auto-skip recap: {position:0.0} -> {target:0.0} s."));
            }
            else
            {
                PlaybackOverlay?.ShowSkipButton("Skip Recap", () => Engine(p => p.SeekAbsolute(target)));
            }
        }
        else
        {
            PlaybackOverlay?.HideSkipButton();
        }

        var autoMarker = coordinator.EvaluateAutoSkip(position);
        if (autoMarker is not null)
        {
            coordinator.MarkAutoSkipped(autoMarker);
            _autoSkippedKinds.Add(autoMarker.Kind);

            double landing = autoMarker.EndSeconds;
            double backTo = autoMarker.StartSeconds;
            string title = autoMarker.Kind == MarkerKind.Intro ? "Intro skipped" : "Credits skipped";

            Engine(p => p.SeekAbsolute(landing));
            PlaybackOverlay?.ShowToast(title, OverlayWindow.UndoLabel, () => Engine(p => p.SeekAbsolute(backTo)));
        }
    }

    /// <summary>True when the current file is the first episode of its season in this playlist.</summary>
    private bool DetermineIsFirstEpisodeOfSeason()
    {
        if (_session is null)
            return false;

        // Read the folder's names together, as the playlist's order was (the episode in "001 Title"
        // or "91 Days 04" is only clear next to its neighbours).
        var parsed = new EpisodeParser().ParseFolder(_session.Items.Select(item => item.FileName).ToList());
        var current = parsed[_session.CurrentIndex];
        if (!current.Info.IsParsed)
            return false;

        // A name without a season ("Show - 01") counts as season 1, as it does for ordering.
        int season = current.Info.Season ?? 1;

        for (int i = 0; i < _session.CurrentIndex; i++)
        {
            var earlier = parsed[i];
            if (earlier.Info.IsParsed && (earlier.Info.Season ?? 1) == season && earlier.SeriesKey == current.SeriesKey)
                return false;
        }

        return true;
    }

    private List<Marker> LoadSeriesManualMarkers(string seriesId)
    {
        if (_database is null)
            return [];

        try
        {
            return new OffPlay.Store.SeriesMarkerRepository(_database)
                .GetFor(seriesId)
                .Select(m => m.ToMarker())
                .ToList();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Series marker load failed: " + ex.Message);
            return [];
        }
    }

    /// <summary>Tier-3 markers the detection worker found for the file on screen.</summary>
    private List<Marker> LoadFingerprintMarkers(string fileHash)
    {
        if (_database is null)
            return [];

        try
        {
            return new OffPlay.Store.MarkerRepository(_database)
                .GetFor(fileHash)
                .Where(m => m.Source == OffPlay.Core.Markers.MarkerSource.AudioFingerprint)
                .ToList();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Fingerprint marker load failed: " + ex.Message);
            return [];
        }
    }

    /// <summary>Tier-4 black-frame/silence hints for the file on screen (button only).</summary>
    private List<Marker> LoadBlackTailMarkers(string? fileHash)
    {
        if (_database is null || fileHash is null)
            return [];

        try
        {
            return new OffPlay.Store.MarkerRepository(_database)
                .GetFor(fileHash)
                .Where(m => m.Source == OffPlay.Core.Markers.MarkerSource.BlackFrameSilence)
                .ToList();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Black-tail marker load failed: " + ex.Message);
            return [];
        }
    }
}
