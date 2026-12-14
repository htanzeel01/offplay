using System.Diagnostics;
using System.Text;
using Avalonia.Threading;
using OffPlay.Detection;

namespace OffPlay.Shell.Views;

/// <summary>
/// Phase 3 wiring: when a folder playlist starts, the detection service quietly
/// fingerprints the episodes and finds shared intros/credits; the shell picks
/// the new markers up live as they land ("the player needs to be smart").
/// </summary>
/// <remarks>
/// Since build 0.9 the analysis runs in a process of its own, <c>worker\OffPlay.Worker.exe
/// session</c>, at below-normal priority: a crash or a hung decoder there cannot take the
/// player down. Where no worker sits beside the player (a development build), it runs inside
/// the player as before; <c>OFFPLAY_WORKER</c> can name one.
/// </remarks>
public partial class MainWindow
{
    private DetectionService? _detection;
    private CancellationTokenSource? _detectionCts;
    private Process? _worker;

    /// <summary>
    /// The analysis process beside the player, or null to analyse in-process. The one-file build
    /// is its own worker: it starts itself with <see cref="WorkerMode.Argument"/>.
    /// </summary>
    private static string? WorkerPath()
    {
        string? named = Environment.GetEnvironmentVariable("OFFPLAY_WORKER");
        if (!string.IsNullOrWhiteSpace(named) && File.Exists(named))
            return named;

#if OFFPLAY_SINGLE_FILE
        if (Environment.ProcessPath is { } self && File.Exists(self))
            return self;
#endif

        string packaged = Path.Combine(AppContext.BaseDirectory, "worker", "OffPlay.Worker.exe");
        return File.Exists(packaged) ? packaged : null;
    }

    private void InitializeDetection()
    {
        if (_database is null)
            return;

        _detection = new DetectionService(_database);
        Diagnostics.Log("Detection tools available: " + _detection.ToolsAvailable
            + (_detection.StaleMarkersRemoved > 0 ? $"; discarded {_detection.StaleMarkersRemoved} markers from an older detector." : "."));
    }

    private Task? _detectionTask;

    /// <summary>
    /// Starts (or restarts) analysis of the playlist's folder, beginning at the episode on
    /// screen so its Skip Intro arrives within seconds, then working outward.
    /// </summary>
    private void StartDetectionForSession()
    {
        if (_database is null || _session is null || _detection is not { ToolsAvailable: true } detection)
            return;

        StopDetection(wait: false);

        var paths = _session.Items.Select(v => v.Path).ToList();
        int startIndex = _session.CurrentIndex;

        if (WorkerPath() is { } worker)
        {
            StartWorkerDetection(worker, paths, startIndex);
            return;
        }

        _detectionCts = new CancellationTokenSource();
        var token = _detectionCts.Token;

        _detectionTask = Task.Run(async () =>
        {
            try
            {
                var result = await detection.AnalyzeFolderAsync(paths, OnDetectionWroteMarkers, force: false, startIndex, token);
                Diagnostics.Log($"Detection finished: analysed {result.Analyzed}, already done {result.AlreadyDone}, failed {result.Failed}.");

                // Every file of the folder is now hashed: remember them all as this series, so the
                // folder is recognised after a rename whichever episode is opened next.
                var hashes = result.Hashes.Values.ToList();
                Dispatcher.UIThread.Post(() => RememberSeriesMembers(paths, hashes));
            }
            catch (OperationCanceledException)
            {
                // Folder or episode switched mid-analysis — expected; the next start picks it up.
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Detection failed: " + ex.Message);
            }
        });
    }

    /// <summary>
    /// The viewer jumped to another episode while the folder is still being analysed: start
    /// again from there, so the episode on screen is always the next one looked at. Finished
    /// files are stamped, so nothing is done twice.
    /// </summary>
    private void RefocusDetection()
    {
        if (_detectionTask is { IsCompleted: false })
            StartDetectionForSession();
    }

