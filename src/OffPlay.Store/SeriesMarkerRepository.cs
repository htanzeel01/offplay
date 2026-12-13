using OffPlay.Core.Markers;

namespace OffPlay.Store;

/// <summary>Plan tier 2: a section the user marked once for a whole series (folder).</summary>
public sealed record SeriesMarker(
    string SeriesId,
    MarkerKind Kind,
    MarkerSource Source,
    double StartSeconds,
    double EndSeconds)
{
    /// <summary>Coordinator-facing marker (series marks are not file-keyed; hash stays transient).</summary>
    public Marker ToMarker() => new(string.Empty, Kind, Source, StartSeconds, EndSeconds);
}

/// <summary>Persists per-series manual marks in the <c>series_markers</c> table (schema v2).</summary>
public sealed class SeriesMarkerRepository
{
    private readonly MediaDatabase _db;

    public SeriesMarkerRepository(MediaDatabase db) => _db = db;

    public IReadOnlyList<SeriesMarker> GetFor(string seriesId)
        => _db.Query(
            "SELECT kind, source, start_seconds, end_seconds FROM series_markers WHERE series_id = @id",
            row => new SeriesMarker(
                seriesId,
                MarkerCodecs.ParseKind(row.GetString(0)),
                MarkerCodecs.ParseSource(row.GetString(1)),
                row.GetDouble(2),
                row.GetDouble(3)),
            ("@id", seriesId));

    public void Upsert(SeriesMarker marker)
        => _db.Execute(
            """
            INSERT INTO series_markers (series_id, kind, source, start_seconds, end_seconds, updated_utc)
            VALUES (@id, @kind, @source, @start, @end, datetime('now'))
            ON CONFLICT(series_id, kind, source) DO UPDATE SET
                start_seconds = excluded.start_seconds,
                end_seconds   = excluded.end_seconds,
                updated_utc   = excluded.updated_utc
            """,
            ("@id", marker.SeriesId),
            ("@kind", MarkerCodecs.KindToString(marker.Kind)),
            ("@source", MarkerCodecs.SourceToString(marker.Source)),
            ("@start", marker.StartSeconds),
            ("@end", marker.EndSeconds));

    public void Delete(string seriesId, MarkerKind kind, MarkerSource source)
        => _db.Execute(
            "DELETE FROM series_markers WHERE series_id = @id AND kind = @kind AND source = @source",
            ("@id", seriesId),
            ("@kind", MarkerCodecs.KindToString(kind)),
            ("@source", MarkerCodecs.SourceToString(source)));
}
