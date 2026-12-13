using OffPlay.Core.Markers;
using OffPlay.Store;

namespace OffPlay.Detection;

/// <summary>One episode queued for analysis.</summary>
public sealed record EpisodeAudio(string Path, string Hash, double DurationSeconds);

/// <summary>What one run over a folder did.</summary>
/// <param name="Hashes">The content hash of every file that could be read, keyed by path.</param>
/// <param name="Analyzed">Files examined this run.</param>
/// <param name="AlreadyDone">Files this detector version had finished before.</param>
/// <param name="Failed">Files that could not be read, or on which a tool failed.</param>
public sealed record FolderAnalysis(IReadOnlyDictionary<string, string> Hashes, int Analyzed, int AlreadyDone, int Failed);

/// <summary>
/// Plan Phase 3 — automatic detection ("intros found by comparing audio across episodes, no
/// manual work"). Fingerprints each episode's opening and closing minutes with ffmpeg and fpcalc,
/// compares every episode with up to four neighbours, and writes the section they agree on as a
/// tier-3 <see cref="Marker"/>. Work starts at the episode being watched and moves outward, and
/// each episode's markers are written and announced as soon as they are known. Never blocks
/// playback: callers run this on a background task, the helper processes run at low priority, and
/// finished files are stamped so a folder is only processed once.
/// </summary>
public sealed partial class DetectionService
{
    /// <summary>
    /// Raise whenever detection would place markers differently. Stamps and detected markers
    /// left by other versions are discarded, so every file is looked at again.
    /// Version 2 (Dec 2026): whole-window fingerprints with real frame times, all-offset
    /// matching, neighbour agreement, one audio track for silence.
    /// Version 3 (Dec 2026): the second audio track is tried where the first gives no section
    /// two neighbours agree on.
    /// Version 4 (Dec 2026): the intro is looked for in the first 40% of the runtime, not 25%;
    /// a section only one of several neighbours shares is no longer offered.
    /// Version 5 (Dec 2026, 1.0): credits are stretched to the end of the file only over the
    /// last 10 seconds, not 30, so a next-episode preview after them is not taken for credits.
    /// </summary>
    public const int DetectorVersion = 5;

    /// <summary>
    /// Audio tracks compared, in order, until one gives a section two neighbours agree on. An
    /// episode whose first track is a different mix from its neighbours' (a redone dub, say)
    /// shares little with them there, while the next track still carries the same theme.
    /// </summary>
    private const int AudioTracksTried = 2;

    /// <summary>
    /// Credits that end this close to the end of the file run to the end: what follows is a
    /// copyright card or black. Measured Dec 7, 2026 on four DBZ releases: at most 4.9 s after
    /// the credits. 30 s (until 1.0) also swallowed Dr. Stone's 18-second next-episode preview,
    /// which Up next at the credits would then cut off.
    /// </summary>
    private const double CreditsReachEndSeconds = 10;

    /// <summary>An intro that begins within this many seconds of the start begins at the start.</summary>
    private const double IntroFromStartSeconds = 2;

    /// <summary>Neighbours each episode is compared with, nearest first.</summary>
    private static readonly int[] NeighbourOffsets = [1, -1, 2, -2];

    private static readonly MarkerKind[] Kinds = [MarkerKind.Intro, MarkerKind.Credits];

    private readonly MarkerRepository _markers;
    private readonly AnalysisCacheRepository _cache;
    private readonly FilesRepository _files;
    private readonly IAnalysisTools _tools;

    /// <param name="tools">How files are read and fingerprinted; the Windows tools when null.</param>
    public DetectionService(MediaDatabase database, IAnalysisTools? tools = null)
    {
        _tools = tools ?? ProcessAnalysisTools.Instance;
        _markers = new MarkerRepository(database);
        _cache = new AnalysisCacheRepository(database, DetectorVersion);
        _files = new FilesRepository(database);

        StaleMarkersRemoved = _cache.PurgeOtherVersions();
        RemoveAbandonedTempFolders();
    }

    public bool ToolsAvailable => _tools.Available;

    /// <summary>Markers from other detector versions that were discarded when the service started.</summary>
    public int StaleMarkersRemoved { get; }

