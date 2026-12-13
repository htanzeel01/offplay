using System.Diagnostics;
using System.Text;
using OffPlay.Detection;
using OffPlay.Store;

namespace OffPlay.Worker;

/// <summary>
/// <c>OffPlay.Worker session --db &lt;file&gt;</c>: the player's own analysis, in a process of its
/// own, so a crash or a hung decoder in analysis can never take the player down.
/// </summary>
/// <remarks>
/// Talks to the player over standard input and output, one line each, UTF-8.
/// <para>In: <c>start &lt;index&gt;</c>, then the folder's paths in playback order, then an empty
/// line. Later, <c>cancel</c> stops the run; so does the input closing (the player went away).</para>
/// <para>Out: <c>markers\t&lt;path&gt;</c> each time a file gets markers; at the end one
/// <c>hash\t&lt;path&gt;\t&lt;hash&gt;</c> per file read, then
/// <c>done\t&lt;analysed&gt;\t&lt;already done&gt;\t&lt;failed&gt;</c>, or <c>cancelled</c>, or
/// <c>error\t&lt;message&gt;</c>.</para>
/// </remarks>
internal static class SessionCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        // UTF-8 both ways, set on the pipes themselves: in the one-file build this runs inside a
        // windowless program with no console, where setting Console.*Encoding would fail.
        Console.SetIn(new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)));
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
        var output = new object();
        void Say(string line)
        {
            lock (output)
            {
                Console.Out.WriteLine(line);
                Console.Out.Flush();
            }
        }

        string? databasePath = null;
        for (int i = 1; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--db", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                databasePath = Path.GetFullPath(args[++i]);
        }

        if (databasePath is null)
        {
            Say("error\tno --db given");
            return 1;
        }

        try
        {
            using var self = Process.GetCurrentProcess();
            self.PriorityClass = ProcessPriorityClass.BelowNormal; // the picture on screen comes first
        }
        catch
        {
            // not allowed: run at normal priority
        }

        int startIndex = 0;
        var paths = new List<string>();
        string? line = Console.In.ReadLine();
        if (line is null || !line.StartsWith("start ", StringComparison.Ordinal) || !int.TryParse(line[6..], out startIndex))
        {
            Say("error\texpected 'start <index>'");
            return 1;
        }

        while ((line = Console.In.ReadLine()) is not null && line.Length > 0)
            paths.Add(line);

        using var cancel = new CancellationTokenSource();
        var listening = new Thread(() =>
        {
            try
            {
                string? command;
                while ((command = Console.In.ReadLine()) is not null)
                {
                    if (command == "cancel")
                        break;
                }
            }
            catch
            {
                // input broken: the player is gone
            }

            cancel.Cancel();
        })
        { IsBackground = true, Name = "player commands" };
        listening.Start();

        try
        {
            using var database = new MediaDatabase(databasePath);
            var detection = new DetectionService(database);
            if (!detection.ToolsAvailable)
            {
                Say("error\tanalysis tools not found");
                return 1;
            }

            var result = await detection.AnalyzeFolderAsync(
                paths,
                path => Say("markers\t" + path),
                force: false,
                Math.Clamp(startIndex, 0, Math.Max(0, paths.Count - 1)),
                cancel.Token);

            foreach (var (path, hash) in result.Hashes)
                Say("hash\t" + path + "\t" + hash);
            Say($"done\t{result.Analyzed}\t{result.AlreadyDone}\t{result.Failed}");
            return 0;
        }
        catch (OperationCanceledException)
        {
            Say("cancelled");
            return 3;
        }
        catch (Exception ex)
        {
            Say("error\t" + ex.Message.ReplaceLineEndings(" "));
            return 2;
        }
    }
}
