using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using OffPlay.Core.Playlists;
using Velopack.Locators;

namespace OffPlay.Shell;

/// <summary>
/// What the installer adds to Windows beyond the program folder and its shortcuts, and takes
/// away again: OffPlay in "Open with" for video files and in Windows' Default apps, all under
/// HKEY_CURRENT_USER (no admin rights); and, on uninstall, the question whether to keep the
/// watch history.
/// </summary>
/// <remarks>
/// Windows does not let a program make itself the default player: the viewer chooses it once,
/// in "Open with → Always" or in Default apps (<see cref="OpenDefaultAppsSettings"/>).
/// Every name is built from the install's id, so a test install ("OffPlayQA") and the real one
/// never share a key.
/// </remarks>
[SupportedOSPlatform("windows")]
internal static class Installation
{
    private const string ClassesRoot = @"Software\Classes";

    /// <summary>The install's id ("OffPlay"), or "OffPlay" when not run from an install.</summary>
    internal static string AppId
    {
        get
        {
            try
            {
                if (VelopackLocator.IsCurrentSet && !string.IsNullOrWhiteSpace(VelopackLocator.Current.AppId))
                    return VelopackLocator.Current.AppId!;
            }
            catch
            {
                // not installed
            }

            return "OffPlay";
        }
    }

    private static string ProgId => AppId + ".Video";

    private static string ExeName => Path.GetFileName(Environment.ProcessPath ?? "OffPlay.Shell.exe");

    private static string CapabilitiesKey => @"Software\" + AppId + @"\Capabilities";

    /// <summary>After install and after each update: point every registration at this program.</summary>
    internal static void Register()
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("No program path.");
        string open = "\"" + exe + "\" \"%1\"";
        string name = AppId == "OffPlay" ? "OffPlay" : "OffPlay (" + AppId + ")";