    /// <param name="filePaths">Episodes of one series folder, in playback order.</param>
    /// <param name="markersWritten">Invoked with a path each time that file gets new markers.</param>
    /// <param name="force">Re-analyse every file (worker --fresh), ignoring earlier stamps.</param>
    /// <param name="startIndex">The episode being watched: it and its neighbours are analysed first.</param>
    public async Task<FolderAnalysis> AnalyzeFolderAsync(
        IReadOnlyList<string> filePaths,
        Action<string>? markersWritten = null,
        bool force = false,
        int startIndex = 0,
        CancellationToken cancellationToken = default)
    {
        if (!ToolsAvailable || filePaths.Count == 0)
            return new FolderAnalysis(new Dictionary<string, string>(), 0, 0, 0);

        string tempRoot = Path.Combine(Path.GetTempPath(), TempFolderPrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot); // per-run directory: a concurrent CLI run cannot delete our segments

        var run = new FolderRun(this, filePaths, tempRoot, force, markersWritten, cancellationToken);
        try
        {
            var order = PriorityOrder(filePaths.Count, startIndex).ToList();

            // Tier 3 first, for every episode: it is quick (about a second per file) and it is
            // what places Skip Intro. Single files have no neighbour to compare with.
            if (filePaths.Count >= 2)
            {
                foreach (int index in order)
                    await run.AnalyzeSharedSectionsAsync(index);
            }

            // Tier 4 last: it decodes video, and only matters where tier 3 found no credits.
            foreach (int index in order)
                await run.AnalyzeTailAsync(index);

            return run.Result();
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); }
            catch (IOException) { /* best effort */ }
            catch (UnauthorizedAccessException) { /* best effort */ }
        }
    }

    /// <summary>The watched episode, then outward: next, previous, the one after next, and so on.</summary>
    public static IEnumerable<int> PriorityOrder(int count, int startIndex)
    {
        if (count <= 0)
            yield break;

        int start = Math.Clamp(startIndex, 0, count - 1);
        yield return start;

        for (int distance = 1; distance < count; distance++)
        {
            if (start + distance < count)
                yield return start + distance;

            if (start - distance >= 0)
                yield return start - distance;
        }
    }

    /// <summary>
    /// Where an intro is looked for: the first min(40% of the runtime, 10 minutes). The plan's
    /// heuristic says 25%; a real series (Dec 6, 2026) opens one episode with a six-minute scene
    /// before its opening, at 6:09 of 24:01, which 25% does not reach.
    /// </summary>
    public static (double Start, double Length) IntroWindowOf(double durationSeconds)
        => (0.0, Math.Min(durationSeconds * 0.4, 600.0));

    /// <summary>Plan heuristic: credits start when the final ~4.5 minutes begin; credits run under 4 minutes.</summary>
    public static (double Start, double Length) CreditsWindowOf(double durationSeconds)
        => durationSeconds <= 300 ? (0.0, durationSeconds) : (durationSeconds - 270.0, 270.0);

    private static (double Start, double Length) WindowOf(MarkerKind kind, double durationSeconds)
        => kind == MarkerKind.Intro ? IntroWindowOf(durationSeconds) : CreditsWindowOf(durationSeconds);

    private static SectionHeuristics HeuristicsOf(MarkerKind kind)
        => kind == MarkerKind.Intro ? SectionHeuristics.Intro : SectionHeuristics.Credits;

    /// <summary>Turns the neighbours' agreed section into the marker the player uses.</summary>
    public static Marker ToMarker(string fileHash, MarkerKind kind, ConsensusSection section, double durationSeconds)
    {
        double start = Math.Max(0, section.StartSeconds);
        double end = Math.Min(section.EndSeconds, durationSeconds);

        if (kind == MarkerKind.Intro && start <= IntroFromStartSeconds)
            start = 0;

        if (kind == MarkerKind.Credits && durationSeconds - end <= CreditsReachEndSeconds)
            end = durationSeconds;

        return new Marker(fileHash, kind, MarkerSource.AudioFingerprint, start, end, section.Confidence);
    }

    private const string TempFolderPrefix = "offplay-detect-";

    /// <summary>A run that was killed leaves its temp folder behind; clear any older than a day.</summary>
    private static void RemoveAbandonedTempFolders()
    {
        try
        {
            foreach (string folder in Directory.EnumerateDirectories(Path.GetTempPath(), TempFolderPrefix + "*"))
            {
                if (Directory.GetLastWriteTimeUtc(folder) < DateTime.UtcNow.AddDays(-1))
                    Directory.Delete(folder, recursive: true);
            }
        }
        catch (IOException) { /* best effort */ }
        catch (UnauthorizedAccessException) { /* best effort */ }
    }

    /// <summary>The state of one pass over a folder: everything is worked out once, when first needed.</summary>
    private sealed class FolderRun
    {
        private readonly DetectionService _service;
        private readonly IReadOnlyList<string> _paths;
        private readonly string _tempRoot;
        private readonly bool _force;
        private readonly Action<string>? _markersWritten;
        private readonly CancellationToken _cancellationToken;

        private readonly Entry?[] _entries;
        private readonly Dictionary<(int Low, int High, MarkerKind Kind, int Track), SharedSection?> _pairs = new();
        private readonly Dictionary<string, string> _hashes = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<int> _analyzed = new();
        private readonly HashSet<int> _alreadyDone = new();
        private readonly HashSet<int> _failed = new();

        public FolderRun(
            DetectionService service,
            IReadOnlyList<string> paths,
            string tempRoot,
            bool force,
            Action<string>? markersWritten,
            CancellationToken cancellationToken)
        {
            _service = service;
            _paths = paths;
            _tempRoot = tempRoot;
            _force = force;
            _markersWritten = markersWritten;
            _cancellationToken = cancellationToken;
            _entries = new Entry?[paths.Count];
        }

        public FolderAnalysis Result()
        {
            _alreadyDone.ExceptWith(_analyzed);
            _alreadyDone.ExceptWith(_failed);
            _analyzed.ExceptWith(_failed);
            return new FolderAnalysis(_hashes, _analyzed.Count, _alreadyDone.Count, _failed.Count);
        }

        /// <summary>Tier 3 for one episode: compare with its neighbours, write what they agree on.</summary>
        public async Task AnalyzeSharedSectionsAsync(int index)
        {
            _cancellationToken.ThrowIfCancellationRequested();

            if (await LoadAsync(index) is not { Episode: { } episode } entry)
                return;

            if (_service._cache.IsAnalyzed(episode.Hash, MarkerSource.AudioFingerprint))
            {
                _alreadyDone.Add(index);
                return;
            }

            bool compared = false;

            foreach (MarkerKind kind in Kinds)
            {
                if (await FingerprintAsync(index, kind, track: 0) is null)
                    continue; // unreadable (recorded as failed), or too short to hold this section

                var (agreed, comparedHere) = await AgreedSectionAsync(index, kind, track: 0, episode);
                compared |= comparedHere;

                for (int track = 1; track < AudioTracksTried && !IsConfirmed(agreed); track++)
                {
                    var (other, _) = await AgreedSectionAsync(index, kind, track, episode);
                    if (other is not null && (agreed is null || other.Confidence > agreed.Confidence))
                        agreed = other;
                }

                Marker[] markers = agreed is not null
                    ? [ToMarker(episode.Hash, kind, agreed, episode.DurationSeconds)]
                    : [];

                _service._markers.Replace(episode.Hash, MarkerSource.AudioFingerprint, kind, markers);
                if (markers.Length > 0)
                    _markersWritten?.Invoke(episode.Path);
            }

            // Stamp only what was really examined: an unreadable file, or one with no readable
            // neighbour, must not be remembered as "checked, nothing there".
            if (entry.FingerprintFailed || !compared)
            {
                if (entry.FingerprintFailed)
                    _failed.Add(index);
                return;
            }

            _service._cache.MarkAnalyzed(episode.Hash, MarkerSource.AudioFingerprint);
            _analyzed.Add(index);
        }

        private static bool IsConfirmed(ConsensusSection? section)
            => section is { Confidence: >= Marker.AutoSkipConfidenceThreshold };

        /// <summary>What the neighbours agree on for one episode, heard on one audio track.</summary>
        private async Task<(ConsensusSection? Agreed, bool Compared)> AgreedSectionAsync(int index, MarkerKind kind, int track, EpisodeAudio episode)
        {
            if (await FingerprintAsync(index, kind, track) is null)
                return (null, false);

            var (windowStart, _) = WindowOf(kind, episode.DurationSeconds);
            var candidates = new List<SectionCandidate>();
            int comparedWith = 0;

            foreach (int offset in NeighbourOffsets)
            {
                int other = index + offset;
                if (other < 0 || other >= _paths.Count || await FingerprintAsync(other, kind, track) is null)
                    continue;

                comparedWith++;
                if (await PairAsync(Math.Min(index, other), Math.Max(index, other), kind, track) is not { } shared)
                    continue;

                candidates.Add(index < other
                    ? new SectionCandidate(windowStart + shared.StartSecondsA, windowStart + shared.EndSecondsA, shared.Similarity, shared.Overlong)
                    : new SectionCandidate(windowStart + shared.StartSecondsB, windowStart + shared.EndSecondsB, shared.Similarity, shared.Overlong));
            }

            ConsensusSection? agreed = SectionConsensus.Resolve(candidates);

            // One neighbour alone is taken at its word (as a button, never an auto-skip) only when it
            // is the only neighbour there was. Where others were heard too and did not share the
            // section, it is something two episodes happen to have in common — a recap of the scene
            // before, the same piece of music — and offering to skip it would skip story. Seen on a
            // real series: 25 s shared by two episodes out of thirteen, at different places.
            if (agreed is { Votes: 1 } && comparedWith > 1)
                agreed = null;

            return (agreed, comparedWith > 0);
        }

        /// <summary>Tier 4 for one episode: a button-only credits hint from trailing black or silence.</summary>
        public async Task AnalyzeTailAsync(int index)
        {
            _cancellationToken.ThrowIfCancellationRequested();

            if (await LoadAsync(index) is not { Episode: { } episode })
                return;

            if (!_service._tools.CanAnalyzeTail)
                return; // not here (the phone): nothing examined, nothing stamped

            if (_service._cache.IsAnalyzed(episode.Hash, MarkerSource.BlackFrameSilence))
            {
                _alreadyDone.Add(index);
                return;
            }

            // Tier 3 outranks this tier: where it placed the credits, a hint would never be shown.
            if (_service._markers.GetFor(episode.Hash, MarkerKind.Credits).Any(m => m.Source == MarkerSource.AudioFingerprint))
                return;

            Marker? tail;
            try
            {
                tail = await _service.AnalyzeTailAsync(episode, _cancellationToken);
            }
            catch (MediaToolException ex)
            {
                Console.Error.WriteLine("  tier-4 skipped " + Path.GetFileName(episode.Path) + ": " + ex.Message);
                _failed.Add(index);
                return; // environmental failure — skip this run, do NOT stamp
            }

            _service._markers.Replace(episode.Hash, MarkerSource.BlackFrameSilence, MarkerKind.Credits, tail is null ? [] : [tail]);
            _service._cache.MarkAnalyzed(episode.Hash, MarkerSource.BlackFrameSilence);
            _analyzed.Add(index);

            if (tail is not null)
                _markersWritten?.Invoke(episode.Path);
        }

        /// <summary>Hash and duration of one file; an entry without an episode could not be read.</summary>
        private async Task<Entry?> LoadAsync(int index)
        {
            if (_entries[index] is { } known)
                return known;

            string path = _paths[index];
            var entry = new Entry();
            _entries[index] = entry;

            try
            {
                string hash = await Task.Run(() => _service._files.GetOrComputeHash(path), _cancellationToken);
                _hashes[path] = hash;

                if (_force)
                    _service._cache.Clear(hash); // --fresh: reconsider every file

                double? duration = await _service._tools.TryProbeDurationSecondsAsync(path, _cancellationToken);
                if (duration is { } seconds)
                    entry.Episode = new EpisodeAudio(path, hash, seconds);
                else
                    _failed.Add(index); // the container reports no usable duration
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MediaToolException)
            {
                Console.Error.WriteLine("  skipped " + Path.GetFileName(path) + ": " + ex.Message);
                _failed.Add(index); // vanished, locked or unreadable — not fatal to the rest of the folder
            }

            return entry;
        }

        private async Task<Fingerprint?> FingerprintAsync(int index, MarkerKind kind, int track)
        {
            if (await LoadAsync(index) is not { Episode: { } episode } entry)
                return null;

            if (entry.Fingerprints.TryGetValue((kind, track), out Fingerprint? known))
                return known;

            Fingerprint? fingerprint = null;
            entry.Fingerprints[(kind, track)] = null; // tried, whatever happens below
            _cancellationToken.ThrowIfCancellationRequested();

            var (start, length) = WindowOf(kind, episode.DurationSeconds);
            if (length < HeuristicsOf(kind).MinLengthSeconds * 2)
                return null; // window too small to hold this section

            try
            {
                fingerprint = await _service._tools.FingerprintAsync(episode.Path, start, length, track, _tempRoot, _cancellationToken);
                entry.Fingerprints[(kind, track)] = fingerprint;
            }
            catch (MediaToolException) when (track > 0)
            {
                // No such track in this file: nothing more to try, and nothing wrong with the file.
            }
            catch (MediaToolException ex)
            {
                // Unreadable or corrupt file, or no audio: detection skips it; playback is unaffected.
                Console.Error.WriteLine("  no fingerprint for " + Path.GetFileName(episode.Path) + ": " + ex.Message);
                entry.FingerprintFailed = true;
            }

            return fingerprint;
        }

        private async Task<SharedSection?> PairAsync(int low, int high, MarkerKind kind, int track)
        {
            if (_pairs.TryGetValue((low, high, kind, track), out SharedSection? known))
                return known;

            Fingerprint? a = await FingerprintAsync(low, kind, track);
            Fingerprint? b = await FingerprintAsync(high, kind, track);
            SharedSection? shared = a is null || b is null
                ? null
                : await Task.Run(() => FingerprintMatcher.FindSharedSection(a, b, HeuristicsOf(kind)), _cancellationToken);

            _pairs[(low, high, kind, track)] = shared;
            return shared;
        }

        private sealed class Entry
        {
            public EpisodeAudio? Episode { get; set; }

            /// <summary>By section and audio track; an entry holding null was tried and gave nothing.</summary>
            public Dictionary<(MarkerKind Kind, int Track), Fingerprint?> Fingerprints { get; } = new();

            public bool FingerprintFailed { get; set; }
        }
    }
}
