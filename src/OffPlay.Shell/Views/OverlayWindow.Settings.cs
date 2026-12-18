using Avalonia.Controls;
using Avalonia.Interactivity;
using OffPlay.Core.Settings;

namespace OffPlay.Shell.Views;

/// <summary>Which level of the plan's settings model a change on the card is written to.</summary>
public enum SettingsScope
{
    /// <summary>The general settings, followed by every series without its own.</summary>
    AllSeries,

    /// <summary>The series on screen only.</summary>
    ThisSeries,

    /// <summary>Until another folder is opened or the player closes; nothing is stored.</summary>
    ThisSession,
}

/// <summary>The settings card: auto-skip/auto-next toggles, countdowns, and tier-2 manual marking controls.</summary>
public partial class OverlayWindow
{
    /// <summary>Callbacks MainWindow wires in when the card is shown.</summary>
    public sealed record SettingsCardCallbacks(
        Action<bool> SetAutoSkipIntro,
        Action<bool> SetAutoSkipCredits,
        Action<bool> SetAutoSkipRecap,
        Action<bool> SetAutoNext,
        Action<int> SetUpNextCountdownSeconds,
        Action<bool> SetStillWatchingPrompt,
        Action<int> SetStillWatchingAfterNAutoPlays,
        Action<bool> SetSkipIntroInFirstEpisodeOfSeason,
        Action<bool> SetContinueIntoNextSeason,
        Action<bool> SetUpNextAtCredits,
        Action MarkIntroStart,
        Action MarkIntroEnd,
        Action ClearIntro,
        Action MarkCreditsStart,
        Action MarkCreditsEnd,
        Action ClearCredits,
        Action<SettingsScope> SetScope,
        Action ResetSeries);

    /// <summary>Everything the card shows.</summary>
    /// <param name="Settings">The values in force (all levels resolved).</param>
    /// <param name="Scope">Where a change goes.</param>
    /// <param name="SeriesAvailable">A folder is open and there is a store to keep its settings in.</param>
    /// <param name="SessionAvailable">A folder is open.</param>
    /// <param name="SeriesName">The open folder's name.</param>
    /// <param name="SeriesHasOwnSettings">The series overrides at least one general setting.</param>
    /// <param name="StoreWarning">Set when the store could not be opened: nothing is being saved.</param>
    public sealed record SettingsCardState(
        PlayerSettings Settings,
        SettingsScope Scope,
        bool SeriesAvailable,
        bool SessionAvailable,
        string? SeriesName,
        bool SeriesHasOwnSettings,
        string? StoreWarning);

    internal Action? OpenSettingsRequested;

    private SettingsCardCallbacks? _settingsCallbacks;

    public bool IsSettingsOpen => SettingsCard.IsVisible;

    public void ShowSettings(SettingsCardState state, SettingsCardCallbacks callbacks)
    {
        CloseMenu();
        _settingsCallbacks = callbacks;
        RefreshSettings(state);
        FitSettingsCard();
        SettingsCard.IsVisible = true;
    }

    /// <summary>The card ends above the control bar, and above Skip Intro / Skip Credits while that is up, so neither covers the other.</summary>
    private void FitSettingsCard()
        => SettingsCard.Margin = new Avalonia.Thickness(14, 14, 14, SkipButtonCard.IsVisible ? 212 : 124);

    /// <summary>Puts the current values on the card. Nothing is written: the callbacks are detached while it loads.</summary>
    public void RefreshSettings(SettingsCardState state)
    {
        var callbacks = _settingsCallbacks;
        _settingsCallbacks = null;

        var settings = state.Settings;
        AutoSkipIntroToggle.IsChecked = settings.AutoSkipIntro;
        AutoSkipCreditsToggle.IsChecked = settings.AutoSkipCredits;
        AutoSkipRecapToggle.IsChecked = settings.AutoSkipRecap;
        AutoNextToggle.IsChecked = settings.AutoNext;
        SkipIntroFirstEpisodeToggle.IsChecked = settings.SkipIntroInFirstEpisodeOfSeason;
        NextSeasonToggle.IsChecked = settings.ContinueIntoNextSeasonFolder;
        UpNextAtCreditsToggle.IsChecked = settings.UpNextAtCredits;
        UpNextCountdownInput.Value = Math.Clamp(settings.UpNextCountdownSeconds, 3, 60);
        StillWatchingToggle.IsChecked = settings.StillWatchingPrompt;
        StillWatchingAfterInput.Value = Math.Clamp(settings.StillWatchingAfterNAutoPlays, 1, 50);

        ScopeAllRadio.IsChecked = state.Scope == SettingsScope.AllSeries;
        ScopeSeriesRadio.IsChecked = state.Scope == SettingsScope.ThisSeries;
        ScopeSessionRadio.IsChecked = state.Scope == SettingsScope.ThisSession;
        ScopeSeriesRadio.IsEnabled = state.SeriesAvailable;
        ScopeSessionRadio.IsEnabled = state.SessionAvailable;

        // A session may override the three switches only; "Still watching?" is one setting for all series.
        bool session = state.Scope == SettingsScope.ThisSession;
        bool general = state.Scope == SettingsScope.AllSeries;
        SkipIntroFirstEpisodeToggle.IsEnabled = !session;
        SkipIntroFirstEpisodeLabel.Opacity = session ? 0.5 : 1;
        NextSeasonToggle.IsEnabled = !session;
        NextSeasonLabel.Opacity = session ? 0.5 : 1;
        UpNextAtCreditsToggle.IsEnabled = !session;
        UpNextAtCreditsLabel.Opacity = session ? 0.5 : 1;
        UpNextCountdownInput.IsEnabled = !session;
        UpNextCountdownLabel.Opacity = session ? 0.5 : 1;
        StillWatchingToggle.IsEnabled = general;
        StillWatchingLabel.Opacity = general ? 1 : 0.5;
        UpdateStillWatchingRow();

        ScopeHintText.Text = state.Scope switch
        {
            SettingsScope.ThisSeries => "Only for " + (state.SeriesName ?? "this series") + ".",
            SettingsScope.ThisSession => "Until you open another folder or close the player. Nothing is saved.",
            _ => state.SeriesHasOwnSettings
                ? "A change here also replaces this series' own value."
                : "For every series.",
        };

        SeriesOwnSettingsRow.IsVisible = state.SeriesHasOwnSettings;
        SeriesOwnSettingsText.Text = (state.SeriesName ?? "This series") + " has its own settings";

        StoreWarningText.IsVisible = state.StoreWarning is not null;
        StoreWarningText.Text = state.StoreWarning;

        _settingsCallbacks = callbacks;
    }

