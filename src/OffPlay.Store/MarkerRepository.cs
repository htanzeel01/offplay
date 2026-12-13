using OffPlay.Core.Markers;

namespace OffPlay.Store;

/// <summary>
/// Intro/credits markers keyed by file hash. Sources are the plan's four
/// tiers; the detection worker (Phase 3) will bulk-replace tier-3 and tier-4
/// rows while the user's manual marks stay untouched.
/// </summary>
public sealed class MarkerRepository
{
    private readonly MediaDatabase _db;

    public MarkerRepository(MediaDatabase db) => _db = db;

    public IReadOnlyList<Marker> GetFor(string fileHash, MarkerKind? kind = null)
    {
        string sql = """
            SELECT kind, source, start_seconds, end_seconds, confidence, file_hash
            FROM markers
            WHERE file_hash = @hash
            """;

        if (kind is not null)
            sql += " AND kind = @kind";

        return _db.Query(
            sql,
            row => new Marker(
                row.GetString(5),
                ParseKind(row.GetString(0)),
                ParseSource(row.GetString(1)),
                row.GetDouble(2),
                row.GetDouble(3),
                row.IsDBNull(4) ? null : row.GetDouble(4)),
            ("@hash", fileHash),
            ("@kind", kind is null ? null : KindToString(kind.Value)));
    }

    public void Upsert(Marker marker)
        => _db.Execute(
            """
            INSERT INTO markers (file_hash, kind, source, start_seconds, end_seconds, confidence)
            VALUES (@hash, @kind, @source, @start, @end, @conf)
            ON CONFLICT(file_hash, kind, source, start_seconds) DO UPDATE SET
                end_seconds = excluded.end_seconds,
                confidence  = excluded.confidence
            """,
            ("@hash", marker.FileHash),
            ("@kind", KindToString(marker.Kind)),
            ("@source", SourceToString(marker.Source)),
            ("@start", marker.StartSeconds),
            ("@end", marker.EndSeconds),
            ("@conf", marker.Confidence));

    /// <summary>Atomically replaces every marker of one file/source pair (used when re-running detection).</summary>
    public void ReplaceAll(string fileHash, MarkerSource source, IReadOnlyList<Marker> markers)
    {
        if (markers.Any(m => m.FileHash != fileHash || m.Source != source))
            throw new ArgumentException("All markers must match the given file hash and source.", nameof(markers));

        _db.RunInTransaction(transaction =>
        {
            _db.Execute(
                transaction,
                "DELETE FROM markers WHERE file_hash = @hash AND source = @source",
                ("@hash", fileHash),
                ("@source", SourceToString(source)));

            foreach (var marker in markers)
            {
                _db.Execute(
                    transaction,
                    """
                    INSERT INTO markers (file_hash, kind, source, start_seconds, end_seconds, confidence)
                    VALUES (@hash, @kind, @source, @start, @end, @conf)
                    """,
                    ("@hash", marker.FileHash),
                    ("@kind", KindToString(marker.Kind)),
                    ("@source", SourceToString(marker.Source)),
                    ("@start", marker.StartSeconds),
                    ("@end", marker.EndSeconds),
                    ("@conf", marker.Confidence));
            }
        });
    }

    /// <summary>Atomically replaces one file's markers of one source and kind, leaving its other kind alone.</summary>
    public void Replace(string fileHash, MarkerSource source, MarkerKind kind, IReadOnlyList<Marker> markers)
    {
        if (markers.Any(m => m.FileHash != fileHash || m.Source != source || m.Kind != kind))
            throw new ArgumentException("All markers must match the given file hash, source and kind.", nameof(markers));

        _db.RunInTransaction(transaction =>
        {
            _db.Execute(
                transaction,
                "DELETE FROM markers WHERE file_hash = @hash AND source = @source AND kind = @kind",
                ("@hash", fileHash),
                ("@source", SourceToString(source)),
                ("@kind", KindToString(kind)));

            foreach (var marker in markers)
            {
                _db.Execute(
                    transaction,
                    """
                    INSERT INTO markers (file_hash, kind, source, start_seconds, end_seconds, confidence)
                    VALUES (@hash, @kind, @source, @start, @end, @conf)
                    """,
                    ("@hash", marker.FileHash),
                    ("@kind", KindToString(marker.Kind)),
                    ("@source", SourceToString(marker.Source)),
                    ("@start", marker.StartSeconds),
                    ("@end", marker.EndSeconds),
                    ("@conf", marker.Confidence));
            }
        });
    }

    public void DeleteAll(string fileHash)
        => _db.Execute("DELETE FROM markers WHERE file_hash = @hash", ("@hash", fileHash));

    private static string KindToString(MarkerKind kind) => MarkerCodecs.KindToString(kind);

    private static MarkerKind ParseKind(string value) => MarkerCodecs.ParseKind(value);

    private static string SourceToString(MarkerSource source) => MarkerCodecs.SourceToString(source);

    private static MarkerSource ParseSource(string value) => MarkerCodecs.ParseSource(value);
}
