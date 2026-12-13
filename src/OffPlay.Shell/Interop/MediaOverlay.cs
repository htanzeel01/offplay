using System.Runtime.InteropServices;

namespace OffPlay.Shell.Interop;

/// <summary>
/// The player's place in Windows' own media overlay (System Media Transport Controls): the card
/// with the title and play/pause, next and previous that Windows shows with the volume flyout, on
/// the lock screen and in quick settings. Being there is also what makes Windows send the
/// keyboard's and a headset's media keys to the player while another window is in front.
///
/// Written against the interfaces directly, in the order Windows' own metadata
/// (Windows.Media.winmd) lists them, so the player needs no Windows SDK package.
/// </summary>
internal sealed class MediaOverlay : IDisposable
{
    /// <summary>The numbers Windows uses for the overlay's buttons.</summary>
    public const int ButtonPlay = 0, ButtonPause = 1, ButtonStop = 2, ButtonNext = 6, ButtonPrevious = 7;

    private const int StatusClosed = 0, StatusPlaying = 3, StatusPaused = 4;
    private const int TypeVideo = 2;

    private ISystemMediaTransportControls? _controls;
    private Handler? _handler;
    private long _token;

    private string? _title;
    private string? _detail;
    private int _status = -1;
    private bool _hasNext;
    private bool _hasPrevious;
    private bool _shown;

    private MediaOverlay()
    {
    }

    /// <summary>Null when this Windows has no media overlay to join; the reason goes to <paramref name="log"/>.</summary>
    public static MediaOverlay? TryCreate(IntPtr window, Action<int> pressed, Action<string> log)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        IntPtr className = IntPtr.Zero;
        IntPtr factory = IntPtr.Zero;
        try
        {
            const string name = "Windows.Media.SystemMediaTransportControls";
            Marshal.ThrowExceptionForHR(WindowsCreateString(name, (uint)name.Length, out className));

            Guid interopId = typeof(ISystemMediaTransportControlsInterop).GUID;
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(className, ref interopId, out factory));

            var interop = (ISystemMediaTransportControlsInterop)Marshal.GetObjectForIUnknown(factory);
            Guid controlsId = typeof(ISystemMediaTransportControls).GUID;
            interop.GetForWindow(window, ref controlsId, out var controls);

