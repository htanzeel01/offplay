using System.Diagnostics;
using System.Reflection;
using System.Text;
using Avalonia.Threading;
using OffPlay.Store;
using Velopack;

namespace OffPlay.Shell.Views;

/// <summary>
/// Build 0.9: updates, and the "OffPlay" part of the settings card — version, updates, the data
/// folder, an error report the viewer can send, and making OffPlay the default player.
/// </summary>
/// <remarks>
/// Updates come from the folder named in <c>update-source.txt</c> beside the program (written
/// by the packaging script). At start, if the switch is on and this copy was installed, the
/// player looks there once, downloads a newer release in the background, and says so. It is
/// applied the next time OffPlay starts (in <see cref="Program"/>), or at once on
/// "Restart now". Nothing is ever applied while something is playing.
/// </remarks>
public partial class MainWindow
{
    internal const string KeyCheckForUpdates = "check_for_updates";
    internal const string UpdateSourceFileName = "update-source.txt";
    private const string RunningMarkName = "running.mark";

    private string _updateStatus = "";
    private bool _updateReady;
    private UpdateManager? _updates;

    /// <summary>The version of this build, e.g. "0.9.0".</summary>
    internal static string AppVersion
    {
        get
        {
            string? informational = typeof(MainWindow).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (string.IsNullOrWhiteSpace(informational))
                return typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "?";
            int plus = informational.IndexOf('+');
            return plus > 0 ? informational[..plus] : informational;
        }
    }