    private void StartWorkerDetection(string worker, List<string> paths, int startIndex)
    {
        Process process;
        try
        {
            var start = new ProcessStartInfo(worker)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            if (string.Equals(worker, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(WorkerMode.Argument);
            start.ArgumentList.Add("session");
            start.ArgumentList.Add("--db");
            start.ArgumentList.Add(AppPaths.DatabasePath);

            process = Process.Start(start) ?? throw new InvalidOperationException("the worker did not start");
            process.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                    Diagnostics.Log("Detection process: " + e.Data);
            };
            process.BeginErrorReadLine();

            var input = process.StandardInput;
            input.WriteLine("start " + startIndex);
            foreach (string path in paths)
                input.WriteLine(path);
            input.WriteLine();
            input.Flush();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Detection process could not start (" + ex.Message + "); nothing is analysed this time.");
            return;
        }

        _worker = process;
        Diagnostics.Log("Detection process " + process.Id + " started at episode " + (startIndex + 1) + " of " + paths.Count + ".");

        _detectionTask = Task.Run(async () =>
        {
            var hashes = new List<string>();
            bool finished = false;
            try
            {
                string? line;
                while ((line = await process.StandardOutput.ReadLineAsync()) is not null)
                {
                    string[] parts = line.Split('\t');
                    switch (parts[0])
                    {
                        case "markers" when parts.Length == 2:
                            OnDetectionWroteMarkers(parts[1]);
                            break;
                        case "hash" when parts.Length == 3:
                            hashes.Add(parts[2]);
                            break;
                        case "done" when parts.Length == 4:
                            finished = true;
                            Diagnostics.Log($"Detection finished: analysed {parts[1]}, already done {parts[2]}, failed {parts[3]}.");

                            // The worker goes on to the folder's recaps; the series is known now.
                            if (hashes.Count > 0)
                            {
                                var members = hashes.ToList();
                                Dispatcher.UIThread.Post(() => RememberSeriesMembers(paths, members));
                            }

                            break;
                        case "recap" when parts.Length == 2:
                            OnWorkerFoundRecap(parts[1]);
                            break;
                        case "recaps" when parts.Length == 3:
                            Diagnostics.Log($"Recaps worked out ahead: {parts[1]} found in {parts[2]} episodes searched.");
                            break;
                        case "cancelled":
                            finished = true;
                            break;
                        case "error":
                            Diagnostics.Log("Detection failed: " + (parts.Length > 1 ? parts[1] : "?"));
                            break;
                    }
                }

                await process.WaitForExitAsync();
                if (!finished)
                {
                    Diagnostics.Log("Detection process " + process.Id + " ended without finishing (exit code "
                        + process.ExitCode + "); the player carries on with what is stored.");
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Detection process: " + ex.Message);
            }
        });
    }

    /// <summary>Asks the worker to stop, and ends it (with its helpers) if it has not within a few seconds.</summary>
    private void StopWorker(bool wait)
    {
        var process = _worker;
        _worker = null;
        if (process is null)
            return;

        try
        {
            if (!process.HasExited)
            {
                process.StandardInput.WriteLine("cancel");
                process.StandardInput.Flush();
            }
        }
        catch
        {
            // its input is already closed: it is ending
        }

        void EndIt()
        {
            try
            {
                if (!process.WaitForExit(3000))
                {
                    Diagnostics.Log("Detection process " + process.Id + " did not stop; ended.");
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // gone already
            }
            finally
            {
                process.Dispose();
            }
        }

        if (wait)
            EndIt();
        else
            Task.Run(EndIt);
    }

    /// <summary>Cancels a running analysis; at shutdown also waits for it, so it never writes to a closed store.</summary>
    private void StopDetection(bool wait)
    {
        StopWorker(wait);
        _detectionCts?.Cancel();

        if (wait && _detectionTask is { IsCompleted: false } running)
        {
            try { running.Wait(TimeSpan.FromSeconds(5)); }
            catch (AggregateException) { /* already logged by the task itself */ }
        }

        _detectionCts?.Dispose();
        _detectionCts = null;
        _detectionTask = null; // stopped: nothing for RefocusDetection to restart
    }

    private void RememberSeriesMembers(IReadOnlyList<string> paths, IReadOnlyList<string> hashes)
    {
        // Only while that folder is still the one open; its series id is the one on hand.
        if (_identity is null || _seriesId is null || _session is null
            || paths.Count == 0 || !string.Equals(paths[0], _session.Items[0].Path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            _identity.AddMembers(_seriesId, hashes);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Series member update failed: " + ex.Message);
        }
    }

    private void OnDetectionWroteMarkers(string path)
        => Dispatcher.UIThread.Post(() =>
        {
            if (string.Equals(path, _currentPath, StringComparison.Ordinal))
                RebuildSkipData(preserveAutoSkips: true); // markers for the file on screen — surface them now
        });
}
