namespace OffPlay.Store;

/// <summary>A stored playback position ("Resume — each file reopens where you stopped", Phase 1).</summary>
public sealed record ResumePosition(double PositionSeconds, double DurationSeconds, string? DisplayName);

/// <summary>Save/reads resume positions keyed by file content hash.</summary>
public sealed class ResumeRepository
{
    private readonly MediaDatabase _db;

    public ResumeRepository(MediaDatabase db) => _db = db;

    /// <summary>Stored position for a file, or null when never played. Ignores near-finished positions nobody would resume.</summary>
    public ResumePosition? Get(string fileHash)
    {
        var rows = _db.Query(
            """
            SELECT r.position_seconds, r.duration_seconds, f.display_name
            FROM resume_positions r
            LEFT JOIN files f ON f.file_hash = r.file_hash
            WHERE r.file_hash = @hash
            """,
            row => new ResumePosition(
                row.GetDouble(0),
                row.GetDouble(1),
                row.IsDBNull(2) ? null : row.GetString(2)),
            ("@hash", fileHash));

        return rows.Count > 0 ? rows[0] : null;
    }

    public void Save(string fileHash, double positionSeconds, double durationSeconds)
        => _db.Execute(
            """
            INSERT INTO resume_positions (file_hash, position_seconds, duration_seconds, updated_utc)
            VALUES (@hash, @pos, @dur, datetime('now'))
            ON CONFLICT(file_hash) DO UPDATE SET
                position_seconds = excluded.position_seconds,
                duration_seconds = excluded.duration_seconds,
                updated_utc      = excluded.updated_utc
            """,
            ("@hash", fileHash),
            ("@pos", positionSeconds),
            ("@dur", durationSeconds));

    public void Clear(string fileHash)
        => _db.Execute("DELETE FROM resume_positions WHERE file_hash = @hash", ("@hash", fileHash));
}
