using OffPlay.Core.Markers;
using OffPlay.Core.Playback;
using OffPlay.Core.Settings;
using OffPlay.Store;

namespace OffPlay.Shell.Views;

/// <summary>
/// Settings card wiring plus tier-2 manual marking — the plan's
/// "User marks intro once per series; applies to every episode in the folder".
///
/// Settings live at the plan's three levels, most specific wins: this session, this series,
/// all series. The card's "Changes apply to" choice says which level a change is written to.
/// The series is identified by <see cref="CurrentSeriesId"/>, which follows the files, not the
/// folder's path; marks persist in series_markers.
/// </summary>
public partial class MainWindow
{
    private double? _pendingMarkStart;
    private MarkerKind _pendingMarkKind;

    /// <summary>Stored values for all series (the store's global_settings, also kept when there is no store).</summary>
    private Dictionary<string, string> _globalValues = new();

    /// <summary>Stored values for the series on screen: its own settings and its track memory.</summary>
    private Dictionary<string, string> _seriesValues = new();

    /// <summary>Switches flipped "for this session": gone when another folder is opened or the player closes.</summary>
    private SessionOverrides _sessionOverrides = new();

    private SettingsScope _settingsScope = SettingsScope.AllSeries;

    /// <summary>What the player goes by right now: all series, then this series, then this session.</summary>
    private PlayerSettings ComputeSettings()
    {
        var global = PlayerSettingsCodec.ToOverlay(_globalValues, new PlayerSettings());

        var own = _seriesValues
            .Where(pair => PlayerSettingsCodec.SeriesKeys.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value);

        return new SettingsResolver(global).Resolve(
            own.Count > 0 ? PlayerSettingsCodec.ToOverlay(own, global) : null,
            _sessionOverrides);
    }

    /// <summary>Recomputes the settings after any level changed and makes the difference take effect at once.</summary>
    private void ApplySettings()
    {
        var before = _settings;
        _settings = ComputeSettings();

        if (before.EffectiveStillWatchingAfter != _settings.EffectiveStillWatchingAfter)
            _autoNext = new AutoNextCoordinator(_settings.EffectiveStillWatchingAfter); // the count restarts

        if (before.AutoNext && !_settings.AutoNext)
            PlaybackOverlay?.HideCards(); // switching it off also stops a countdown already running

        if (before.AutoSkipIntro != _settings.AutoSkipIntro
            || before.AutoSkipCredits != _settings.AutoSkipCredits
            || before.SkipIntroInFirstEpisodeOfSeason != _settings.SkipIntroInFirstEpisodeOfSeason)
        {
            RebuildSkipData(preserveAutoSkips: true); // applies to the file on screen, not just the next one
        }
    }

    /// <summary>The level the card writes to. Series and session only exist while a folder is open.</summary>
    private SettingsScope EffectiveScope()
    {
        if (_session is null)
            return SettingsScope.AllSeries;

        if (_settingsScope == SettingsScope.ThisSeries && _database is null)
            return SettingsScope.AllSeries; // nowhere to keep a series' own settings

        return _settingsScope;
    }

    private OverlayWindow.SettingsCardState BuildSettingsCardState()
        => new(
            _settings,
            EffectiveScope(),
            SeriesAvailable: _session is not null && _database is not null,
            SessionAvailable: _session is not null,
            SeriesName: _session is null ? null : Path.GetFileName(Path.GetDirectoryName(_session.Current.Path)),
            SeriesHasOwnSettings: _seriesValues.Keys.Any(PlayerSettingsCodec.SeriesKeys.Contains),
            StoreWarning: _storeWarning);

    private void OpenSettingsCard()
    {
        PlaybackOverlay?.ShowSettings(
            BuildSettingsCardState(),
            new OverlayWindow.SettingsCardCallbacks(
                SetAutoSkipIntro,
                SetAutoSkipCredits,
                SetAutoSkipRecap,
                SetAutoNext,
                SetUpNextCountdownSeconds,
                SetStillWatchingPrompt,
                SetStillWatchingAfterNAutoPlays,
                SetSkipIntroInFirstEpisodeOfSeason,
                SetContinueIntoNextSeason,
                SetUpNextAtCredits,
                MarkIntroStart,
                MarkIntroEnd,
                ClearMarksIntro,
                MarkCreditsStart,
                MarkCreditsEnd,
                ClearMarksCredits,
                SetSettingsScope,
                ResetSeriesSettings));
        PlaybackOverlay?.ShowAppSection(BuildAppSectionState(), AppSectionCallbacks());
    }

    private void SetSettingsScope(SettingsScope scope)
    {
        _settingsScope = scope;
        PlaybackOverlay?.RefreshSettings(BuildSettingsCardState());
    }

    private void SetAutoSkipIntro(bool value)
        => ChangeSetting(PlayerSettingsCodec.KeyAutoSkipIntro, value.ToString(), (session, v) => session.AutoSkipIntro = v);

    private void SetAutoSkipCredits(bool value)
        => ChangeSetting(PlayerSettingsCodec.KeyAutoSkipCredits, value.ToString(), (session, v) => session.AutoSkipCredits = v);

    private void SetAutoSkipRecap(bool value)
        => ChangeSetting(PlayerSettingsCodec.KeyAutoSkipRecap, value.ToString(), (session, v) => session.AutoSkipRecap = v);

    private void SetAutoNext(bool value)
        => ChangeSetting(PlayerSettingsCodec.KeyAutoNext, value.ToString(), (session, v) => session.AutoNext = v);

    private void SetUpNextCountdownSeconds(int seconds)
        => ChangeSetting(PlayerSettingsCodec.KeyUpNextCountdownSeconds, seconds.ToString());

