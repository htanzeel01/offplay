using Avalonia.Interactivity;

namespace OffPlay.Shell.Views;

/// <summary>The settings card's last part, "OffPlay": version, updates, data folder, error report, default player.</summary>
public partial class OverlayWindow
{
    /// <summary>What the section shows.</summary>
    /// <param name="Version">"Version 0.9.0, installed".</param>
    /// <param name="CheckForUpdates">The switch "Look for updates when OffPlay starts".</param>
    /// <param name="CanUpdate">This copy was installed and has an update folder.</param>
    /// <param name="UpdateStatus">What the last look found, and where updates come from.</param>
    /// <param name="UpdateAction">"Look now", or "Restart now" when an update is ready.</param>
    /// <param name="DataFolder">Where the store and log are.</param>
    /// <param name="CanMakeDefault">Windows' Default apps page can be opened.</param>
    public sealed record AppSectionState(
        string Version,
        bool CheckForUpdates,
        bool CanUpdate,
        string UpdateStatus,
        string UpdateAction,
        string DataFolder,
        bool CanMakeDefault);

    public sealed record AppSectionCallbacks(
        Action<bool> SetCheckForUpdates,
        Action UpdateNow,
        Action OpenDataFolder,
        Action SaveErrorReport,
        Action MakeDefaultPlayer);

    private AppSectionCallbacks? _appCallbacks;

    public void ShowAppSection(AppSectionState state, AppSectionCallbacks callbacks)
    {
        _appCallbacks = null; // nothing is written while the values load

        AppVersionText.Text = state.Version;
        CheckUpdatesToggle.IsChecked = state.CheckForUpdates;
        CheckUpdatesToggle.IsEnabled = state.CanUpdate;
        CheckUpdatesLabel.Opacity = state.CanUpdate ? 1 : 0.5;
        UpdateStatusText.Text = state.UpdateStatus;
        UpdateNowButton.Content = state.UpdateAction;
        UpdateNowButton.IsVisible = state.CanUpdate;
        DataFolderText.Text = state.DataFolder;
        DefaultPlayerButton.IsVisible = state.CanMakeDefault;

        _appCallbacks = callbacks;
    }

    private void OnCheckUpdatesChanged(object? sender, RoutedEventArgs e)
        => _appCallbacks?.SetCheckForUpdates(CheckUpdatesToggle.IsChecked == true);

    private void OnUpdateNowClicked(object? sender, RoutedEventArgs e)
        => _appCallbacks?.UpdateNow();

    private void OnDataFolderClicked(object? sender, RoutedEventArgs e)
        => _appCallbacks?.OpenDataFolder();

    private void OnErrorReportClicked(object? sender, RoutedEventArgs e)
        => _appCallbacks?.SaveErrorReport();

    private void OnDefaultPlayerClicked(object? sender, RoutedEventArgs e)
        => _appCallbacks?.MakeDefaultPlayer();
}
