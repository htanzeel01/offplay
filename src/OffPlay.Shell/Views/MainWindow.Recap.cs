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
/// there from the recap's first second; the worker works out the rest of the folder after its
/// intros and credits (see <see cref="RecapSearch"/>). A button only: a recap is never skipped on its own.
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
                        // The search needs both episodes' intros and credits: wait for detection to
                        // finish with both (the worker does the episode on screen first, then its
                        // neighbours), up to two minutes. Searched before that, the answer holds
                        // for this playing only and is not kept.
                        string previousHash = HashOf(previous);
                        for (int waited = 0; waited < 60 && !(RecapSearch.IsSettled(database, hash) && RecapSearch.IsSettled(database, previousHash)); waited++)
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
        string episodeHash = HashOf(episodePath);
        string previousHash = HashOf(previousPath);

        if (RecapSearch.IsDone(repository, episodeHash, previousHash))
            return; // looked already, whether or not there was one

        bool settled = _database is { } database && RecapSearch.IsSettled(database, episodeHash) && RecapSearch.IsSettled(database, previousHash);
        var watch = Stopwatch.StartNew();
        RecapSpan? found = await RecapSearch.FindAndStoreAsync(
            ffmpeg,
            repository,
            previousPath,
            previousHash,
            KnownSections(previousHash, seriesId),
            episodePath,
            episodeHash,
            KnownSections(episodeHash, seriesId),
            threads,
            token,
            store: settled);

        string name = Path.GetFileName(episodePath);
        string kept = settled ? "" : "; not kept, detection had not finished with both episodes";
        Diagnostics.Log(found is { } span
            ? string.Create(CultureInfo.InvariantCulture, $"Recap: {span.Start:0.0}-{span.End:0.0} s in {name} ({span.Frames} frames seen before, {watch.Elapsed.TotalSeconds:0.0} s{kept}).")
            : string.Create(CultureInfo.InvariantCulture, $"Recap: none in {name} ({watch.Elapsed.TotalSeconds:0.0} s{kept})."));

        if (found is { } recap)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_currentPath == episodePath)
                    _recap = (recap.Start, recap.End);
            });
        }
    }

    /// <summary>The worker stored a recap: if it is the file on screen's, its button is there from now on.</summary>
    private void OnWorkerFoundRecap(string path)
        => Dispatcher.UIThread.Post(() =>
        {
            if (!string.Equals(path, _currentPath, StringComparison.Ordinal) || _currentHash is not { } hash || _database is not { } database)
                return;

            try
            {
                if (new RecapRepository(database).Get(hash) is { Found: true, FinderVersion: RecapFinder.Version } known)
                    _recap = (known.StartSeconds, known.EndSeconds);
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Recap load failed: " + ex.Message);
            }
        });

    private string HashOf(string path) => _files?.GetOrComputeHash(path) ?? OffPlay.Core.Files.FileHasher.ComputeHash(path);

    /// <summary>Where a file's intro lies and its credits begin, as far as the store knows.</summary>
    private EpisodeSections KnownSections(string hash, string? seriesId)
    {
        var manual = seriesId is null ? new List<Marker>() : LoadSeriesManualMarkers(seriesId);
        return EpisodeSections.From(MarkerSet.Compose([], LoadFingerprintMarkers(hash), manual));
    }
}
