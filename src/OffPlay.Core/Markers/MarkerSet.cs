namespace OffPlay.Core.Markers;

/// <summary>
/// Combines markers from multiple sources for one playback. Plan tier 2 says a
/// manual mark is made once per series — when the user bothered to mark a
/// section, their mark replaces the cheaper tier-1 chapter marker for that
/// kind; otherwise the embedded chapters stand.
/// </summary>
public static class MarkerSet
{
    /// <summary>Manual (tier-2) marks win over chapters, over fingerprint guesses, over black-frame hints (tier 4).</summary>
    public static IReadOnlyList<Marker> Compose(
        IReadOnlyList<Marker> chapters,
        IReadOnlyList<Marker> fingerprints,
        IReadOnlyList<Marker> manual,
        IReadOnlyList<Marker> blackSilence)
    {
        var result = new List<Marker>();

        foreach (MarkerKind kind in Enum.GetValues<MarkerKind>())
        {
            var manualForKind = manual.Where(m => m.Kind == kind).ToList();
            if (manualForKind.Count > 0)
            {
                result.AddRange(manualForKind);
                continue;
            }

            var chapterForKind = chapters.Where(m => m.Kind == kind).ToList();
            if (chapterForKind.Count > 0)
            {
                result.AddRange(chapterForKind);
                continue;
            }

            var fingerprintForKind = fingerprints.Where(m => m.Kind == kind).ToList();
            if (fingerprintForKind.Count > 0)
            {
                result.AddRange(fingerprintForKind);
                continue;
            }

            result.AddRange(blackSilence.Where(m => m.Kind == kind));
        }

        return result;
    }

    public static IReadOnlyList<Marker> Compose(IReadOnlyList<Marker> chapters, IReadOnlyList<Marker> fingerprints, IReadOnlyList<Marker> manual)
        => Compose(chapters, fingerprints, manual, Array.Empty<Marker>());

    public static IReadOnlyList<Marker> Compose(IReadOnlyList<Marker> embedded, IReadOnlyList<Marker> manual)
        => Compose(embedded, Array.Empty<Marker>(), manual);
}
