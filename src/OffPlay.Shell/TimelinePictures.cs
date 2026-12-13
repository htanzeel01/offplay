using Avalonia.Media.Imaging;
using OffPlay.Detection;

namespace OffPlay.Shell;

/// <summary>
/// The small pictures shown while the pointer is over the timeline. One low-priority ffmpeg
/// pass over the file being played writes a picture every few seconds into a folder under the
/// data directory; the folder is replaced with each file and removed when the player closes.
/// </summary>
internal sealed class TimelinePictures
{
    private const int MostPictures = 360;
    private const double ShortestStepSeconds = 5;

    private readonly string _root;
    private readonly Dictionary<int, Bitmap> _decoded = new();
    private CancellationTokenSource? _cancel;
    private string? _directory;
    private volatile string? _finishedDirectory;
    private double _step = ShortestStepSeconds;

    public TimelinePictures(string root) => _root = root;

    /// <summary>Starts the pass for a file; whatever was being made for the previous one is dropped.</summary>
    public void Start(string mediaPath, double durationSeconds)
    {
        Stop();

        if (NativeTools.Ffmpeg is not { } ffmpeg || durationSeconds <= 0)
            return;

        double step = Math.Max(ShortestStepSeconds, Math.Ceiling(durationSeconds / MostPictures));
        string directory = Path.Combine(_root, Guid.NewGuid().ToString("N")[..8]);
        var cancel = new CancellationTokenSource();

        _step = step;
        _directory = directory;
        _cancel = cancel;

        Task.Run(async () =>
        {
            var started = DateTime.UtcNow;
            try
            {
                RemoveFoldersExcept(directory);
                Directory.CreateDirectory(directory);
                await MediaTools.WriteTimelinePicturesAsync(ffmpeg, mediaPath, step, directory, cancellationToken: cancel.Token);

                _finishedDirectory = directory;
                int count = Directory.GetFiles(directory, "*.jpg").Length;
                Diagnostics.Log($"Timeline pictures: {count} in {(DateTime.UtcNow - started).TotalSeconds:0.0} s.");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Timeline pictures failed: " + ex.Message);
            }
        });
    }

    /// <summary>The picture nearest to a second of the file, or null while it has not been made. UI thread.</summary>
    public Bitmap? Get(double seconds)
    {
        if (_directory is not { } directory)
            return null;

        int index = Math.Max(1, (int)Math.Round(seconds / _step) + 1);
        bool finished = _finishedDirectory == directory;

        // The file's last seconds may have no picture of their own.
        for (int back = 0; back < 3 && index - back >= 1; back++)
        {
            int candidate = index - back;
            if (_decoded.TryGetValue(candidate, out var known))
                return known;

            // A picture is complete once the next one exists, or the pass is over.
            string file = PathOf(directory, candidate);
            if (!File.Exists(file) || (!finished && !File.Exists(PathOf(directory, candidate + 1))))
            {
                if (finished)
                    continue;

                return null;
            }

            try
            {
                var bitmap = new Bitmap(file);
                if (_decoded.Count >= MostPictures + 8)
                    _decoded.Clear();

                _decoded[candidate] = bitmap;
                return bitmap;
            }
            catch (Exception)
            {
                return null;
            }
        }

        return null;
    }

    public void Stop()
    {
        _cancel?.Cancel();
        _cancel = null;
        _directory = null;
        _decoded.Clear();
    }

    /// <summary>Stops, and leaves nothing on disk.</summary>
    public void Shutdown()
    {
        Stop();
        RemoveFoldersExcept(null);
    }

    private static string PathOf(string directory, int index)
        => Path.Combine(directory, index.ToString("00000") + ".jpg");

    private void RemoveFoldersExcept(string? keep)
    {
        try
        {
            if (!Directory.Exists(_root))
                return;

            foreach (string folder in Directory.GetDirectories(_root))
            {
                if (string.Equals(folder, keep, StringComparison.OrdinalIgnoreCase))
                    continue;

                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (IOException)
                {
                    // still being written by a pass that is stopping; the next sweep takes it
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Timeline pictures cleanup failed: " + ex.Message);
        }
    }
}
