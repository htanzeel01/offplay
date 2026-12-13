using System.Runtime.InteropServices;

namespace OffPlay.Shell.Interop;

/// <summary>Win32 geometry calls used to keep the overlay glued to the video (client) area.</summary>
internal static class Win32Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    internal static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    internal static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);

    // Media keys pressed while another window is in front reach a "shell hook" window, as the
    // registered SHELLHOOK message with HSHELL_APPCOMMAND, when the window in front did not use them.
    internal const int HShellAppCommand = 12;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    internal static extern bool RegisterShellHookWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern bool DeregisterShellHookWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();
}
