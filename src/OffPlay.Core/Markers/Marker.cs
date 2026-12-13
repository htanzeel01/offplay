namespace OffPlay.Core.Markers;

/// <summary>Intro ("skip opening") or credits ("skip ending") section of one file.</summary>
public enum MarkerKind
{
    Intro,
    Credits,
}

/// <summary>
/// Where a marker came from — the plan's four tiers, cheapest/most reliable first.
/// Tier 1 embedded chapters, tier 2 manual marks and tier 3 fingerprint matches
/// may auto-skip (tier 3 only above a confidence threshold); tier 4 heuristics
/// get a manual button only.
/// </summary>
public enum MarkerSource
{
    EmbeddedChapter = 1,
    Manual = 2,
    AudioFingerprint = 3,
    BlackFrameSilence = 4,
}

/// <summary>
/// A known skip section for one file, keyed by the file's content hash
/// (plan: "Keyed by a file hash, not the path, so data survives renaming
/// or moving files").
/// </summary>
public sealed record Marker(
    string FileHash,
    MarkerKind Kind,
    MarkerSource Source,
    double StartSeconds,
    double EndSeconds,
    double? Confidence = null)
{
    /// <summary>Tier-3 guardrail (plan: "Only above a confidence threshold").</summary>
    public const double AutoSkipConfidenceThreshold = 0.9;

    /// <summary>
    /// Whether this marker is trusted enough for automatic skipping.
    /// Chapters and manual marks are trusted outright; fingerprint markers must
    /// beat the confidence threshold; black-frame/silence guesses never auto-skip.
    /// </summary>
    public bool IsTrustedForAutoSkip =>
        Source is MarkerSource.EmbeddedChapter or MarkerSource.Manual
        || (Source is MarkerSource.AudioFingerprint
            && (Confidence ?? 0) >= AutoSkipConfidenceThreshold);
}
