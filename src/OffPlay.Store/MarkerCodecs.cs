using OffPlay.Core.Markers;

namespace OffPlay.Store;

/// <summary>Marker kind/source ↔ SQLite text values — single source of truth for both marker tables.</summary>
internal static class MarkerCodecs
{
    public static string KindToString(MarkerKind kind)
        => kind switch
        {
            MarkerKind.Intro => "intro",
            MarkerKind.Credits => "credits",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    public static MarkerKind ParseKind(string value)
        => value switch
        {
            "intro" => MarkerKind.Intro,
            "credits" => MarkerKind.Credits,
            _ => throw new InvalidOperationException($"Unknown marker kind '{value}'."),
        };

    public static string SourceToString(MarkerSource source)
        => source switch
        {
            MarkerSource.EmbeddedChapter => "embedded_chapter",
            MarkerSource.Manual => "manual",
            MarkerSource.AudioFingerprint => "audio_fingerprint",
            MarkerSource.BlackFrameSilence => "black_frame",
            _ => throw new ArgumentOutOfRangeException(nameof(source)),
        };

    public static MarkerSource ParseSource(string value)
        => value switch
        {
            "embedded_chapter" => MarkerSource.EmbeddedChapter,
            "manual" => MarkerSource.Manual,
            "audio_fingerprint" => MarkerSource.AudioFingerprint,
            "black_frame" => MarkerSource.BlackFrameSilence,
            _ => throw new InvalidOperationException($"Unknown marker source '{value}'."),
        };
}
