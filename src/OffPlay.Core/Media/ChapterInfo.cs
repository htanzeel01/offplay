namespace OffPlay.Core.Media;

/// <summary>One embedded chapter of a media file (e.g. an MKV chapter entry) — the plan's tier-1 skip-marker source.</summary>
public sealed record ChapterInfo(double TimeSeconds, string Title);
