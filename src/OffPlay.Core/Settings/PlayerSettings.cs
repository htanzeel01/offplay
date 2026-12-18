namespace OffPlay.Core.Settings;

/// <summary>
/// Resolved player settings. Defaults follow the plan's settings table exactly:
/// auto-skip ships off so first-time users see the feature before trusting it.
/// </summary>
public sealed record PlayerSettings
{
    public bool AutoSkipIntro { get; init; }

    public bool AutoSkipCredits { get; init; }

    /// <summary>Skip a found recap by itself (with Undo). Off by default, as the other auto-skips.</summary>
    public bool AutoSkipRecap { get; init; }

    public bool AutoNext { get; init; } = true;

    public int UpNextCountdownSeconds { get; init; } = 10;

    /// <summary>
    /// Whether the "Still watching?" prompt is used at all. Off by default: the owner's
    /// requirement (Dec 6, 2026) is that a folder plays to its end unless the viewer stops it.
    /// </summary>
    public bool StillWatchingPrompt { get; init; }

    /// <summary>When the prompt is on: ask after this many consecutive auto-plays (sleeping-viewer guardrail).</summary>
    public int StillWatchingAfterNAutoPlays { get; init; } = 3;

    /// <summary>The value the auto-next flow works with: 0 means "never ask".</summary>
    public int EffectiveStillWatchingAfter => StillWatchingPrompt ? Math.Max(0, StillWatchingAfterNAutoPlays) : 0;

    public bool SkipIntroInFirstEpisodeOfSeason { get; init; }

    /// <summary>Off by default — the plan protects this as an explicit opt-in.</summary>
    public bool ContinueIntoNextSeasonFolder { get; init; }

    /// <summary>
    /// Up next appears when the credits start, counting down while they play, instead of after
    /// the last frame. Only for credits that are trusted and run to the end of the file.
    /// </summary>
    public bool UpNextAtCredits { get; init; } = true;
}
