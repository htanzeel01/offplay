using OffPlay.Core.Settings;

namespace OffPlay.Store;

/// <summary>Key/value settings storage — global defaults plus per-series/folder overrides (plan: settings model).</summary>
public sealed class SettingsRepository
{
    private readonly MediaDatabase _db;

    public SettingsRepository(MediaDatabase db) => _db = db;

    public IReadOnlyDictionary<string, string> GetGlobal()
        => _db.Query(
            "SELECT key, value FROM global_settings",
            row => (Key: row.GetString(0), Value: row.GetString(1)))
            .ToDictionary(row => row.Key, row => row.Value);

    public void SetGlobalValue(string key, string value)
        => _db.Execute(
            """
            INSERT INTO global_settings (key, value) VALUES (@key, @value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value
            """,
            ("@key", key),
            ("@value", value));

    public IReadOnlyDictionary<string, string> GetSeries(string seriesId)
        => _db.Query(
            "SELECT key, value FROM series_settings WHERE series_id = @id",
            row => (Key: row.GetString(0), Value: row.GetString(1)),
            ("@id", seriesId))
            .ToDictionary(row => row.Key, row => row.Value);

    /// <summary>Sets one override for a series, creating the series row when needed (name optional).</summary>
    public void SetSeriesValue(string seriesId, string? name, string key, string value)
    {
        _db.Execute(
            """
            INSERT INTO series (series_id, name) VALUES (@id, @name)
            ON CONFLICT(series_id) DO UPDATE SET name = COALESCE(excluded.name, series.name)
            """,
            ("@id", seriesId),
            ("@name", name));

        _db.Execute(
            """
            INSERT INTO series_settings (series_id, key, value) VALUES (@id, @key, @value)
            ON CONFLICT(series_id, key) DO UPDATE SET value = excluded.value
            """,
            ("@id", seriesId),
            ("@key", key),
            ("@value", value));
    }

    /// <summary>Removes one override, so the series follows the global value for that key again.</summary>
    public void DeleteSeriesValue(string seriesId, string key)
        => _db.Execute(
            "DELETE FROM series_settings WHERE series_id = @id AND key = @key",
            ("@id", seriesId),
            ("@key", key));
}

/// <summary>Stable identifiers for persisted settings (+ conversion between rows and <see cref="PlayerSettings"/>).</summary>
public static class PlayerSettingsCodec
{
    public const string KeyAutoSkipIntro = "auto_skip_intro";
    public const string KeyAutoSkipCredits = "auto_skip_credits";
    public const string KeyAutoSkipRecap = "auto_skip_recap";
    public const string KeyAutoNext = "auto_next";
    public const string KeyUpNextCountdownSeconds = "up_next_countdown_seconds";
    public const string KeyStillWatchingPrompt = "still_watching_enabled";
    public const string KeyStillWatchingAfterNAutoPlays = "still_watching_after_n";
    public const string KeySkipIntroInFirstEpisodeOfSeason = "skip_intro_first_episode_of_season";
    public const string KeyContinueIntoNextSeasonFolder = "continue_into_next_season_folder";
    public const string KeyUpNextAtCredits = "up_next_at_credits";

    /// <summary>The settings a series may have its own value for (plan matrix, plus Up next at the credits).</summary>
    public static IReadOnlySet<string> SeriesKeys { get; } = new HashSet<string>
    {
        KeyAutoSkipIntro,
        KeyAutoSkipCredits,
        KeyAutoSkipRecap,
        KeyAutoNext,
        KeyUpNextCountdownSeconds,
        KeySkipIntroInFirstEpisodeOfSeason,
        KeyContinueIntoNextSeasonFolder,
        KeyUpNextAtCredits,
    };

