using System.Runtime.InteropServices;

namespace OffPlay.Shell.Interop;

/// <summary>
/// Tells the Windows taskbar which icon, name and command belong to the player's window.
///
/// The updater library gives the process an application ID. With that ID set, the taskbar looks
/// for a Start-menu shortcut carrying it to find the button's icon and name. It ignores the icon
/// the window itself offers. With no such shortcut (the one-file program, or an installed copy
/// whose shortcut was removed), the button shows Windows' generic program icon. The window's own
/// properties (System.AppUserModel.*) take that shortcut's place: the button then shows the
/// program's icon, and a pinned button starts the program again.
/// </summary>
internal static class TaskbarIdentity
{
    private const string FallbackId = "OffPlay.Player";
    private static readonly Guid AppUserModelKeys = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    private const uint KeyRelaunchCommand = 2, KeyRelaunchIcon = 3, KeyRelaunchName = 4, KeyId = 5;
    private const ushort VtLpwstr = 31;

    /// <summary>Returns what was set, for the log; never throws.</summary>
    public static string Apply(IntPtr window, string displayName)
    {
        if (!OperatingSystem.IsWindows() || window == IntPtr.Zero)
            return "not on Windows";
        try
        {
            string exe = Environment.ProcessPath ?? throw new InvalidOperationException("no process path");
            // Keep the ID the process already has, so the window stays grouped with a shortcut that carries it.
            string id = GetCurrentProcessExplicitAppUserModelID(out var current) == 0 && !string.IsNullOrWhiteSpace(current)
                ? current
                : FallbackId;

            Guid iid = typeof(IPropertyStore).GUID;
            Marshal.ThrowExceptionForHR(SHGetPropertyStoreForWindow(window, ref iid, out var store));
            try
            {
                // The relaunch values first: Windows reads them when the ID is set.
                Set(store, KeyRelaunchCommand, "\"" + exe + "\"");
                Set(store, KeyRelaunchIcon, exe + ",0");
                Set(store, KeyRelaunchName, displayName);
                Set(store, KeyId, id);
                store.Commit();
            }
            finally
            {
                Marshal.ReleaseComObject(store);
            }
            return "id " + id + ", icon " + exe;
        }
        catch (Exception ex)
        {
            return "not set (" + ex.Message + ")";
        }
    }

    private static void Set(IPropertyStore store, uint id, string value)
    {
        var key = new PropertyKey { FormatId = AppUserModelKeys, PropertyId = id };
        var variant = new PropVariant { Type = VtLpwstr, Pointer = Marshal.StringToCoTaskMemUni(value) };
        try
        {
            Marshal.ThrowExceptionForHR(store.SetValue(ref key, ref variant));
        }
        finally
        {
            Marshal.FreeCoTaskMem(variant.Pointer);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey
    {
        public Guid FormatId;
        public uint PropertyId;
    }

    // PROPVARIANT: a type tag, three reserved words, then the value; 24 bytes on 64-bit Windows.
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Pointer;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        void Commit();
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr window, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] out string id);
}
