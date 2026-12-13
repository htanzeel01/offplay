using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using OffPlay.Shell.ViewModels;
using OffPlay.Shell.Views;

namespace OffPlay.Shell;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // A player must not vanish mid-episode because one command failed. An error that
        // reaches the top of the UI thread is written to offplay.log and the window stays up;
        // anything on another thread is at least recorded before the process ends.
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Diagnostics.Log("Unhandled error (window kept open): " + e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Diagnostics.Log("Fatal error: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Diagnostics.Log("Background error: " + e.Exception.GetBaseException());
            e.SetObserved();
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow
            {
                DataContext = new MainViewModel(),
            };

            // `OffPlay.exe path\to\video.mkv` starts playing at once; `OffPlay.exe path\to\folder`
            // adds the folder to the library.
            if (desktop.Args is { Length: > 0 }
                && (System.IO.File.Exists(desktop.Args[0]) || System.IO.Directory.Exists(desktop.Args[0])))
            {
                window.SetStartFile(desktop.Args[0]);
            }

            desktop.MainWindow = window;

            // A later start (another video double-clicked in Explorer) arrives here.
            SingleInstance.Listen(path => Dispatcher.UIThread.Post(() => window.OpenFromOutside(path)));
        }

        base.OnFrameworkInitializationCompleted();
    }
}
