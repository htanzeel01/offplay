using OffPlay.Core.Markers;
using OffPlay.Core.Media;

namespace OffPlay.Core.Tests;

public class ChapterMarkerReaderTests
{
    private static readonly ChapterInfo[] Chapters =
    [
        new(0, "Cold Open"),
        new(12.5, "Opening"),
        new(122, "Part A"),
        new(620, "Part B"),
        new(1290, "Ending"),
        new(1340, "Preview"),
    ];

    private static IReadOnlyList<Marker> Read()
        => ChapterMarkerReader.ReadMarkers("hash-1", Chapters);

    [Fact]
    public void Detects_the_plan_title_vocabulary()
    {
        // Plan tier 1: "MKV chapters named Opening, OP, ED or Credits".
        Assert.Equal(MarkerKind.Intro, ChapterMarkerReader.Classify("Opening"));
        Assert.Equal(MarkerKind.Intro, ChapterMarkerReader.Classify("opening 1"));
        Assert.Equal(MarkerKind.Intro, ChapterMarkerReader.Classify("OP"));
        Assert.Equal(MarkerKind.Intro, ChapterMarkerReader.Classify("op 2"));
        Assert.Equal(MarkerKind.Intro, ChapterMarkerReader.Classify("Intro"));
        Assert.Equal(MarkerKind.Credits, ChapterMarkerReader.Classify("ED"));
        Assert.Equal(MarkerKind.Credits, ChapterMarkerReader.Classify("ed3"));
        Assert.Equal(MarkerKind.Credits, ChapterMarkerReader.Classify("Credits"));
        Assert.Equal(MarkerKind.Credits, ChapterMarkerReader.Classify("Outro v2"));
        Assert.Equal(MarkerKind.Credits, ChapterMarkerReader.Classify("Ending"));

        Assert.Null(ChapterMarkerReader.Classify("Part A"));
        Assert.Null(ChapterMarkerReader.Classify("Cold Open"));
        Assert.Null(ChapterMarkerReader.Classify("Preview"));
        Assert.Null(ChapterMarkerReader.Classify("TOP GUN")); // word-boundary safety
    }

    [Fact]
    public void Markers_span_from_chapter_to_next_chapter()
    {
        var markers = Read();

        Assert.Equal(2, markers.Count);

        var intro = markers[0];
        Assert.Equal(MarkerKind.Intro, intro.Kind);
        Assert.Equal(12.5, intro.StartSeconds);
        Assert.Equal(122, intro.EndSeconds); // ends at "Part A"
        Assert.Equal(MarkerSource.EmbeddedChapter, intro.Source);

        var credits = markers[1];
        Assert.Equal(MarkerKind.Credits, credits.Kind);
        Assert.Equal(1290, credits.StartSeconds);
        Assert.Equal(1340, credits.EndSeconds); // ends at "Preview"
    }

    [Fact]
    public void Final_chapter_marker_await_duration_patch()
    {
        var markers = ChapterMarkerReader.ReadMarkers("hash-2",
        [
            new ChapterInfo(2000, "Credits"), // last chapter
        ]);

        Assert.Equal(2000, markers[0].StartSeconds);
        Assert.Equal(0, markers[0].EndSeconds.CompareTo(markers[0].StartSeconds)); // no end yet

        var patched = ChapterMarkerReader.WithDuration(markers, durationSeconds: 2100);
        Assert.Equal(2100, patched[0].EndSeconds);
    }

    [Fact]
    public void A_chapter_with_no_length_is_not_a_section()
    {
        // A template left in an episode without an opening: "Opening" and "Part A" both at 0:00.
        var markers = ChapterMarkerReader.ReadMarkers("hash-3",
        [
            new ChapterInfo(0, "Opening"),
            new ChapterInfo(0, "Part A"),
            new ChapterInfo(1300, "Ending"),
        ]);

        var patched = ChapterMarkerReader.WithDuration(markers, durationSeconds: 1420);
        var only = Assert.Single(patched);
        Assert.Equal(MarkerKind.Credits, only.Kind);
        Assert.Equal(1420, only.EndSeconds);
    }

    [Fact]
    public void An_opening_as_the_last_chapter_does_not_run_to_the_end_of_the_file()
    {
        var markers = ChapterMarkerReader.ReadMarkers("hash-4",
        [
            new ChapterInfo(0, "Part A"),
            new ChapterInfo(30, "OP"),
        ]);

        Assert.Empty(ChapterMarkerReader.WithDuration(markers, durationSeconds: 1420));
    }

    [Fact]
    public void Chapter_titles_match_whatever_the_language_of_Windows()
    {
        var turkish = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = turkish;
            Assert.Equal(MarkerKind.Intro, ChapterMarkerReader.Classify("INTRO"));
            Assert.Equal(MarkerKind.Credits, ChapterMarkerReader.Classify("ENDING"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Chapter_markers_are_trusted_for_auto_skip()
    {
        Assert.All(Read(), marker => Assert.True(marker.IsTrustedForAutoSkip));
    }
}