            var overlay = new MediaOverlay { _controls = controls, _handler = new Handler(pressed) };
            overlay._token = controls.add_ButtonPressed(overlay._handler);
            controls.put_IsEnabled(0);
            return overlay;
        }
        catch (Exception ex)
        {
            log("The Windows media overlay is not available: " + ex.Message);
            return null;
        }
        finally
        {
            if (factory != IntPtr.Zero)
                Marshal.Release(factory);
            if (className != IntPtr.Zero)
                WindowsDeleteString(className);
        }
    }

    /// <summary>Shows what is playing. Cheap to call often: Windows is told only about changes.</summary>
    public void Show(string title, string detail, bool playing, bool hasNext, bool hasPrevious)
    {
        if (_controls is not { } controls)
            return;

        try
        {
            if (!_shown)
            {
                controls.put_IsEnabled(1);
                controls.put_IsPlayEnabled(1);
                controls.put_IsPauseEnabled(1);
                controls.put_IsStopEnabled(1);
                _shown = true;
                _hasNext = !hasNext;
                _hasPrevious = !hasPrevious;
            }

            if (hasNext != _hasNext)
                controls.put_IsNextEnabled((byte)(hasNext ? 1 : 0));
            if (hasPrevious != _hasPrevious)
                controls.put_IsPreviousEnabled((byte)(hasPrevious ? 1 : 0));
            _hasNext = hasNext;
            _hasPrevious = hasPrevious;

            int status = playing ? StatusPlaying : StatusPaused;
            if (status != _status)
                controls.put_PlaybackStatus(status);
            _status = status;

            if (title != _title || detail != _detail)
            {
                var updater = controls.get_DisplayUpdater();
                updater.put_Type(TypeVideo);
                var video = updater.get_VideoProperties();
                WithText(title, video.put_Title);
                WithText(detail, video.put_Subtitle);
                updater.Update();
                _title = title;
                _detail = detail;
            }
        }
        catch (Exception)
        {
            // The overlay is a convenience; a refusal from Windows must never disturb playback.
        }
    }

    /// <summary>Nothing is playing: the player leaves the overlay.</summary>
    public void Hide()
    {
        if (_controls is not { } controls || !_shown)
            return;

        try
        {
            controls.put_PlaybackStatus(StatusClosed);
            controls.get_DisplayUpdater().ClearAll();
            controls.put_IsEnabled(0);
        }
        catch (Exception)
        {
        }

        _shown = false;
        _status = -1;
        _title = null;
        _detail = null;
    }

    public void Dispose()
    {
        if (_controls is not { } controls)
            return;

        Hide();
        try
        {
            controls.remove_ButtonPressed(_token);
        }
        catch (Exception)
        {
        }

        _controls = null;
        _handler = null;
    }

    private static void WithText(string text, Action<IntPtr> use)
    {
        Marshal.ThrowExceptionForHR(WindowsCreateString(text, (uint)text.Length, out IntPtr value));
        try
        {
            use(value);
        }
        finally
        {
            WindowsDeleteString(value);
        }
    }

    private sealed class Handler(Action<int> pressed) : IButtonPressedHandler
    {
        public void Invoke(IntPtr sender, ISystemMediaTransportControlsButtonPressedEventArgs args)
        {
            try
            {
                pressed(args.get_Button());
            }
            catch (Exception)
            {
            }
        }
    }

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, uint length, out IntPtr value);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr value);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);

    // Every interface below starts with the three methods all Windows Runtime interfaces share;
    // they are listed only to keep the ones after them in their places.

    [ComImport, Guid("ddb0472d-c911-4a1f-86d9-dc3d71a95f5a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISystemMediaTransportControlsInterop
    {
        void GetIids();
        void GetRuntimeClassName();
        void GetTrustLevel();
        void GetForWindow(IntPtr window, ref Guid iid, out ISystemMediaTransportControls controls);
    }

    [ComImport, Guid("99fa3ff4-1742-42a6-902e-087d41f965ec"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISystemMediaTransportControls
    {
        void GetIids();
        void GetRuntimeClassName();
        void GetTrustLevel();
        int get_PlaybackStatus();
        void put_PlaybackStatus(int value);
        ISystemMediaTransportControlsDisplayUpdater get_DisplayUpdater();
        int get_SoundLevel();
        byte get_IsEnabled();
        void put_IsEnabled(byte value);
        byte get_IsPlayEnabled();
        void put_IsPlayEnabled(byte value);
        byte get_IsStopEnabled();
        void put_IsStopEnabled(byte value);
        byte get_IsPauseEnabled();
        void put_IsPauseEnabled(byte value);
        byte get_IsRecordEnabled();
        void put_IsRecordEnabled(byte value);
        byte get_IsFastForwardEnabled();
        void put_IsFastForwardEnabled(byte value);
        byte get_IsRewindEnabled();
        void put_IsRewindEnabled(byte value);
        byte get_IsPreviousEnabled();
        void put_IsPreviousEnabled(byte value);
        byte get_IsNextEnabled();
        void put_IsNextEnabled(byte value);
        byte get_IsChannelUpEnabled();
        void put_IsChannelUpEnabled(byte value);
        byte get_IsChannelDownEnabled();
        void put_IsChannelDownEnabled(byte value);
        long add_ButtonPressed(IButtonPressedHandler handler);
        void remove_ButtonPressed(long token);
    }

    [ComImport, Guid("8abbc53e-fa55-4ecf-ad8e-c984e5dd1550"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISystemMediaTransportControlsDisplayUpdater
    {
        void GetIids();
        void GetRuntimeClassName();
        void GetTrustLevel();
        int get_Type();
        void put_Type(int value);
        IntPtr get_AppMediaId();
        void put_AppMediaId(IntPtr value);
        IntPtr get_Thumbnail();
        void put_Thumbnail(IntPtr value);
        IntPtr get_MusicProperties();
        IVideoDisplayProperties get_VideoProperties();
        IntPtr get_ImageProperties();
        IntPtr CopyFromFileAsync(int type, IntPtr source);
        void ClearAll();
        void Update();
    }

    [ComImport, Guid("5609fdb1-5d2d-4872-8170-45dee5bc2f5c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVideoDisplayProperties
    {
        void GetIids();
        void GetRuntimeClassName();
        void GetTrustLevel();
        IntPtr get_Title();
        void put_Title(IntPtr value);
        IntPtr get_Subtitle();
        void put_Subtitle(IntPtr value);
    }

    [ComImport, Guid("b7f47116-a56f-4dc8-9e11-92031f4a87c2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISystemMediaTransportControlsButtonPressedEventArgs
    {
        void GetIids();
        void GetRuntimeClassName();
        void GetTrustLevel();
        int get_Button();
    }

    /// <summary>TypedEventHandler&lt;SystemMediaTransportControls, SystemMediaTransportControlsButtonPressedEventArgs&gt;.</summary>
    [ComImport, Guid("0557e996-7b23-5bae-aa81-ea0d671143a4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IButtonPressedHandler
    {
        void Invoke(IntPtr sender, ISystemMediaTransportControlsButtonPressedEventArgs args);
    }
}
