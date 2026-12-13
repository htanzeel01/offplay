using System.Diagnostics;
using Avalonia.Threading;
using OffPlay.Core.Playback;
using OffPlay.Core.Playlists;

namespace OffPlay.Shell.Views;

/// <summary>The auto-next flow: end of episode → Up next countdown or Still watching? → next file.</summary>
public partial class MainWindow
{
    private void OnEpisodeEnded()
    {
        // Finished → watched, and no longer resumable.
        if (_currentHash is { } hash)
        {
            _watched?.MarkWatched(hash);
            _resume?.Clear(hash);
        }

        _loading = false;
        RebuildSkipData(); // nothing left to skip once the file has ended
        OfferNextEpisode();
    }

    /// <summary>Where Up next at the credits stands for the file on screen.</summary>
    private enum CreditsOffer
    {
        /// <summary>Not shown yet.</summary>
        None,

        /// <summary>The card is up and counting, the credits still playing.</summary>
        Showing,

        /// <summary>The viewer chose to watch the credits (or paused): nothing more until the file ends.</summary>
        Declined,
    }

    private CreditsOffer _creditsOffer;
    private double _creditsOfferStart;

    /// <summary>Up next (or Still watching?) for the following file, when auto-next is on and there is one.</summary>
    private void OfferNextEpisode()
    {
        // Up next has been counting since the credits began, and they were shorter than the countdown.
        if (_creditsOffer == CreditsOffer.Showing && PlaybackOverlay?.IsEndCardVisible == true)
            return;

        if (NextOffer() is not { } offer || SleepStopsHere())
            return; // the idle card offers what to do next

        switch (_autoNext.OnEpisodeEnded(hasNextEpisode: true))
        {
            case AutoNextDecision.AutoAdvanceCountdown:
                PlaybackOverlay?.ShowUpNext(
                    offer.Title,
                    _settings.UpNextCountdownSeconds,
                    onCountdownElapsed: () => offer.Play(false),
                    onPlayNow: () => offer.Play(true),
                    onCancel: CancelAutoNext);
                break;

            case AutoNextDecision.ShowStillWatchingPrompt:
                PlaybackOverlay?.ShowStillWatching(
                    offer.Title,
                    onContinue: () => offer.Play(true),
                    onStop: CancelAutoNext);
                break;
        }
    }

    /// <summary>
    /// Up next when the credits start, counting down while they play (the roadmap's M4): only for
    /// credits that are trusted and run to the end of the file, so nothing after them is lost,
    /// and not when the credits are skipped anyway or "Still watching?" is due. "Watch credits"
    /// takes the card away; the usual Up next then follows the last frame.
    /// </summary>
    private void PollCreditsOffer(OffPlay.Engine.MpvPlayer player, OffPlay.Core.Playback.SkipCoordinator coordinator, double position)
    {
        var overlay = PlaybackOverlay;
        if (overlay is null)
            return;

        if (_creditsOffer == CreditsOffer.Showing)
        {
            if (!overlay.IsEndCardVisible)
            {
                _creditsOffer = CreditsOffer.Declined; // answered on the card itself
            }
            else if (player.IsPaused)
            {
                overlay.HideCards(); // a paused viewer is not asking for the next episode
                _creditsOffer = CreditsOffer.Declined;
            }
            else if (position < _creditsOfferStart - 1)
            {
                overlay.HideCards(); // went back into the episode: offer again when the credits come round
                _creditsOffer = CreditsOffer.None;
            }

            return;
        }

        if (_creditsOffer != CreditsOffer.None
            || !_settings.UpNextAtCredits || !_settings.AutoNext || _settings.AutoSkipCredits
            || player.IsPaused || overlay.IsEndCardVisible || _sleepEpisodes == 0)
        {
            return;
        }

        double duration = player.DurationSeconds;
        var credits = coordinator.Markers.FirstOrDefault(marker =>
            marker.Kind == OffPlay.Core.Markers.MarkerKind.Credits
            && marker.IsTrustedForAutoSkip
            && position >= marker.StartSeconds
            && marker.EndSeconds >= duration - 5);

        if (credits is null || duration - position < 4)
            return;

        if (NextOffer() is not { } offer || _autoNext.OnEpisodeEnded(hasNextEpisode: true) != AutoNextDecision.AutoAdvanceCountdown)
            return;

        _creditsOffer = CreditsOffer.Showing;
        _creditsOfferStart = credits.StartSeconds;
        Diagnostics.Log("Up next at the credits.");

        overlay.ShowUpNext(
            offer.Title,
            _settings.UpNextCountdownSeconds,
            onCountdownElapsed: () => AdvanceFromCredits(offer.Play, viewerInitiated: false),
            onPlayNow: () => AdvanceFromCredits(offer.Play, viewerInitiated: true),
            onCancel: () => _creditsOffer = CreditsOffer.Declined,
            cancelLabel: "Watch credits");
    }

