using Avalonia;
using System;
using System.Runtime.Versioning;
using Velopack;

namespace OffPlay.Shell;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    [SupportedOSPlatform("windows")] // libmpv is embedded in a Win32 window
    public static int Main(string[] args)
    {
        // The one-file build has no separate worker program: it starts itself in this mode for
        // the background analysis, and does nothing else in that process.
        if (args.Length >= 1 && args[0] == WorkerMode.Argument)
            return OffPlay.Worker.SessionCommand.RunAsync(args[1..]).GetAwaiter().GetResult();

        // First of all: the installer runs this program with its own arguments at install,
        // update and uninstall, and expects it to do its part and end.
        VelopackApp.Build()
            .SetAutoApplyOnStartup(false) // applied in ApplyDownloadedUpdate, by the first player only
            .OnAfterInstallFastCallback(_ => Installation.Register())
            .OnAfterUpdateFastCallback(_ => Installation.Register())
            .OnBeforeUninstallFastCallback(_ =>
            {
                Installation.Unregister();
                Installation.AskAndRemoveData();
            })
            .Run();

        if (SingleInstance.HandOver(args))
            return 0;

        ApplyDownloadedUpdate(args);

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>
    /// An update fetched in an earlier session is put in place now, before any window opens,
    /// and the new version starts with the same arguments. Only the first player does this:
    /// a second start that hands its file over never touches the program files.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static void ApplyDownloadedUpdate(string[] args)
    {
        try
        {
            if (Views.MainWindow.UpdateSource() is not { } source)
                return;

            var updates = new UpdateManager(source);
            if (updates.IsInstalled && updates.UpdatePendingRestart is { } pending)
            {
                Diagnostics.Log("Updates: applying " + pending.Version + " before start.");
                updates.ApplyUpdatesAndRestart(pending, args);
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Updates: could not apply the downloaded update: " + ex.Message);
        }
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
