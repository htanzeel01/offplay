using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace OffPlay.Shell;

/// <summary>
/// One player per data folder. A second start (a double-click on another video in Explorer,
/// "Open with", the command line) hands its file to the window that is already open and ends,
/// so two players never write one store or fight over the media keys.
/// </summary>
/// <remarks>
/// The first player holds a named mutex and listens on a named pipe, both named after its data
/// folder: a test run with its own data folder is a separate player. The pipe is for this
/// Windows user only. Protocol: the server writes its process id, the client writes one line
/// (a path, or nothing to just bring the window forward) and closes.
/// </remarks>
internal static class SingleInstance
{
    private static Mutex? _mutex;
    private static readonly string Name = "OffPlay-" + Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(AppPaths.DataDirectory.ToUpperInvariant())))[..20];

    /// <summary>
    /// True when another player already runs for this data folder and took <paramref name="args"/>:
    /// this process should end at once.
    /// </summary>
    internal static bool HandOver(string[] args)
    {
        try
        {
            _mutex = new Mutex(initiallyOwned: true, @"Local\" + Name, out bool createdNew);
            if (createdNew)
                return false;
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Single instance: no mutex (" + ex.Message + "); starting anyway.");
            return false;
        }

        string line = args.Length > 0 ? Path.GetFullPath(args[0]) : "";
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", Name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
                pipe.Connect(1000);
                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

                if (int.TryParse(reader.ReadLine(), out int pid) && OperatingSystem.IsWindows())
                    AllowSetForegroundWindow(pid); // so the running window may come to the front

                writer.WriteLine(line);
                Diagnostics.Log("Single instance: handed '" + line + "' to the running player (" + pid + ").");
                return true;
            }
            catch (TimeoutException)
            {
                // The first player may still be starting: its pipe opens with its window.
            }
            catch (IOException)
            {
                Thread.Sleep(300);
            }
        }

        // The other player holds the mutex but never answered (hung, or closing). Better a
        // second window than a double-click that does nothing.
        Diagnostics.Log("Single instance: the running player did not answer; starting a second one.");
        return false;
    }

    /// <summary>Listens for later starts and passes each line to <paramref name="received"/> (on a background thread).</summary>
    internal static void Listen(Action<string> received)
    {
        var thread = new Thread(() => Serve(received)) { IsBackground = true, Name = "OffPlay single instance" };
        thread.Start();
    }

    private static void Serve(Action<string> received)
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(Name, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                pipe.WaitForConnection();

                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                writer.WriteLine(Environment.ProcessId);
                string? line = reader.ReadLine();
                if (line is not null)
                    received(line);
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Single instance: " + ex.Message);
                Thread.Sleep(500);
            }
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);
}
