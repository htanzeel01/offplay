using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using OffPlay.Engine;

namespace OffPlay.Shell.Views;

public partial class MainWindow : Window
{
    private MpvPlayer? _player;
    private string? _pendingStartFile;

    public MainWindow()
    {
        InitializeComponent();
        RestoreWindowPlacement();

        Opened += OnWindowOpened;
        Closing += OnWindowClosing;

        // The overlay normally has the focus; when this window has it, keys work the same.
        AddHandler(KeyDownEvent, OnMainKeyDown, RoutingStrategies.Tunnel);
    }

    internal MpvPlayer? Player => _player;

    internal OverlayWindow? Overlay => PlaybackOverlay;

    /// <summary>App hands us the file passed on the command line, if any.</summary>
    public void SetStartFile(string path)
    {
        _pendingStartFile = path;
        TryPlayPending();
    }

    /// <summary>
    /// A file (or folder) handed over by a second start of the player, or an empty path when
    /// the second start had nothing to open: play it, and bring this window to the front.
    /// </summary>
    internal void OpenFromOutside(string path)
    {
        Diagnostics.Log("Opened from outside: '" + path + "'.");

        if (WindowState == WindowState.Minimized)
            WindowState = _stateBeforeMinimize;
        Activate();
        PlaybackOverlay?.Activate();

        if (string.IsNullOrWhiteSpace(path) || !(File.Exists(path) || Directory.Exists(path)))
            return;

        if (_player is null)
        {
            SetStartFile(path);
            return;
        }

        OpenPath(path);
    }

    private WindowState _stateBeforeMinimize = WindowState.Normal;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty && change.GetOldValue<WindowState>() is var old && old != WindowState.Minimized
            && change.GetNewValue<WindowState>() == WindowState.Minimized)
        {
            _stateBeforeMinimize = old;
        }
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        if (_player is not null)
            return;

        KeepInsideWorkingArea();

        var handle = TryGetPlatformHandle();
        if (handle is null)
        {
            Diagnostics.Log("Window opened but no platform handle — video embedding impossible.");
            return;
        }

        Diagnostics.Log("Taskbar identity: " + OffPlay.Shell.Interop.TaskbarIdentity.Apply(handle.Handle, "OffPlay"));

        _player = new MpvPlayer(handle.Handle);
        _player.EndReached += OnEngineEndReached;
        _player.FileLoaded += OnEngineFileLoaded;
        _player.LoadFailed += OnEngineLoadFailed;
        Diagnostics.Log("libmpv initialized, embedded in window handle " + handle.Handle);

        InitializePlaybackServices();
        ApplyRestoredWindowState();
        StartBackgroundMediaKeys(handle.Handle);
        NoteStartAndOfferReportAfterCrash();
        StartUpdateCheck();

        TryPlayPending();
    }

    /// <summary>
    /// The control bar sits on the window's bottom edge, so the window must never open with
    /// that edge under the taskbar or off the screen.
    /// </summary>
    private void KeepInsideWorkingArea()
    {
        if (WindowState != WindowState.Normal || (Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } screen)
            return;

        PixelRect area = screen.WorkingArea;
        double scale = screen.Scaling <= 0 ? 1.0 : screen.Scaling;
        Size frame = FrameSize ?? ClientSize;
        int width = (int)Math.Ceiling(frame.Width * scale);
        int height = (int)Math.Ceiling(frame.Height * scale);

        if (width > area.Width)
        {
            Width = Math.Max(MinWidth, Width - (width - area.Width) / scale);
            width = area.Width;
        }

        if (height > area.Height)
        {
            Height = Math.Max(MinHeight, Height - (height - area.Height) / scale);
            height = area.Height;
        }

        int x = Math.Clamp(Position.X, area.X, Math.Max(area.X, area.Right - width));
        int y = Math.Clamp(Position.Y, area.Y, Math.Max(area.Y, area.Bottom - height));
        if (x != Position.X || y != Position.Y)
            Position = new PixelPoint(x, y);
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        SaveWindowPlacement();
        StopBackgroundMediaKeys();
        ShutdownPlaybackServices();
        _player?.Dispose();
        _player = null;
        ClearRunningMark();
    }

    private void OnEngineFileLoaded(object? sender, EventArgs e)
        => Dispatcher.UIThread.Post(OnCurrentFileLoaded);

    private void OnEngineEndReached(object? sender, EventArgs e)
        => Dispatcher.UIThread.Post(OnEpisodeEnded);

    private void OnEngineLoadFailed(object? sender, EventArgs e)
        => Dispatcher.UIThread.Post(OnCurrentFileFailed);

    private void OnMainKeyDown(object? sender, KeyEventArgs e)
    {
        if (HandlePlayerKey(e.Key, e.KeyModifiers))
        {
            e.Handled = true;
            PlaybackOverlay?.NotifyActivity();
        }
    }

    private void TryPlayPending()
    {
        if (_pendingStartFile is null || _player is null)
            return;

        string file = _pendingStartFile;
        _pendingStartFile = null;

        if (Directory.Exists(file))
            AddLibraryFolder(file); // `OffPlay.exe D:\Anime` adds the folder to the library
        else
            StartManualPlayback(file);
    }
}