    /// <summary>The credits were reached: the episode is watched, though its file did not play out.</summary>
    private void AdvanceFromCredits(Action<bool> play, bool viewerInitiated)
    {
        if (_currentHash is { } hash)
        {
            _watched?.MarkWatched(hash);
            _resume?.Clear(hash);
            _currentHash = null; // nothing saves a resume point for it on the way out
        }

        play(viewerInitiated);
    }

    /// <summary>What would play next by itself, its title for the card, and how to start it. Null when nothing would.</summary>
    private (string Title, Action<bool> Play)? NextOffer()
    {
        var next = _session?.Next;

        // The folder is finished. With "After a season, go on to the next one" switched on, the
        // next season's first episode is up next (plan: "Next-season continue", an opt-in);
        // otherwise the idle card offers it as a button.
        bool intoNextSeason = _session is not null && next is null
            && _nextSeasonEpisode is not null && _settings.ContinueIntoNextSeasonFolder;
        if (intoNextSeason)
            next = _nextSeasonEpisode;

        if (!_settings.AutoNext || next is null)
            return null;

        string nextTitle = DisplayTitle.FromFileName(next.FileName);
        if (intoNextSeason)
            nextTitle = NextSeasonName() + " · " + nextTitle;

        return (nextTitle, intoNextSeason ? PlayNextSeason : PlayNextEpisode);
    }

    /// <summary>
    /// Moves on to the next file. A press by the viewer (Play now, Continue, Next) proves
    /// someone is watching and restarts the Still watching? count; a countdown that ran
    /// out on its own adds to it.
    /// </summary>
    private void PlayNextEpisode(bool viewerInitiated)
    {
        if (_session?.JumpToNext() is null)
            return;

        if (viewerInitiated)
            _autoNext.RegisterManualPlay();
        else
            _autoNext.RegisterAutoPlay();

        LoadCurrentFile();
    }

    private void CancelAutoNext()
    {
        // Viewer declined: nothing plays. The idle card offers Play again, Next episode and Open.
    }

    /// <summary>
    /// Whether the episode counts as finished at this position: in its last 5%, or inside trusted
    /// credits that run to the end of the file. Credits often start before 95% (the Saiyan Saga's
    /// at 93%), and leaving there by Next, H or closing is the usual way to leave an episode.
    /// </summary>
    private bool IsFinishedAt(double position, double duration)
        => position >= duration * 0.95
           || (_skipCoordinator?.Markers.Any(marker =>
                   marker.Kind == OffPlay.Core.Markers.MarkerKind.Credits
                   && marker.IsTrustedForAutoSkip
                   && position >= marker.StartSeconds
                   && marker.EndSeconds >= duration - 5) ?? false);

    private void SaveCurrentPosition()
    {
        if (Player is not { HasMedia: true } player || _currentHash is not { } hash)
            return;

        double position = player.PositionSeconds;
        double duration = player.DurationSeconds;
        if (duration <= 0)
            return;

        bool nearEnd = IsFinishedAt(position, duration);
        Task.Run(() =>
        {
            try
            {
                if (nearEnd)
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
                Trace.WriteLine("OffPlay: resume save failed: " + ex.Message);
            }
        });
    }
}
