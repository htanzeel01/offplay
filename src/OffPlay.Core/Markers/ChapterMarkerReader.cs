using System.Text.RegularExpressions;
using OffPlay.Core.Media;

namespace OffPlay.Core.Markers;

/// <summary>
/// Builds skip markers from embedded file chapters — the plan's marker tier 1:
/// "MKV chapters named Opening, OP, ED or Credits" (auto-skip allowed).
/// A chapter's end is the next chapter's start time.
/// </summary>
public static class ChapterMarkerReader
{
    private static readonly Regex IntroTitle = new(
        @"^(?:opening|intro|op)[\s._-]*(?:v?\d+)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex CreditsTitle = new(
        @"^(?:credits|ed|ending|outro)[\s._-]*(?:v?\d+)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>Classifies a chapter title; null when it is not a skip section.</summary>
    public static MarkerKind? Classify(string title)
    {
        string normalized = title.Trim();
        if (normalized.Length == 0)
            return null;

        if (IntroTitle.IsMatch(normalized))
            return MarkerKind.Intro;

        if (CreditsTitle.IsMatch(normalized))
            return MarkerKind.Credits;

        return null;
    }

    /// <summary>Derives markers from chapters; a marker runs from its chapter to the next chapter.</summary>
    public static IReadOnlyList<Marker> ReadMarkers(string fileHash, IReadOnlyList<ChapterInfo> chapters)
    {
        var markers = new List<Marker>();

        for (int i = 0; i < chapters.Count; i++)
        {
            var kind = Classify(chapters[i].Title);
            if (kind is null)
                continue;

            double start = chapters[i].TimeSeconds;
            bool last = i + 1 >= chapters.Count;
            double end = last ? start : chapters[i + 1].TimeSeconds; // last chapter: patched later with duration

            // A chapter with no length (a template left in an episode without an opening), or an
            // opening as the file's final chapter, is not a section: taken as one it would run to
            // the end of the file and be skipped over the whole episode.
            if (!last && end <= start)
                continue;
            if (last && kind == MarkerKind.Intro)
                continue;

            markers.Add(new Marker(fileHash, kind.Value, MarkerSource.EmbeddedChapter, start, end));
        }

        return markers;
    }

    /// <summary>
    /// A credits chapter that is the file's final chapter has no "next chapter" time — its end
    /// is the file itself. Call this once the duration is known.
    /// </summary>
    public static IReadOnlyList<Marker> WithDuration(IReadOnlyList<Marker> markers, double durationSeconds)
        => markers
            .Select(m => m.EndSeconds <= m.StartSeconds && durationSeconds > m.StartSeconds
                ? m with { EndSeconds = durationSeconds }
                : m)
            .ToList();
}
