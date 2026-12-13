using OffPlay.Core.Markers;

namespace OffPlay.Store;

/// <summary>
/// Record of which files the detection tiers have looked at (schema v3, versioned in v4). A file
/// whose analysis completed, with or without markers, is stamped per tier with the detector's
/// version so folders are not re-scanned on every open. Keyed by content hash, so a changed file
/// re-qualifies; stamped with a version, so a build with a better detector looks again.
/// </summary>
public sealed class AnalysisCacheRepository
{
    private readonly MediaDatabase _db;
    private readonly int _detectorVersion;

    public AnalysisCacheRepository(MediaDatabase db, int detectorVersion = 1)
    {
        _db = db;
        _detectorVersion = detectorVersion;
    }

    /// <summary>True when this detector version has already analysed the file for that tier.</summary>
    public bool IsAnalyzed(string fileHash, MarkerSource source)
        => _db.ExecuteScalar(
            "SELECT COUNT(*) FROM analysis_done WHERE file_hash = @hash AND source = @source AND detector_version = @version",
            ("@hash", fileHash), ("@source", MarkerCodecs.SourceToString(source)), ("@version", _detectorVersion)) is long count
            && count > 0;

    public void MarkAnalyzed(string fileHash, MarkerSource source)
    {
        if (source is not (MarkerSource.AudioFingerprint or MarkerSource.BlackFrameSilence))
            throw new ArgumentOutOfRangeException(nameof(source), source, "Only detection tiers are cacheable.");

        _db.Execute(
            """
            INSERT INTO analysis_done (file_hash, source, detector_version) VALUES (@hash, @source, @version)
            ON CONFLICT(file_hash, source) DO UPDATE SET
                detector_version = excluded.detector_version,
                done_utc         = datetime('now')
            """,
            ("@hash", fileHash), ("@source", MarkerCodecs.SourceToString(source)), ("@version", _detectorVersion));
    }

    /// <summary>Forces re-analysis (worker <c>--fresh</c>): drops the file's stamps.</summary>
    public void Clear(string fileHash)
        => _db.Execute(
            "DELETE FROM analysis_done WHERE file_hash = @hash",
            ("@hash", fileHash));

    /// <summary>
    /// Removes what other detector versions left behind: their stamps, and every detected marker
    /// (fingerprint or black/silence) of a file this version has not stamped. Markers an older
    /// detector placed wrongly must not be shown, or skipped to, while the file waits its turn.
    /// Manual marks and chapter markers are never touched.
    /// </summary>
    /// <returns>The number of markers removed.</returns>
    public int PurgeOtherVersions()
    {
        int removed = 0;
        _db.RunInTransaction(transaction =>
        {
            removed = _db.Execute(
                transaction,
                """
                DELETE FROM markers
                WHERE source IN ('audio_fingerprint', 'black_frame')
                  AND NOT EXISTS (
                      SELECT 1 FROM analysis_done done
                      WHERE done.file_hash = markers.file_hash
                        AND done.source = markers.source
                        AND done.detector_version = @version)
                """,
                ("@version", _detectorVersion));

            _db.Execute(
                transaction,
                "DELETE FROM analysis_done WHERE detector_version <> @version",
                ("@version", _detectorVersion));
        });

        return removed;
    }
}
