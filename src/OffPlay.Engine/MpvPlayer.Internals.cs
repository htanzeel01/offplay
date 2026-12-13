using System.Runtime.InteropServices;

namespace OffPlay.Engine;

/// <summary>Private engine plumbing: mpv handle, event loop, UTF-8 marshaling.</summary>
public sealed partial class MpvPlayer
{
    private IntPtr _ctx;
    private Thread? _eventThread;
    private volatile bool _shuttingDown;
    private bool _disposed;

    private void EventLoop()
    {
        while (!_shuttingDown)
        {
            IntPtr eventPtr = MpvNative.mpv_wait_event(_ctx, 0.2);
            if (eventPtr == IntPtr.Zero)
                continue;

            var ev = Marshal.PtrToStructure<MpvEvent>(eventPtr);
            switch (ev.EventId)
            {
                case MpvNative.EventPropertyChange:
                    HandlePropertyChange(ev);
                    break;

                case MpvNative.EventFileLoaded:
                    LoadChapters(); // tier-1 marker source, ready before the UI hears about the load
                    HasMedia = true;
                    FileLoaded?.Invoke(this, EventArgs.Empty);
                    break;

                case MpvNative.EventEndFile:
                    // First field of mpv_event_end_file is the reason int.
                    int reason = ev.Data == IntPtr.Zero ? -1 : Marshal.ReadInt32(ev.Data);
                    HasMedia = false;
                    if (reason == MpvNative.EndFileReasonEof)
                        EndReached?.Invoke(this, EventArgs.Empty);
                    else if (reason == MpvNative.EndFileReasonError)
                        LoadFailed?.Invoke(this, EventArgs.Empty);
                    break;

                case MpvNative.EventShutdown:
                    return;
            }
        }
    }

    private void HandlePropertyChange(MpvEvent ev)
    {
        if (ev.Data == IntPtr.Zero)
            return;

        var prop = Marshal.PtrToStructure<MpvEventProperty>(ev.Data);
        string? name = Utf8Buffer.Read(prop.Name);

        switch (name)
        {
            case "time-pos" when prop.Format == MpvNative.FormatDouble:
                PositionSeconds = Marshal.PtrToStructure<double>(prop.Data);
                break;

            case "duration" when prop.Format == MpvNative.FormatDouble:
                DurationSeconds = Marshal.PtrToStructure<double>(prop.Data);
                break;

            case "pause" when prop.Format == MpvNative.FormatFlag:
                bool paused = Marshal.ReadInt32(prop.Data) != 0;
                if (paused != IsPaused)
                {
                    IsPaused = paused;
                    PauseChanged?.Invoke(this, paused);
                }
                break;

            case "volume" when prop.Format == MpvNative.FormatDouble:
                Volume = Marshal.PtrToStructure<double>(prop.Data);
                break;

            case "mute" when prop.Format == MpvNative.FormatFlag:
                IsMuted = Marshal.ReadInt32(prop.Data) != 0;
                break;

            case "speed" when prop.Format == MpvNative.FormatDouble:
                Speed = Marshal.PtrToStructure<double>(prop.Data);
                break;
        }
    }

    private int SetOptionString(string name, string value)
    {
        IntPtr namePtr = Utf8Buffer.Alloc(name);
        IntPtr valuePtr = Utf8Buffer.Alloc(value);
        try
        {
            return MpvNative.mpv_set_option_string(_ctx, namePtr, valuePtr);
        }
        finally
        {
            Utf8Buffer.Free(namePtr);
            Utf8Buffer.Free(valuePtr);
        }
    }

    private void ObserveProperty(ulong userData, string name, int format)
    {
        IntPtr namePtr = Utf8Buffer.Alloc(name);
        try
        {
            Check(MpvNative.mpv_observe_property(_ctx, userData, namePtr, format), "observe " + name);
        }
        finally
        {
            Utf8Buffer.Free(namePtr);
        }
    }

    /// <summary>Reads a property as text, or null when it is unavailable.</summary>
    private string? GetPropertyString(string name)
    {
        IntPtr namePtr = Utf8Buffer.Alloc(name);
        try
        {
            IntPtr valuePtr = MpvNative.mpv_get_property_string(_ctx, namePtr);
            if (valuePtr == IntPtr.Zero)
                return null;

            string? value = Utf8Buffer.Read(valuePtr);
            MpvNative.mpv_free(valuePtr);
            return value;
        }
        finally
        {
            Utf8Buffer.Free(namePtr);
        }
    }

    private static string Invariant(double value)
        => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Sends a command with UTF-8 arguments and a trailing NULL sentinel.</summary>
    private int Command(params string[] arguments)
    {
        var argPointers = new IntPtr[arguments.Length];
        IntPtr arrayPtr = IntPtr.Zero;
        try
        {
            for (int i = 0; i < arguments.Length; i++)
                argPointers[i] = Utf8Buffer.Alloc(arguments[i]);

            arrayPtr = Marshal.AllocHGlobal(IntPtr.Size * (arguments.Length + 1));
            for (int i = 0; i < arguments.Length; i++)
                Marshal.WriteIntPtr(arrayPtr, i * IntPtr.Size, argPointers[i]);
            Marshal.WriteIntPtr(arrayPtr, arguments.Length * IntPtr.Size, IntPtr.Zero);

            return MpvNative.mpv_command(_ctx, arrayPtr);
        }
        finally
        {
            foreach (IntPtr ptr in argPointers)
                Utf8Buffer.Free(ptr);

            if (arrayPtr != IntPtr.Zero)
                Marshal.FreeHGlobal(arrayPtr);
        }
    }

    private static void Check(int errorCode, string what)
    {
        if (errorCode < MpvNative.Success)
        {
            string message = Utf8Buffer.Read(MpvNative.mpv_error_string(errorCode)) ?? "unknown error";
            throw new MpvException(errorCode, $"{what} failed: {message}");
        }
    }
}