    /// <summary>Applies stored rows on top of a baseline (global defaults or the resolved series baseline).</summary>
    public static PlayerSettings ToOverlay(IReadOnlyDictionary<string, string> values, PlayerSettings baseline)
    {
        var result = baseline;

        if (TryGetBool(KeyAutoSkipIntro, out var b1)) result = result with { AutoSkipIntro = b1 };
        if (TryGetBool(KeyAutoSkipCredits, out var b2)) result = result with { AutoSkipCredits = b2 };
        if (TryGetBool(KeyAutoSkipRecap, out var b8)) result = result with { AutoSkipRecap = b8 };
        if (TryGetBool(KeyAutoNext, out var b3)) result = result with { AutoNext = b3 };
        if (TryGetInt(KeyUpNextCountdownSeconds, out var i1)) result = result with { UpNextCountdownSeconds = i1 };
        if (TryGetBool(KeyStillWatchingPrompt, out var b6)) result = result with { StillWatchingPrompt = b6 };
        if (TryGetInt(KeyStillWatchingAfterNAutoPlays, out var i2)) result = result with { StillWatchingAfterNAutoPlays = i2 };
        if (TryGetBool(KeySkipIntroInFirstEpisodeOfSeason, out var b4)) result = result with { SkipIntroInFirstEpisodeOfSeason = b4 };
        if (TryGetBool(KeyContinueIntoNextSeasonFolder, out var b5)) result = result with { ContinueIntoNextSeasonFolder = b5 };
        if (TryGetBool(KeyUpNextAtCredits, out var b7)) result = result with { UpNextAtCredits = b7 };

        return result;

        bool TryGetBool(string key, out bool value)
        {
            value = default;
            return values.TryGetValue(key, out var raw) && bool.TryParse(raw, out value);
        }

        bool TryGetInt(string key, out int value)
        {
            value = default;
            return values.TryGetValue(key, out var raw) && int.TryParse(raw, out value);
        }
    }

    /// <summary>All eight keys — for persisting the global defaults.</summary>
    public static IReadOnlyDictionary<string, string> FromGlobal(PlayerSettings settings)
        => new Dictionary<string, string>
        {
            [KeyAutoSkipIntro] = settings.AutoSkipIntro.ToString(),
            [KeyAutoSkipCredits] = settings.AutoSkipCredits.ToString(),
            [KeyAutoSkipRecap] = settings.AutoSkipRecap.ToString(),
            [KeyAutoNext] = settings.AutoNext.ToString(),
            [KeyUpNextCountdownSeconds] = settings.UpNextCountdownSeconds.ToString(),
            [KeyStillWatchingPrompt] = settings.StillWatchingPrompt.ToString(),
            [KeyStillWatchingAfterNAutoPlays] = settings.StillWatchingAfterNAutoPlays.ToString(),
            [KeySkipIntroInFirstEpisodeOfSeason] = settings.SkipIntroInFirstEpisodeOfSeason.ToString(),
            [KeyContinueIntoNextSeasonFolder] = settings.ContinueIntoNextSeasonFolder.ToString(),
            [KeyUpNextAtCredits] = settings.UpNextAtCredits.ToString(),
        };

    /// <summary>The series-settable keys — per the plan matrix, the "Still watching?" switch and its count are global-only.</summary>
    public static IReadOnlyDictionary<string, string> FromSeriesOverlay(PlayerSettings settings)
        => new Dictionary<string, string>
        {
            [KeyAutoSkipIntro] = settings.AutoSkipIntro.ToString(),
            [KeyAutoSkipCredits] = settings.AutoSkipCredits.ToString(),
            [KeyAutoSkipRecap] = settings.AutoSkipRecap.ToString(),
            [KeyAutoNext] = settings.AutoNext.ToString(),
            [KeyUpNextCountdownSeconds] = settings.UpNextCountdownSeconds.ToString(),
            [KeySkipIntroInFirstEpisodeOfSeason] = settings.SkipIntroInFirstEpisodeOfSeason.ToString(),
            [KeyContinueIntoNextSeasonFolder] = settings.ContinueIntoNextSeasonFolder.ToString(),
            [KeyUpNextAtCredits] = settings.UpNextAtCredits.ToString(),
        };
}
