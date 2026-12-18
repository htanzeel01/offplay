using System.Globalization;
using OffPlay.Core.Markers;
using OffPlay.Detection;
using OffPlay.Store;

namespace OffPlay.Droid;

/// <summary>
/// "Skip Recap": a button over the part of an episode that shows the previous one again, as on
/// Windows. Found by comparing pictures with the episode before (<see cref="RecapSearch"/>, the
/// same search; the pictures come from the phone's own decoders, see <see cref="RecapFrames"/>),
/// in the background and one episode ahead, so from the second episode of a sitting the button
/// is there from the recap's first second. The answer is stored per pair of files, "none"
/// included, so each pair is looked at once. A button only: a recap is never skipped on its own.
/// </summary>
public sealed partial class PlayerActivity
{
    /// <summary>The longest wait for detection to settle a pair's intros and credits before the recap is looked for without them.</summary>
    private static readonly TimeSpan RecapWaitForSections = TimeSpan.FromMinutes(10);

    /// <summary>The recap of the file on screen, once known.</summary>
    private (double Start, double End)? _recap;

    private CancellationTokenSource? _recapWork;

    /// <summary>The recap of the file on screen was skipped by itself once already (and perhaps undone).</summary>
    private bool _recapAutoSkipped;

    private void StopRecapSearch()
    {
        _recapWork?.Cancel();
        _recapWork = null;
        _recap = null;
        _recapAutoSkipped = false;
    }