    public void HideSettings()
    {
        SettingsCard.IsVisible = false;
        _settingsCallbacks = null;
    }

    private void UpdateStillWatchingRow()
    {
        bool on = StillWatchingToggle.IsChecked == true && StillWatchingToggle.IsEnabled;
        StillWatchingAfterInput.IsEnabled = on;
        StillWatchingAfterLabel.Opacity = on ? 1 : 0.5;
    }

    private void OnSettingsPillClicked(object? sender, RoutedEventArgs e)
    {
        if (SettingsCard.IsVisible)
            HideSettings();
        else
            OpenSettingsRequested?.Invoke();
    }

    private void OnCloseSettingsClicked(object? sender, RoutedEventArgs e)
        => HideSettings();

    private void OnScopeChanged(object? sender, RoutedEventArgs e)
    {
        // Each click raises this twice (one button unchecks, one checks): act on the one now checked.
        if (sender is not RadioButton { IsChecked: true } chosen)
            return;

        var scope = ReferenceEquals(chosen, ScopeSeriesRadio) ? SettingsScope.ThisSeries
            : ReferenceEquals(chosen, ScopeSessionRadio) ? SettingsScope.ThisSession
            : SettingsScope.AllSeries;

        _settingsCallbacks?.SetScope(scope);
    }

    private void OnResetSeriesClicked(object? sender, RoutedEventArgs e)
        => _settingsCallbacks?.ResetSeries();

    private void OnAutoSkipIntroChanged(object? sender, RoutedEventArgs e)
        => _settingsCallbacks?.SetAutoSkipIntro(AutoSkipIntroToggle.IsChecked == true);

    private void OnAutoSkipCreditsChanged(object? sender, RoutedEventArgs e)
        => _settingsCallbacks?.SetAutoSkipCredits(AutoSkipCreditsToggle.IsChecked == true);

    private void OnAutoSkipRecapChanged(object? sender, RoutedEventArgs e)
        => _settingsCallbacks?.SetAutoSkipRecap(AutoSkipRecapToggle.IsChecked == true);

    private void OnAutoNextChanged(object? sender, RoutedEventArgs e)
        => _settingsCallbacks?.SetAutoNext(AutoNextToggle.IsChecked == true);

    private void OnSkipIntroFirstEpisodeChanged(object? sender, RoutedEventArgs e)
        => _settingsCallbacks?.SetSkipIntroInFirstEpisodeOfSeason(SkipIntroFirstEpisodeToggle.IsChecked == true);

    private void OnNextSeasonChanged(object? sender, RoutedEventArgs e)
        => _settingsCallbacks?.SetContinueIntoNextSeason(NextSeasonToggle.IsChecked == true);

    private void OnUpNextAtCreditsChanged(object? sender, RoutedEventArgs e)
        => _settingsCallbacks?.SetUpNextAtCredits(UpNextAtCreditsToggle.IsChecked == true);

    private void OnUpNextCountdownChanged(object? sender, NumericUpDownValueChangedEventArgs e)
        => _settingsCallbacks?.SetUpNextCountdownSeconds((int)(e.NewValue ?? 10));

    private void OnStillWatchingPromptChanged(object? sender, RoutedEventArgs e)
    {
        UpdateStillWatchingRow();
        _settingsCallbacks?.SetStillWatchingPrompt(StillWatchingToggle.IsChecked == true);
    }

    private void OnStillWatchingAfterChanged(object? sender, NumericUpDownValueChangedEventArgs e)
        => _settingsCallbacks?.SetStillWatchingAfterNAutoPlays((int)(e.NewValue ?? 3));

    private void OnMarkIntroStartClicked(object? sender, RoutedEventArgs e) => _settingsCallbacks?.MarkIntroStart();

    private void OnMarkIntroEndClicked(object? sender, RoutedEventArgs e) => _settingsCallbacks?.MarkIntroEnd();

    private void OnMarkIntroClearClicked(object? sender, RoutedEventArgs e) => _settingsCallbacks?.ClearIntro();

    private void OnMarkCreditsStartClicked(object? sender, RoutedEventArgs e) => _settingsCallbacks?.MarkCreditsStart();

    private void OnMarkCreditsEndClicked(object? sender, RoutedEventArgs e) => _settingsCallbacks?.MarkCreditsEnd();

    private void OnMarkCreditsClearClicked(object? sender, RoutedEventArgs e) => _settingsCallbacks?.ClearCredits();
}
