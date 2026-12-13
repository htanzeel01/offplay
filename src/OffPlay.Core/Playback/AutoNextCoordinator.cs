namespace OffPlay.Core.Playback;

/// <summary>What the player should do when an episode ends.</summary>
public enum AutoNextDecision
{
    /// <summary>Show the Up next card with the configured countdown.</summary>
    AutoAdvanceCountdown,

    /// <summary>Countdown exhausted the streak — viewer must confirm presence (sleeping-viewer guardrail).</summary>
    ShowStillWatchingPrompt,

    /// <summary>Playlist finished: playback stops cleanly at the last file.</summary>
    StopAtEnd,
}

/// <summary>
/// Decides what happens between episodes — the plan's auto-next feature:
/// "When an episode ends, an Up next card counts down and plays the next file"
/// with the guardrail "a Still watching? prompt appears after a set number of
/// auto-plays, so a sleeping viewer does not lose their place."
/// Pure logic; the shell wires it to libmpv's END_FILE.
/// </summary>
public sealed class AutoNextCoordinator
{
    private readonly int _stillWatchingAfterN;
    private int _consecutiveAutoPlays;

    public AutoNextCoordinator(int stillWatchingAfterNAutoPlays)
        => _stillWatchingAfterN = stillWatchingAfterNAutoPlays;

    /// <summary>Auto-plays since the last user-initiated playback.</summary>
    public int ConsecutiveAutoPlays => _consecutiveAutoPlays;

    private bool StillWatchingRequired
        => _stillWatchingAfterN > 0 && _consecutiveAutoPlays >= _stillWatchingAfterN;

    public AutoNextDecision OnEpisodeEnded(bool hasNextEpisode)
    {
        if (!hasNextEpisode)
            return AutoNextDecision.StopAtEnd;

        return StillWatchingRequired
            ? AutoNextDecision.ShowStillWatchingPrompt
            : AutoNextDecision.AutoAdvanceCountdown;
    }

    /// <summary>A countdown elapsed (or the user hit Play now) and the next file started automatically.</summary>
    public void RegisterAutoPlay() => _consecutiveAutoPlays++;

    /// <summary>User action proven presence: opened a file, or confirmed the Still watching? prompt.</summary>
    public void RegisterManualPlay() => _consecutiveAutoPlays = 0;
}
