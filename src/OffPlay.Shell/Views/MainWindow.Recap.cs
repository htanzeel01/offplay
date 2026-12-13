using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using OffPlay.Core.Markers;
using OffPlay.Detection;
using OffPlay.Store;

namespace OffPlay.Shell.Views;

/// <summary>
/// "Skip recap": a button over the part of an episode that shows the previous one again.
/// Found by comparing pictures with the episode before (see <see cref="RecapFinder"/>), in the
/// background and one episode ahead, so that from the second episode of a sitting the button is
/// there from the recap's first second. A button only: a recap is never skipped on its own.
/// </summary>
public partial class MainWindow
{
    /// <summary>The recap of the file on screen, once known.</summary>
    private (double Start, double End)? _recap;

    private CancellationTokenSource? _recapWork;

    private void StopRecapSearch()
    {
        _recapWork?.Cancel();
        _recapWork = null;
        _recap = null;
    }

    /// <summary>
    /// The file on screen has its hash: show its recap if one is stored, then look, in the
    /// background, for the recap of this episode (if not looked for yet) and of the next one.
    /// </summary>
    private void StartRecapSearch(string path, string hash)
    {
        StopRecapSearch();

        if (_database is not { } database || _session is not { } session || NativeTools.Ffmpeg is not { } ffmpeg)
            return;

        var repository = new RecapRepository(database);
        try
        {
            if (repository.Get(hash) is { Found: true, FinderVersion: RecapFinder.Version } known)
                _recap = (known.StartSeconds, known.EndSeconds);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Recap load failed: " + ex.Message);
            return;
        }

        int index = session.CurrentIndex;
        string? previous = index > 0 ? session.Items[index - 1].Path : null;
        string? next = index + 1 < session.Items.Count ? session.Items[index + 1].Path : null;
        string? seriesId = _seriesId;

        var work = new CancellationTokenSource();
        _recapWork = work;
        CancellationToken token = work.Token;

        Task.Run(
            async () =>
            {
                try
                {
                    // After the start itself, the search for the intro and the timeline's pictures.
                    await Task.Delay(TimeSpan.FromSeconds(8), token);

                    if (previous is not null)
                    {
                        // A recap begins where the intro ends, and on a first open the intro takes
                        // some seconds to be found: give it that time rather than store a recap
                        // measured without it.
                        for (int waited = 0; waited < 10 && repository.Get(hash) is null && KnownSections(hash, seriesId).IntroEnd is null; waited++)
                            await Task.Delay(TimeSpan.FromSeconds(2), token);

                        await FindRecapAsync(ffmpeg, repository, previous, path, seriesId, threads: 0, token);
                    }

                    // The next episode's is not urgent: two threads, so the computer stays quiet.
                    if (next is not null)
                        await FindRecapAsync(ffmpeg, repository, path, next, seriesId, threads: 2, token);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    Diagnostics.Log("Recap search failed: " + ex.Message);
                }
            },
            token);
    }

    private async Task FindRecapAsync(
        string ffmpeg,
        RecapRepository repository,
        string previousPath,
        string episodePath,
        string? seriesId,
        int threads,
        CancellationToken token)
    {
        string episodeHash = _files?.GetOrComputeHash(episodePath) ?? OffPlay.Core.Files.FileHasher.ComputeHash(episodePath);
        string previousHash = _files?.GetOrComputeHash(previousPath) ?? OffPlay.Core.Files.FileHasher.ComputeHash(previousPath);

        if (repository.Get(episodeHash) is { FinderVersion: RecapFinder.Version } done && done.PreviousHash == previousHash)
            return; // looked already, whether or not there was one

        var watch = Stopwatch.StartNew();
        double? introEnd = KnownSections(episodeHash, seriesId).IntroEnd;
        double headStart = introEnd ?? 0;
        var (previousIntroEnd, previousCreditsStart) = KnownSections(previousHash, seriesId);
        double bodyStart = previousIntroEnd ?? 0;

        string scratch = Path.Combine(Path.GetTempPath(), "offplay-recap-" + Guid.NewGuid().ToString("N")[..8] + ".bin");
        try
        {
            var head = RecapFinder.Read(
                await MediaTools.ReadFrameSignaturesAsync(ffmpeg, episodePath, headStart, RecapFinder.HeadSeconds, scratch, threads, token),
                headStart);

            var body = RecapFinder.Read(
                await MediaTools.ReadFrameSignaturesAsync(ffmpeg, previousPath, bodyStart, null, scratch, threads, token),
                bodyStart);

            // The previous episode's credits, and the preview of this one that often follows
            // them, are left out: a preview shows this episode's own pictures.
            double bodyEnd = previousCreditsStart ?? (body.Count > 0 ? body[^1].Seconds - 120 : 0);
            RecapSpan? found = RecapFinder.Find(head, body.Where(frame => frame.Seconds < bodyEnd).ToList(), headStart, afterIntro: introEnd is not null);

            repository.Save(new RecapResult(episodeHash, previousHash, found?.Start ?? 0, found?.End ?? 0, RecapFinder.Version));

            string name = Path.GetFileName(episodePath);
            Diagnostics.Log(found is { } span
                ? string.Create(CultureInfo.InvariantCulture, $"Recap: {span.Start:0.0}-{span.End:0.0} s in {name} ({span.Frames} frames seen before, {watch.Elapsed.TotalSeconds:0.0} s).")
                : string.Create(CultureInfo.InvariantCulture, $"Recap: none in {name} ({watch.Elapsed.TotalSeconds:0.0} s)."));

            if (found is { } recap)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (_currentPath == episodePath)
                        _recap = (recap.Start, recap.End);
                });
            }
        }
        finally
        {
            try
            {
                File.Delete(scratch);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>Where a file's intro ends and its credits begin, as far as the store knows.</summary>
    private (double? IntroEnd, double? CreditsStart) KnownSections(string hash, string? seriesId)
    {
        var manual = seriesId is null ? new List<Marker>() : LoadSeriesManualMarkers(seriesId);
        var markers = MarkerSet.Compose([], LoadFingerprintMarkers(hash), manual);

        Marker? intro = markers.FirstOrDefault(marker => marker.Kind == MarkerKind.Intro && marker.StartSeconds < 300);
        Marker? credits = markers.FirstOrDefault(marker => marker.Kind == MarkerKind.Credits);
        return (intro?.EndSeconds, credits?.StartSeconds);
    }
}
