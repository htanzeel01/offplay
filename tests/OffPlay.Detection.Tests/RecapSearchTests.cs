using OffPlay.Detection;

namespace OffPlay.Detection.Tests;

public class RecapSearchTests
{
    private const double Step = 1 / RecapFinder.SamplesPerSecond;

    private static ulong Picture(int number)
    {
        ulong x = (ulong)(number + 1) * 0x9E3779B97F4A7C15UL;
        x ^= x >> 31;
        x *= 0xBF58476D1CE4E5B9UL;
        x ^= x >> 29;
        return x;
    }

    private static List<FrameSignature> Frames(double start, int count, int firstPicture)
        => Enumerable.Range(0, count)
            .Select(i => new FrameSignature(start + (i * Step), Picture(firstPicture + i), Plain: false))
            .ToList();

    /// <summary>The previous episode after its intro: twenty minutes of its own pictures.</summary>
    private static List<FrameSignature> PreviousEpisode() => Frames(90, 2400, 100_000);

    /// <summary>Frames <paramref name="from"/> to <paramref name="from"/> + count of the previous episode, shown again at <paramref name="at"/>.</summary>
    private static IEnumerable<FrameSignature> Again(List<FrameSignature> previous, int from, int count, double at)
        => previous.Skip(from).Take(count).Select((frame, i) => frame with { Seconds = at + (i * Step) });

    [Fact]
    public void Previously_on_before_a_cold_open_and_the_intro_is_found()
    {
        var previous = PreviousEpisode();

        // "Previously on": three seconds of a card, 40 s of the previous episode; then a cold
        // open of new pictures, the intro at 120-150 s, and the episode.
        var head = Frames(0, 6, 0);
        head.AddRange(Again(previous, 900, 80, 3));
        head.AddRange(Frames(43, 154, 1000));
        head.AddRange(Frames(120, 60, 2000));   // the intro: new to this comparison
        head.AddRange(Frames(150, 600, 3000));

        RecapSpan? recap = RecapSearch.FindIn(head, previous, new EpisodeSections(120, 150, 1300));

        Assert.NotNull(recap);
        Assert.Equal(0, recap.Value.Start);     // the card belongs to it
        Assert.Equal(43, recap.Value.End, 1);
    }

    [Fact]
    public void A_recap_after_the_intro_is_found_as_before()
    {
        var previous = PreviousEpisode();
        var head = Frames(0, 180, 0);             // the intro, 0-90 s
        head.AddRange(Again(previous, 1200, 120, 90));
        head.AddRange(Frames(150, 500, 5000));

        RecapSpan? recap = RecapSearch.FindIn(head, previous, new EpisodeSections(0, 90, 1300));

        Assert.NotNull(recap);
        Assert.Equal(90, recap.Value.Start);
        Assert.Equal(150, recap.Value.End, 1);
    }

    [Fact]
    public void A_cold_open_of_new_pictures_is_no_recap()
    {
        var head = Frames(0, 240, 0);             // two minutes of cold open
        head.AddRange(Frames(120, 60, 2000));
        head.AddRange(Frames(150, 600, 3000));

        Assert.Null(RecapSearch.FindIn(head, PreviousEpisode(), new EpisodeSections(120, 150, 1300)));
    }

    [Fact]
    public void With_both_the_larger_stretch_wins()
    {
        var previous = PreviousEpisode();
        var head = Frames(0, 4, 0);
        head.AddRange(Again(previous, 300, 40, 2));      // 20 s before the intro
        head.AddRange(Frames(22, 76, 1000));
        head.AddRange(Frames(60, 60, 2000));             // intro 60-90 s
        head.AddRange(Again(previous, 1500, 100, 90));   // 50 s after it
        head.AddRange(Frames(140, 500, 3000));

        RecapSpan? recap = RecapSearch.FindIn(head, previous, new EpisodeSections(60, 90, 1300));

        Assert.NotNull(recap);
        Assert.Equal(90, recap.Value.Start);
        Assert.Equal(100, recap.Value.Frames);
    }

    [Fact]
    public void Sections_take_the_first_opening_in_five_minutes_and_the_first_credits()
    {
        var sections = EpisodeSections.From(
        [
            new OffPlay.Core.Markers.Marker("h", OffPlay.Core.Markers.MarkerKind.Credits, OffPlay.Core.Markers.MarkerSource.AudioFingerprint, 1300, 1390, 0.9),
            new OffPlay.Core.Markers.Marker("h", OffPlay.Core.Markers.MarkerKind.Intro, OffPlay.Core.Markers.MarkerSource.AudioFingerprint, 400, 490, 0.9),
            new OffPlay.Core.Markers.Marker("h", OffPlay.Core.Markers.MarkerKind.Intro, OffPlay.Core.Markers.MarkerSource.AudioFingerprint, 60, 150, 0.9),
        ]);

        Assert.Equal(new EpisodeSections(60, 150, 1300), sections);
    }
}
