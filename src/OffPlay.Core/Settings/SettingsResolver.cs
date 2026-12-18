namespace OffPlay.Core.Settings;

/// <summary>
/// Toggles that live only for the current playback session.
/// Per the plan's matrix, sessions may override AutoSkipIntro,
/// AutoSkipCredits and AutoNext — nothing else.
/// </summary>
public sealed class SessionOverrides
{
    public bool? AutoSkipIntro { get; set; }

    public bool? AutoSkipCredits { get; set; }

    public bool? AutoSkipRecap { get; set; }

    public bool? AutoNext { get; set; }
}

/// <summary>
/// Resolves settings at three levels, most specific wins
/// (plan): session toggle → series/folder override → global default.
/// </summary>
public sealed class SettingsResolver
{
    private readonly PlayerSettings _global;

    public SettingsResolver(PlayerSettings? globalDefaults = null)
    {
        _global = globalDefaults ?? new PlayerSettings();
    }

    public PlayerSettings GlobalDefaults => _global;

    /// <param name="series">Per-series override; series may set everything except <c>StillWatchingAfterNAutoPlays</c>.</param>
    /// <param name="session">Session toggles; only the three session-settable fields apply.</param>
    public PlayerSettings Resolve(PlayerSettings? series, SessionOverrides? session)
    {
        var result = _global;

        if (series is not null)
        {
            result = result with
            {
                AutoSkipIntro = series.AutoSkipIntro,
                AutoSkipCredits = series.AutoSkipCredits,
                AutoSkipRecap = series.AutoSkipRecap,
                AutoNext = series.AutoNext,
                UpNextCountdownSeconds = series.UpNextCountdownSeconds,
                SkipIntroInFirstEpisodeOfSeason = series.SkipIntroInFirstEpisodeOfSeason,
                ContinueIntoNextSeasonFolder = series.ContinueIntoNextSeasonFolder,
                UpNextAtCredits = series.UpNextAtCredits,
                // StillWatchingPrompt and StillWatchingAfterNAutoPlays intentionally NOT series-overridable (plan matrix).
            };
        }

        if (session is not null)
        {
            result = result with
            {
                AutoSkipIntro = session.AutoSkipIntro ?? result.AutoSkipIntro,
                AutoSkipCredits = session.AutoSkipCredits ?? result.AutoSkipCredits,
                AutoSkipRecap = session.AutoSkipRecap ?? result.AutoSkipRecap,
                AutoNext = session.AutoNext ?? result.AutoNext,
            };
        }

        return result;
    }
}
