using OffPlay.Core.Markers;

namespace OffPlay.Core.Tests;

public class MarkerSetTests
{
    private static readonly Marker ChapterIntro = new("h", MarkerKind.Intro, MarkerSource.EmbeddedChapter, 10, 90);
    private static readonly Marker ChapterCredits = new("h", MarkerKind.Credits, MarkerSource.EmbeddedChapter, 1800, 1900);
    private static readonly Marker ManualIntro = new("h", MarkerKind.Intro, MarkerSource.Manual, 20, 110);

    [Fact]
    public void Manual_marks_win_over_chapters_for_their_kind()
    {
        var composed = MarkerSet.Compose(new[] { ChapterIntro, ChapterCredits }, new[] { ManualIntro });

        Assert.Equal(2, composed.Count);
        Assert.Equal(MarkerSource.Manual, composed[0].Source);
        Assert.Equal(20, composed[0].StartSeconds);
        Assert.Equal(MarkerSource.EmbeddedChapter, composed[1].Source); // credits untouched
    }

    [Fact]
    public void Without_manual_marks_chapters_stand()
    {
        var composed = MarkerSet.Compose(new[] { ChapterIntro, ChapterCredits }, Array.Empty<Marker>());

        Assert.Equal(2, composed.Count);
        Assert.All(composed, m => Assert.Equal(MarkerSource.EmbeddedChapter, m.Source));
    }

    [Fact]
    public void Fingerprint_markers_are_the_last_resort_per_kind()
    {
        var fingerprintIntro = new Marker("h", MarkerKind.Intro, MarkerSource.AudioFingerprint, 5, 95, 0.9);

        // Chapters present → fingerprint stands down for that kind…
        var withChapters = MarkerSet.Compose(
            new[] { ChapterIntro }, new[] { fingerprintIntro }, Array.Empty<Marker>());
        Assert.Single(withChapters);
        Assert.Equal(MarkerSource.EmbeddedChapter, withChapters[0].Source);

        // …but a fingerprint fills the gap when nothing cheaper exists.
        var onlyFingerprint = MarkerSet.Compose(
            Array.Empty<Marker>(), new[] { fingerprintIntro }, Array.Empty<Marker>());
        Assert.Single(onlyFingerprint);
        Assert.Equal(MarkerSource.AudioFingerprint, onlyFingerprint[0].Source);
    }

    [Fact]
    public void Black_frame_hints_are_the_final_fallback_per_kind()
    {
        var blackTail = new Marker("h", MarkerKind.Credits, MarkerSource.BlackFrameSilence, 1500, 1700);
        var fingerprintCredits = new Marker("h", MarkerKind.Credits, MarkerSource.AudioFingerprint, 1500, 1600, 0.8);

        // Tier-3 present → tier-4 stands down for that kind…
        var withFingerprint = MarkerSet.Compose(
            Array.Empty<Marker>(), new[] { fingerprintCredits }, Array.Empty<Marker>(), new[] { blackTail });
        Assert.Single(withFingerprint);
        Assert.Equal(MarkerSource.AudioFingerprint, withFingerprint[0].Source);

        // …but tier-4 fills the gap for a kind nothing cheaper covers.
        var onlyTail = MarkerSet.Compose(
            new[] { ChapterIntro }, Array.Empty<Marker>(), Array.Empty<Marker>(), new[] { blackTail });
        Assert.Equal(2, onlyTail.Count);
        Assert.Equal(MarkerSource.EmbeddedChapter, onlyTail[0].Source); // intro kind untouched
        Assert.Equal(MarkerSource.BlackFrameSilence, onlyTail[1].Source); // credits filled by the tier-4 hint
    }
}