        using (var progId = Registry.CurrentUser.CreateSubKey(ClassesRoot + @"\" + ProgId))
        {
            progId.SetValue("", "Video (" + name + ")");
            progId.SetValue("FriendlyTypeName", "Video (" + name + ")");
            using var icon = progId.CreateSubKey("DefaultIcon");
            icon.SetValue("", "\"" + exe + "\",0");
            using var command = progId.CreateSubKey(@"shell\open\command");
            command.SetValue("", open);
        }

        using (var app = Registry.CurrentUser.CreateSubKey(ClassesRoot + @"\Applications\" + ExeName))
        {
            app.SetValue("FriendlyAppName", name);
            using var command = app.CreateSubKey(@"shell\open\command");
            command.SetValue("", open);
            using var types = app.CreateSubKey("SupportedTypes");
            foreach (string extension in VideoFileScanner.VideoExtensions)
                types.SetValue(extension, "");
        }

        foreach (string extension in VideoFileScanner.VideoExtensions)
        {
            using var with = Registry.CurrentUser.CreateSubKey(ClassesRoot + @"\" + extension + @"\OpenWithProgids");
            with.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
        }

        using (var capabilities = Registry.CurrentUser.CreateSubKey(CapabilitiesKey))
        {
            capabilities.SetValue("ApplicationName", name);
            capabilities.SetValue("ApplicationDescription", "Plays a folder of episodes like a streaming service, offline.");
            capabilities.SetValue("ApplicationIcon", "\"" + exe + "\",0");
            using var files = capabilities.CreateSubKey("FileAssociations");
            foreach (string extension in VideoFileScanner.VideoExtensions)
                files.SetValue(extension, ProgId);
        }

        using (var registered = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
            registered.SetValue(AppId, CapabilitiesKey);

        NotifyAssociationsChanged();
    }

    /// <summary>Before uninstall: take away everything <see cref="Register"/> added.</summary>
    internal static void Unregister()
    {
        Try(() => Registry.CurrentUser.DeleteSubKeyTree(ClassesRoot + @"\" + ProgId, throwOnMissingSubKey: false));
        Try(() =>
        {
            // Shared by every install of the same program name (a test install and the real
            // one): taken away only while it still points at this copy.
            string key = ClassesRoot + @"\Applications\" + ExeName;
            bool ours;
            using (var command = Registry.CurrentUser.OpenSubKey(key + @"\shell\open\command"))
                ours = command?.GetValue("") is not string value
                       || value.Contains(Environment.ProcessPath ?? "?", StringComparison.OrdinalIgnoreCase);
            if (ours)
                Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        });

        foreach (string extension in VideoFileScanner.VideoExtensions)
        {
            Try(() =>
            {
                using var with = Registry.CurrentUser.OpenSubKey(ClassesRoot + @"\" + extension + @"\OpenWithProgids", writable: true);
                with?.DeleteValue(ProgId, throwOnMissingValue: false);
            });
        }

        Try(() =>
        {
            using var registered = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", writable: true);
            registered?.DeleteValue(AppId, throwOnMissingValue: false);
        });
        Try(() =>
        {
            Registry.CurrentUser.DeleteSubKeyTree(CapabilitiesKey, throwOnMissingSubKey: false);
            using var own = Registry.CurrentUser.OpenSubKey(@"Software\" + AppId);
            if (own is { SubKeyCount: 0, ValueCount: 0 })
                Registry.CurrentUser.DeleteSubKey(@"Software\" + AppId, throwOnMissingSubKey: false);
        });

        NotifyAssociationsChanged();
    }

    /// <summary>True when the "Open with" registration of this install points at this program.</summary>
    internal static bool IsRegistered()
    {
        using var command = Registry.CurrentUser.OpenSubKey(ClassesRoot + @"\" + ProgId + @"\shell\open\command");
        return command?.GetValue("") is string value
            && value.Contains(Environment.ProcessPath ?? "?", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// On uninstall: ask whether to keep the watch history, and remove the data folder only on
    /// a clear No. The installer gives this step 30 seconds, so the question waits 25; no answer
    /// keeps everything.
    /// </summary>
    internal static void AskAndRemoveData()
    {
        string folder = AppPaths.DataDirectory;
        if (!LooksLikeOurData(folder))
            return;

        int answer = 0;
        var asking = new Thread(() => answer = MessageBoxW(IntPtr.Zero,
            "OffPlay is being removed.\n\nKeep your watch history? That is where you stopped in each episode, " +
            "what you have watched, your library and your settings, in case you install OffPlay again.\n\n" +
            "Yes keeps it. No deletes it from:\n" + folder + "\n\n(With no answer within 25 seconds it is kept.)",
            "Uninstall OffPlay", MbYesNo | MbIconQuestion | MbDefButton1 | MbTopmost | MbSetForeground))
        { IsBackground = true };
        asking.SetApartmentState(ApartmentState.STA);
        asking.Start();
        asking.Join(TimeSpan.FromSeconds(25));

        if (answer != IdNo)
        {
            Diagnostics.Log("Uninstall: watch history kept in " + folder + ".");
            return;
        }

        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Uninstall: could not delete the data folder: " + ex.Message);
        }
    }

    /// <summary>Windows' Default apps page for OffPlay, where the viewer can make it the video player.</summary>
    internal static void OpenDefaultAppsSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=" + Uri.EscapeDataString(AppId))
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Default apps: " + ex.Message);
        }
    }

    /// <summary>Only a folder that holds OffPlay's own files is ever deleted.</summary>
    internal static bool LooksLikeOurData(string folder)
        => Directory.Exists(folder)
           && (File.Exists(Path.Combine(folder, "offplay.db")) || File.Exists(Path.Combine(folder, "offplay.log")))
           && !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)),
               Path.TrimEndingDirectorySeparator(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
               StringComparison.OrdinalIgnoreCase);

    private static void NotifyAssociationsChanged() => SHChangeNotify(ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);

    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Installation: " + ex.Message);
        }
    }

    private const uint MbYesNo = 0x4, MbIconQuestion = 0x20, MbDefButton1 = 0x0, MbSetForeground = 0x10000, MbTopmost = 0x40000;
    private const int IdNo = 7;
    private const int ShcneAssocChanged = 0x08000000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