    /// <summary>The release folder this copy updates from, or null.</summary>
    internal static string? UpdateSource()
    {
        try
        {
            string file = Path.Combine(AppContext.BaseDirectory, UpdateSourceFileName);
            string? line = File.Exists(file) ? File.ReadLines(file).FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) : null;
            return string.IsNullOrWhiteSpace(line) ? null : Environment.ExpandEnvironmentVariables(line.Trim());
        }
        catch
        {
            return null;
        }
    }

    private bool CheckForUpdatesEnabled
        => !_globalValues.TryGetValue(KeyCheckForUpdates, out string? value) || !bool.TryParse(value, out bool on) || on;

    /// <summary>Once, a little after start: look for an update and fetch it, if allowed.</summary>
    private void StartUpdateCheck()
    {
        string? source = UpdateSource();
        if (source is null)
        {
            _updateStatus = "This copy has no update folder, so it does not update itself.";
            return;
        }

        try
        {
            _updates = new UpdateManager(source);
        }
        catch (Exception ex)
        {
            _updateStatus = "Updates are unavailable: " + FirstLine(ex.Message);
            Diagnostics.Log("Updates: " + ex.Message);
            return;
        }

        if (!_updates.IsInstalled)
        {
            _updateStatus = "This copy was not installed (it runs from its folder), so it does not update itself.";
            _updates = null;
            return;
        }

        if (!CheckForUpdatesEnabled)
        {
            _updateStatus = "Updates are switched off.";
            return;
        }

        _ = CheckForUpdatesAsync(delaySeconds: 15, fromButton: false);
    }

    private async Task CheckForUpdatesAsync(int delaySeconds, bool fromButton)
    {
        var updates = _updates;
        if (updates is null)
            return;

        try
        {
            if (delaySeconds > 0)
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds));

            SetUpdateStatus("Looking for updates…");
            UpdateInfo? info = await Task.Run(() => updates.CheckForUpdatesAsync());
            if (info is null)
            {
                SetUpdateStatus("OffPlay is up to date (last looked " + DateTime.Now.ToString("HH:mm") + ").");
                Diagnostics.Log("Updates: none newer than " + AppVersion + ".");
                return;
            }

            string version = info.TargetFullRelease.Version.ToString();
            SetUpdateStatus("Downloading OffPlay " + version + "…");
            await Task.Run(() => updates.DownloadUpdatesAsync(info));
            _updateReady = true;
            Diagnostics.Log("Updates: " + version + " downloaded; it is applied at the next start.");
            SetUpdateStatus("OffPlay " + version + " is ready. It is installed the next time OffPlay starts, or now with Restart.");
            Dispatcher.UIThread.Post(() => PlaybackOverlay?.ShowToast(
                "OffPlay " + version + " is ready", "Restart now", RestartIntoUpdate, seconds: 12));
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Updates: " + ex.Message);
            SetUpdateStatus("Could not look for updates: " + FirstLine(ex.Message));
            if (fromButton)
                Dispatcher.UIThread.Post(() => PlaybackOverlay?.ShowToast("Could not look for updates", "OK", () => { }));
        }
    }

    private void SetUpdateStatus(string status)
    {
        _updateStatus = status;
        Dispatcher.UIThread.Post(RefreshAppSection);
    }

    private void RestartIntoUpdate()
    {
        var updates = _updates;
        if (updates?.UpdatePendingRestart is not { } pending)
            return;

        Diagnostics.Log("Updates: restarting into " + pending.Version + ".");
        FlushCurrentPosition();
        PersistVolume(); // Restart now ends the program at once: nothing else saves it
        SaveWindowPlacement();
        ClearRunningMark();
        updates.ApplyUpdatesAndRestart(pending);
    }

    // ---- the settings card's "OffPlay" section -------------------------------------------------

    private OverlayWindow.AppSectionState BuildAppSectionState()
    {
        string? source = UpdateSource();
        string version = "Version " + AppVersion + (_updates is { IsInstalled: true } ? ", installed" : "");
        return new OverlayWindow.AppSectionState(
            Version: version,
            CheckForUpdates: CheckForUpdatesEnabled,
            CanUpdate: _updates is not null,
            UpdateStatus: _updateStatus + (source is null ? "" : "\nUpdates come from " + source),
            UpdateAction: _updateReady ? "Restart now" : "Look now",
            DataFolder: AppPaths.DataDirectory,
            CanMakeDefault: OperatingSystem.IsWindows());
    }

    private OverlayWindow.AppSectionCallbacks AppSectionCallbacks() => new(
        SetCheckForUpdates: on =>
        {
            _globalValues[KeyCheckForUpdates] = on.ToString();
            if (_database is not null)
                new SettingsRepository(_database).SetGlobalValue(KeyCheckForUpdates, on.ToString());
            if (_updates is not null && !_updateReady)
                SetUpdateStatus(on ? "Updates are looked for when OffPlay starts." : "Updates are switched off.");
        },
        UpdateNow: () =>
        {
            if (_updateReady)
                RestartIntoUpdate();
            else
                _ = CheckForUpdatesAsync(0, fromButton: true);
        },
        OpenDataFolder: () => OpenFolder(AppPaths.DataDirectory),
        SaveErrorReport: SaveErrorReport,
        MakeDefaultPlayer: () =>
        {
            if (OperatingSystem.IsWindows())
                Installation.OpenDefaultAppsSettings();
        });

    private void RefreshAppSection()
    {
        if (PlaybackOverlay?.IsSettingsOpen == true)
            PlaybackOverlay.ShowAppSection(BuildAppSectionState(), AppSectionCallbacks());
    }

    private static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = false });
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Open folder: " + ex.Message);
        }
    }

    // ---- error report and a crash at the last run -----------------------------------------------

    /// <summary>
    /// A text file the viewer can attach to a message: the version, Windows, the data folder,
    /// the errors of the log and its last lines. It names files the player opened (their paths
    /// are in the log); it holds nothing else of the viewer's.
    /// </summary>
    private void SaveErrorReport()
    {
        try
        {
            string folder = Path.Combine(AppPaths.DataDirectory, "reports");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "offplay-report-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss") + ".txt");

            string[] log = File.Exists(Diagnostics.LogPath) ? File.ReadAllLines(Diagnostics.LogPath) : [];
            var errors = log.Where(IsErrorLine).TakeLast(60).ToList();

            var text = new StringBuilder()
                .AppendLine("OffPlay error report, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"))
                .AppendLine("Version: " + AppVersion + (_updates is { IsInstalled: true } ? " (installed)" : " (not installed)"))
                .AppendLine("Windows: " + Environment.OSVersion.VersionString + (Environment.Is64BitOperatingSystem ? ", 64-bit" : ""))
                .AppendLine("Data folder: " + AppPaths.DataDirectory)
                .AppendLine("Store: " + (_database is null ? "could not be opened" : "open"))
                .AppendLine()
                .AppendLine("--- errors in the log (" + errors.Count + ")")
                .AppendJoin(Environment.NewLine, errors).AppendLine()
                .AppendLine()
                .AppendLine("--- the last 300 lines of the log")
                .AppendJoin(Environment.NewLine, log.TakeLast(300)).AppendLine();
            File.WriteAllText(path, text.ToString());

            Diagnostics.Log("Error report: " + path);
            PlaybackOverlay?.ShowToast("Error report saved", "Show", () => RevealInExplorer(path), seconds: 8);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Error report failed: " + ex.Message);
            PlaybackOverlay?.ShowToast("Could not save an error report", "OK", () => { });
        }
    }

    private static bool IsErrorLine(string line)
        => line.Contains("error", StringComparison.OrdinalIgnoreCase)
           || line.Contains("failed", StringComparison.OrdinalIgnoreCase)
           || line.Contains("exception", StringComparison.OrdinalIgnoreCase);

    private static string RunningMarkPath => Path.Combine(AppPaths.DataDirectory, RunningMarkName);

    /// <summary>
    /// A file that exists only while the player runs. Found at start, it means the last run
    /// ended without closing (a crash, or Windows shutting it down): the viewer is offered a
    /// report.
    /// </summary>
    private void NoteStartAndOfferReportAfterCrash()
    {
        bool crashed = File.Exists(RunningMarkPath);
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            File.WriteAllText(RunningMarkPath, Environment.ProcessId.ToString());
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Running mark: " + ex.Message);
        }

        if (!crashed)
            return;

        Diagnostics.Log("The last run did not close normally.");
        DispatcherTimer.RunOnce(
            () => PlaybackOverlay?.ShowToast("OffPlay closed unexpectedly last time", "Save a report", SaveErrorReport, seconds: 15),
            TimeSpan.FromSeconds(2));
    }

    private static void ClearRunningMark()
    {
        try
        {
            File.Delete(RunningMarkPath);
        }
        catch
        {
            // the next start offers a report it did not need to; harmless
        }
    }
}