    private void SetStillWatchingPrompt(bool value)
        => ChangeSetting(PlayerSettingsCodec.KeyStillWatchingPrompt, value.ToString());

    private void SetStillWatchingAfterNAutoPlays(int n)
        => ChangeSetting(PlayerSettingsCodec.KeyStillWatchingAfterNAutoPlays, n.ToString());

    private void SetSkipIntroInFirstEpisodeOfSeason(bool value)
        => ChangeSetting(PlayerSettingsCodec.KeySkipIntroInFirstEpisodeOfSeason, value.ToString());

    private void SetContinueIntoNextSeason(bool value)
        => ChangeSetting(PlayerSettingsCodec.KeyContinueIntoNextSeasonFolder, value.ToString());

    private void SetUpNextAtCredits(bool value)
        => ChangeSetting(PlayerSettingsCodec.KeyUpNextAtCredits, value.ToString());

    /// <summary>
    /// Writes one changed value to the level the card is set to. <paramref name="session"/> is given
    /// for the three switches a session may override; a change at a wider level clears that
    /// override, so what was just chosen is what happens.
    /// </summary>
    private void ChangeSetting(string key, string value, Action<SessionOverrides, bool?>? session = null)
    {
        var scope = EffectiveScope();

        if (scope == SettingsScope.ThisSession && session is not null)
        {
            session(_sessionOverrides, bool.Parse(value));
            Diagnostics.Log("Setting for this session: " + key + "=" + value);
        }
        else if (scope == SettingsScope.ThisSeries && PlayerSettingsCodec.SeriesKeys.Contains(key) && CurrentSeriesId() is not null)
        {
            session?.Invoke(_sessionOverrides, null);
            PersistSeriesValue(key, value);
            Diagnostics.Log("Setting saved for this series: " + key + "=" + value);
        }
        else
        {
            session?.Invoke(_sessionOverrides, null);
            _globalValues[key] = value;
            PersistGlobalSetting(key, value);
            RemoveSeriesOverride(key); // "all series" includes this one
        }

        ApplySettings();
        PlaybackOverlay?.RefreshSettings(BuildSettingsCardState());
    }

    private void PersistGlobalSetting(string key, string value)
    {
        try
        {
            if (_database is not null)
                new SettingsRepository(_database).SetGlobalValue(key, value);

            Diagnostics.Log("Setting saved: " + key + "=" + value);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Setting save failed: " + ex.Message);
        }
    }

    private void RemoveSeriesOverride(string key)
    {
        if (!_seriesValues.Remove(key) || _database is null || _seriesId is null)
            return;

        try
        {
            new SettingsRepository(_database).DeleteSeriesValue(_seriesId, key);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Series setting delete failed: " + ex.Message);
        }
    }

    /// <summary>The series goes back to following the general settings. Its marks and track memory stay.</summary>
    private void ResetSeriesSettings()
    {
        foreach (string key in PlayerSettingsCodec.SeriesKeys)
            RemoveSeriesOverride(key);

        Diagnostics.Log("Series settings reset to the general ones.");
        ApplySettings();
        PlaybackOverlay?.RefreshSettings(BuildSettingsCardState());
    }

    private void MarkIntroStart() => MarkStart(MarkerKind.Intro);

    private void MarkCreditsStart() => MarkStart(MarkerKind.Credits);

    private void MarkStart(MarkerKind kind)
    {
        if (Player is not { HasMedia: true } player)
            return;

        _pendingMarkKind = kind;
        _pendingMarkStart = player.PositionSeconds;

        string label = kind == MarkerKind.Intro ? "Intro" : "Credits";
        PlaybackOverlay?.ShowToast(label + " start set — seek to its end, then press End here", "OK", () => { });
    }

    private void MarkIntroEnd() => MarkEnd(MarkerKind.Intro);

    private void MarkCreditsEnd() => MarkEnd(MarkerKind.Credits);

    private void MarkEnd(MarkerKind kind)
    {
        string label = kind == MarkerKind.Intro ? "intro" : "credits";

        if (_pendingMarkStart is not { } start || _pendingMarkKind != kind)
        {
            PlaybackOverlay?.ShowToast("Press Start here at the " + label + "'s beginning first", "OK", () => { });
            return;
        }

        if (Player is not { HasMedia: true } player || _database is null || CurrentSeriesId() is not { } seriesId)
            return;

        double end = player.PositionSeconds;
        if (end - start < 5)
        {
            PlaybackOverlay?.ShowToast("That " + label + " is too short — at least 5 seconds", "OK", () => { });
            return;
        }

        try
        {
            new SeriesMarkerRepository(_database).Upsert(
                new SeriesMarker(seriesId, kind, MarkerSource.Manual, start, end));

            _pendingMarkStart = null;
            RebuildSkipData();

            PlaybackOverlay?.ShowToast(label + " saved for this series ✓", "OK", () => { });
            Diagnostics.Log($"Manual {label} mark saved for series '{seriesId}' ({start:F0}s–{end:F0}s).");
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Manual mark save failed: " + ex.Message);
        }
    }

    private void ClearMarksIntro() => ClearMarks(MarkerKind.Intro);

    private void ClearMarksCredits() => ClearMarks(MarkerKind.Credits);

    private void ClearMarks(MarkerKind kind)
    {
        if (_database is null || CurrentSeriesId() is not { } seriesId)
            return;

        try
        {
            new SeriesMarkerRepository(_database).Delete(seriesId, kind, MarkerSource.Manual);
            _pendingMarkStart = null;
            RebuildSkipData();

            string label = kind == MarkerKind.Intro ? "intro" : "credits";
            PlaybackOverlay?.ShowToast(label + " mark cleared for this series", "OK", () => { });
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Manual mark delete failed: " + ex.Message);
        }
    }
}