    /// <summary>
    /// The file on screen has its hash: show its recap if one is stored, then look, in the
    /// background, for the recap of this episode (if not looked for yet) and of the next one.
    /// </summary>
    private void StartRecapSearch(string path, string hash)
    {
        StopRecapSearch();
        if (_session is not { } session || AppServices.Database is not { } database)
            return;

        var repository = new RecapRepository(database);
        try
        {
            if (repository.Get(hash) is { Found: true, FinderVersion: RecapFinder.Version } known)
            {
                _recap = (known.StartSeconds, known.EndSeconds);
                AppLog.Info(Invariant($"Recap known for {Path.GetFileName(path)}: {known.StartSeconds:0.0}-{known.EndSeconds:0.0} s."));
            }
        }
        catch (Exception ex)
        {
            AppLog.Info("Recap load failed: " + ex.Message);
            return;
        }

        int index = session.CurrentIndex;
        string? previous = index > 0 ? session.Items[index - 1].Path : null;
        string? next = index + 1 < session.Items.Count ? session.Items[index + 1].Path : null;
        string? seriesId = _seriesId;

        var work = new CancellationTokenSource();
        _recapWork = work;
        CancellationToken token = work.Token;

        var thread = new Thread(() =>
        {
            Android.OS.Process.SetThreadPriority(Android.OS.ThreadPriority.Background);
            try
            {
                // After the start itself and the first seconds of detection.
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(8));
                token.ThrowIfCancellationRequested();

                if (previous is not null)
                    FindRecap(database, repository, previous, null, path, hash, seriesId, token);

                if (next is not null)
                    FindRecap(database, repository, path, hash, next, null, seriesId, token);
            }
            catch (OperationCanceledException)
            {
                // another episode, or the player closed: the next open picks it up
            }
            catch (Exception ex)
            {
                AppLog.Info("Recap search failed: " + ex.Message);
            }
        })
        { IsBackground = true, Name = "recap search" };
        thread.Start();
    }

    private void FindRecap(
        MediaDatabase database,
        RecapRepository repository,
        string previousPath,
        string? previousHash,
        string episodePath,
        string? episodeHash,
        string? seriesId,
        CancellationToken token)
    {
        var files = new FilesRepository(database);
        previousHash ??= HashOf(files, previousPath);
        episodeHash ??= HashOf(files, episodePath);
        string name = Path.GetFileName(episodePath);

        if (RecapSearch.IsDone(repository, episodeHash, previousHash))
        {
            AppLog.Info($"Recap: {name} was looked at before.");
            return;
        }

        // A recap begins where the intro ends and the previous episode's credits are left out:
        // while detection is still at work on the pair, wait for it rather than store an answer
        // measured without them.
        var analysed = new AnalysisCacheRepository(database, DetectionService.DetectorVersion);
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (_detectionRunning
               && waited.Elapsed < RecapWaitForSections
               && !(analysed.IsAnalyzed(episodeHash, MarkerSource.AudioFingerprint) && analysed.IsAnalyzed(previousHash, MarkerSource.AudioFingerprint)))
        {
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(3));
            token.ThrowIfCancellationRequested();
        }

        // Searched before detection finished with both, the answer holds for this playing only:
        // kept, a "none" would stand for good (Dec 15, 2026, on Windows).
        bool settled = analysed.IsAnalyzed(episodeHash, MarkerSource.AudioFingerprint) && analysed.IsAnalyzed(previousHash, MarkerSource.AudioFingerprint);
        EpisodeSections previous = KnownSections(database, previousHash, seriesId);
        EpisodeSections episode = KnownSections(database, episodeHash, seriesId);
        string introEnd = episode.IntroEnd is { } end ? Invariant($"{end:0.0} s") : "unknown";
        string creditsStart = previous.CreditsStart is { } credits ? Invariant($"{credits:0.0} s") : "unknown";
        AppLog.Info(Invariant($"Recap search: {name} against {Path.GetFileName(previousPath)} (intro ends {introEnd}, previous credits {creditsStart}; waited {waited.Elapsed.TotalSeconds:0} s)."));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        RecapSpan? found = RecapSearch.FindAndStoreAsync(
                (file, start, length, cancel) => Task.FromResult(RecapFrames.Read(file, start, length, cancel)),
                repository, previousPath, previousHash, previous, episodePath, episodeHash, episode, token, store: settled)
            .GetAwaiter().GetResult();

        string kept = settled ? "" : "; not kept, detection had not finished with both episodes";
        AppLog.Info(found is { } span
            ? Invariant($"Recap: {span.Start:0.0}-{span.End:0.0} s in {name} ({span.Frames} frames seen before, {watch.Elapsed.TotalSeconds:0} s{kept}).")
            : Invariant($"Recap: none in {name} ({watch.Elapsed.TotalSeconds:0} s{kept})."));

        if (found is { } recap)
        {
            OnUi(() =>
            {
                if (string.Equals(_path, episodePath, StringComparison.Ordinal))
                    _recap = (recap.Start, recap.End);
            });
        }
    }

    private static string HashOf(FilesRepository files, string path)
        => files.TryGetKnownHash(path) ?? files.GetOrComputeHash(path, Core.Files.FileHasher.ComputeHash(path));

    /// <summary>Where a file's intro lies and its credits begin, as far as the store knows (found, or marked by hand for the series).</summary>
    private static EpisodeSections KnownSections(MediaDatabase database, string hash, string? seriesId)
    {
        var fingerprints = new MarkerRepository(database).GetFor(hash).Where(m => m.Source == MarkerSource.AudioFingerprint).ToList();
        var manual = seriesId is null ? [] : new SeriesMarkerRepository(database).GetFor(seriesId).Select(m => m.ToMarker()).ToList();
        return EpisodeSections.From(MarkerSet.Compose([], fingerprints, manual));
    }

    /// <summary>
    /// The Skip Recap button, when no intro or credits button is up: over the recap, up to its last
    /// second. With "Skip recaps automatically" on, the recap is skipped once per playing, with Undo.
    /// </summary>
    private bool ShowRecapSkip(double position)
    {
        if (_recap is not { } recap || position < recap.Start || position >= recap.End - 1)
            return false;

        if (_settings.AutoSkipRecap && !_recapAutoSkipped && position < recap.End - 3)
        {
            _recapAutoSkipped = true;
            AppLog.Info(Invariant($"Auto-skip recap: {position:F1} -> {recap.End:F1} s."));
            double back = recap.Start;
            SeekTo(recap.End, "auto-skip recap");
            ShowToast("Skipped recap", "Undo", () => SeekTo(back, "undo"));
            return false;
        }

        ShowSkip("Skip Recap", recap.End);
        return true;
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
