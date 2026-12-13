using OffPlay.Detection;
using OffPlay.Engine;

namespace OffPlay.Droid;

/// <summary>
/// Finds the folder's intros and credits while it plays, as the Windows player does: each
/// episode's opening and closing minutes are fingerprinted and compared with its neighbours,
/// starting at the episode on screen. Without this the phone only knew sections from chapters
/// and hand marks, so on a series without chapters "Skip intros automatically" had nothing to
/// skip. The work runs on low-priority threads (the engine's decoding included) and never
/// touches playback; what it finds is written to the store and shown as soon as it lands.
/// </summary>
public sealed partial class PlayerActivity
{
    private CancellationTokenSource? _detectionCancel;
    private string? _detectionFolder;
    private int _detectionStart = -1;
    private bool _detectionRunning;

    /// <summary>Starts (or restarts from the episode on screen) the analysis of the open folder.</summary>
    private void StartDetection()
    {
        if (_session is not { } session || AppServices.Database is not { } database)
            return;

        string folder = Path.GetDirectoryName(session.Current.Path) ?? "";
        int start = session.CurrentIndex;
        if (_detectionRunning && _detectionFolder == folder && _detectionStart == start)
            return;

        StopDetection();
        var cancel = new CancellationTokenSource();
        _detectionCancel = cancel;
        _detectionFolder = folder;
        _detectionStart = start;
        _detectionRunning = true;

        var paths = session.Items.Select(item => item.Path).ToList();
        AppLog.Info($"Detection started at episode {start + 1} of {paths.Count} (scratch {Path.GetTempPath()}).");

        var thread = new Thread(() =>
        {
            Android.OS.Process.SetThreadPriority(Android.OS.ThreadPriority.Background);
            try
            {
                var detection = new DetectionService(database, new LowPriorityTools());
                if (detection.StaleMarkersRemoved > 0)
                    AppLog.Info($"Detection: discarded {detection.StaleMarkersRemoved} markers from an older detector or an analysis cut short; those files are looked at again.");

                var watch = System.Diagnostics.Stopwatch.StartNew();
                var result = detection.AnalyzeFolderAsync(paths, OnDetectionWroteMarkers, force: false, start, cancel.Token)
                    .GetAwaiter().GetResult();
                AppLog.Info($"Detection finished in {watch.Elapsed.TotalSeconds:F0} s: analysed {result.Analyzed}, " +
                            $"already done {result.AlreadyDone}, failed {result.Failed}.");
            }
            catch (OperationCanceledException)
            {
                // another folder or episode, or the player closed: the next run picks it up
            }
            catch (Exception ex)
            {
                AppLog.Info("Detection failed: " + ex.Message);
            }
            finally
            {
                OnUi(() =>
                {
                    if (_detectionCancel == cancel)
                        _detectionRunning = false;
                });
            }
        })
        { IsBackground = true, Name = "intro detection" };
        thread.Start();
    }

    /// <summary>The viewer moved to another episode while the folder is still being analysed: start there.</summary>
    private void RefocusDetection()
    {
        if (_detectionRunning)
            StartDetection();
    }

    private void StopDetection()
    {
        _detectionCancel?.Cancel();
        _detectionCancel = null;
        _detectionRunning = false;
    }

    private void OnDetectionWroteMarkers(string path)
    {
        AppLog.Info($"Detection: sections found for {Path.GetFileName(path)}.");
        OnUi(() =>
        {
            if (string.Equals(path, _path, StringComparison.Ordinal))
                _skip = null; // the episode on screen: rebuilt with them at the next tick
        });
    }

    /// <summary>
    /// The engine's tools, each call on a fresh low-priority thread: the decoding threads the
    /// engine starts inherit that priority, so playback always comes first.
    /// </summary>
    private sealed class LowPriorityTools : IAnalysisTools
    {
        private readonly MpvAnalysisTools _tools = new();

        public bool Available => true;

        public bool CanAnalyzeTail => false;

        public Task<double?> TryProbeDurationSecondsAsync(string mediaPath, CancellationToken cancellationToken)
            => OnLowPriorityThread(() => _tools.ProbeDuration(mediaPath, cancellationToken));

        public Task<Fingerprint> FingerprintAsync(string mediaPath, double startSeconds, double lengthSeconds, int audioTrack, string scratchFolder, CancellationToken cancellationToken)
            => OnLowPriorityThread(() => _tools.ComputeFingerprint(mediaPath, startSeconds, lengthSeconds, audioTrack, scratchFolder, cancellationToken));

        private static Task<T> OnLowPriorityThread<T>(Func<T> work)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                Android.OS.Process.SetThreadPriority(Android.OS.ThreadPriority.Background);
                try
                {
                    done.SetResult(work());
                }
                catch (Exception ex)
                {
                    done.SetException(ex);
                }
            })
            { IsBackground = true, Name = "intro detection decode" };
            thread.Start();
            return done.Task;
        }
    }
}
