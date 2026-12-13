using System.Runtime.InteropServices;

namespace OffPlay.Engine;

/// <summary>
/// Raw libmpv C API bindings (mpv/client.h). All strings cross the boundary
/// as UTF-8 — never ANSI — because file names can contain non-ASCII characters.
/// </summary>
internal static class MpvNative
{
    private const string LibraryName = "libmpv-2";

    /// <summary>The engine's file name on Android, where it ships in the APK as a shared object.</summary>
    private const string AndroidLibraryName = "libmpv.so";

    static MpvNative()
    {
        // Windows loads libmpv-2.dll next to the program; Android names the same engine libmpv.so.
        if (OperatingSystem.IsAndroid())
        {
            NativeLibrary.SetDllImportResolver(typeof(MpvNative).Assembly, (name, assembly, path)
                => name == LibraryName ? NativeLibrary.Load(AndroidLibraryName) : IntPtr.Zero);
        }
    }

    public const int Success = 0;

    // mpv_event_id — values from the VENDORED header (lib\mpv\include\mpv\client.h),
    // which drops deprecated events and renumbers the enum vs. upstream history:
    // COMMAND_REPLY=5, START_FILE=6, END_FILE=7, FILE_LOADED=8, ..., PROPERTY_CHANGE=22.
    // A wrong ID here silently kills the whole event pipeline (HasMedia, EndReached,
    // position/duration updates) — always verify against the header next to the dll.
    public const int EventNone = 0;
    public const int EventShutdown = 1;
    public const int EventEndFile = 7;
    public const int EventFileLoaded = 8;
    public const int EventPropertyChange = 22;

    // mpv_end_file_reason (client.h)
    public const int EndFileReasonEof = 0;
    public const int EndFileReasonError = 4;

    // mpv_format (client.h)
    public const int FormatNone = 0;
    public const int FormatString = 1;
    public const int FormatFlag = 3;
    public const int FormatInt64 = 4;
    public const int FormatDouble = 5;
    public const int FormatNode = 6;

    // This build has no separate mpv_node_type enum: a node's format field is an
    // mpv_format value (STRING=1, NODE_ARRAY=7, NODE_MAP=8) — used by chapter reads.
    public const int NodeString = 1;
    public const int NodeMap = 8;
    public const int NodeArray = 7;

    [DllImport(LibraryName)]
    public static extern IntPtr mpv_create();

    [DllImport(LibraryName)]
    public static extern int mpv_initialize(IntPtr ctx);

    [DllImport(LibraryName)]
    public static extern void mpv_terminate_destroy(IntPtr ctx);

    [DllImport(LibraryName)]
    public static extern int mpv_set_option_string(IntPtr ctx, IntPtr name, IntPtr value);

    [DllImport(LibraryName)]
    public static extern int mpv_command(IntPtr ctx, IntPtr args);

    [DllImport(LibraryName)]
    public static extern IntPtr mpv_wait_event(IntPtr ctx, double timeout);

    [DllImport(LibraryName)]
    public static extern int mpv_observe_property(IntPtr ctx, ulong replyUserData, IntPtr name, int format);

    [DllImport(LibraryName)]
    public static extern int mpv_get_property(IntPtr ctx, IntPtr name, int format, IntPtr data);

    [DllImport(LibraryName)]
    public static extern void mpv_free_node_contents(IntPtr node);

    [DllImport(LibraryName)]
    public static extern IntPtr mpv_get_property_string(IntPtr ctx, IntPtr name);

    [DllImport(LibraryName)]
    public static extern void mpv_free(IntPtr data);

    [DllImport(LibraryName)]
    public static extern IntPtr mpv_error_string(int error);

    [DllImport(LibraryName)]
    public static extern ulong mpv_client_api_version();
}

/// <summary>mpv_event (client.h) — 64-bit layout checked against upstream.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MpvEvent
{
    public int EventId;
    public int Error;
    public ulong ReplyUserData;
    public IntPtr Data;
}

/// <summary>mpv_event_end_file (client.h): its first two fields.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MpvEventEndFile
{
    public int Reason;
    public int Error;
}

/// <summary>mpv_event_property (client.h).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MpvEventProperty
{
    public IntPtr Name;
    public int Format;
    public IntPtr Data;
}

/// <summary>UTF-8 native buffer helpers.</summary>
internal static class Utf8Buffer
{
    public static IntPtr Alloc(string value)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(value + "\0");
        IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return ptr;
    }

    public static void Free(IntPtr ptr)
    {
        if (ptr != IntPtr.Zero)
            Marshal.FreeHGlobal(ptr);
    }

    public static string? Read(IntPtr ptr)
        => ptr == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(ptr);
}
