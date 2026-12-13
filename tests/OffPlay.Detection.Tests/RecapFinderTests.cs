using OffPlay.Detection;

namespace OffPlay.Detection.Tests;

public class RecapFinderTests
{
    private const double Step = 1 / RecapFinder.SamplesPerSecond;

    /// <summary>A frame nothing else looks like: its bits come from its number.</summary>
    private static ulong Picture(int number)
    {
        ulong x = (ulong)(number + 1) * 0x9E3779B97F4A7C15UL;
        x ^= x >> 31;
        x *= 0xBF58476D1CE4E5B9UL;
        x ^= x >> 29;
        return x;
    }

    /// <summary>Frames from <paramref name="start"/> on, two a second, numbered from <paramref name="firstPicture"/>.</summary>
    private static List<FrameSignature> Frames(double start, int count, int firstPicture)
        => Enumerable.Range(0, count)
            .Select(i => new FrameSignature(start + (i * Step), Picture(firstPicture + i), Plain: false))
            .ToList();

    /// <summary>The previous episode: twenty minutes of its own pictures, numbered 100000 and up.</summary>
    private static List<FrameSignature> PreviousEpisode() => Frames(110, 2400, 100_000);

    [Fact]
    public void A_stretch_of_the_previous_episode_at_the_head_is_the_recap()
    {
        var previous = PreviousEpisode();

        // New pictures for five seconds, a minute taken from the middle of the previous episode,
        // then the episode itself.
        var head = Frames(110, 10, 0);
        head.AddRange(previous.Skip(1500).Take(120).Select((frame, i) => frame with { Seconds = 115 + (i * Step) }));
        head.AddRange(Frames(175, 250, 5000));

        RecapSpan? recap = RecapFinder.Find(head, previous, headStart: 110);

        Assert.NotNull(recap);
        Assert.Equal(110, recap.Value.Start);       // familiar frames begin near the top: the recap began at the top
        Assert.Equal(175, recap.Value.End, 1);
        Assert.Equal(120, recap.Value.Frames);
    }

    [Fact]
    public void Gaps_between_shots_and_slightly_different_frames_still_count()
    {
        var previous = PreviousEpisode();
        var head = Frames(110, 4, 0);

        // Three shots from different places, ten seconds of new narration frames between them,
        // and a few bits of every frame changed (another encode of the same picture).
        double at = 112;
        foreach (int from in new[] { 300, 1800, 900 })
        {
            foreach (FrameSignature frame in previous.Skip(from).Take(24))
            {
                head.Add(new FrameSignature(at, frame.Hash ^ 0b1011UL, Plain: false));
                at += Step;
            }

            head.AddRange(Frames(at, 20, 9000 + from));
            at += 10;
        }

        head.AddRange(Frames(at, 300, 20_000));

        RecapSpan? recap = RecapFinder.Find(head, previous, headStart: 110);

        Assert.NotNull(recap);
        Assert.Equal(110, recap.Value.Start);
        Assert.Equal(112 + 12 + 10 + 12 + 10 + 12, recap.Value.End, 1); // the end of the third shot
    }

    [Fact]
    public void An_episode_with_nothing_from_the_previous_one_has_no_recap()
    {
        Assert.Null(RecapFinder.Find(Frames(110, 600, 0), PreviousEpisode(), headStart: 110));
    }

    [Fact]
    public void A_few_familiar_frames_are_not_a_recap()
    {
        var previous = PreviousEpisode();
        var head = Frames(110, 600, 0);

        // One lone frame, and one short shot (four seconds): a flashback, or chance.
        head[40] = head[40] with { Hash = previous[700].Hash };
        for (int i = 0; i < 8; i++)
            head[200 + i] = head[200 + i] with { Hash = previous[1200 + i].Hash };

        Assert.Null(RecapFinder.Find(head, previous, headStart: 110));
    }

    [Fact]
    public void The_same_pictures_at_the_same_place_are_the_intro_not_a_recap()
    {
        // Neither intro is known, so both episodes are read from the start, and both open with
        // the same ninety seconds.
        var intro = Frames(0, 180, 50_000);
        var previous = intro.Concat(Frames(90, 2400, 100_000)).ToList();
        var head = intro.Concat(Frames(90, 420, 0)).ToList();

        Assert.Null(RecapFinder.Find(head, previous, headStart: 0));
    }

    [Fact]
    public void A_recap_after_an_unknown_intro_is_found_where_it_is()
    {
        var intro = Frames(0, 180, 50_000);
        var previous = intro.Concat(Frames(90, 2400, 100_000)).ToList();

        var head = intro.ToList();
        head.AddRange(previous.Skip(180 + 2000).Take(100).Select((frame, i) => frame with { Seconds = 90 + (i * Step) }));
        head.AddRange(Frames(140, 320, 0));

        RecapSpan? recap = RecapFinder.Find(head, previous, headStart: 0);

        Assert.NotNull(recap);
        Assert.Equal(90, recap.Value.Start, 1);     // not from the top: the intro lies before it
        Assert.Equal(140, recap.Value.End, 1);
    }

    [Fact]
    public void Straight_after_a_known_intro_the_recap_begins_where_the_intro_ends()
    {
        var previous = PreviousEpisode();

        // Forty seconds the previous episode never showed, then forty it did.
        var head = Frames(110, 80, 0);
        head.AddRange(previous.Skip(900).Take(80).Select((frame, i) => frame with { Seconds = 150 + (i * Step) }));
        head.AddRange(Frames(190, 300, 5000));

        Assert.Equal(150, RecapFinder.Find(head, previous, headStart: 110)!.Value.Start);
        Assert.Equal(110, RecapFinder.Find(head, previous, headStart: 110, afterIntro: true)!.Value.Start);
        Assert.Equal(190, RecapFinder.Find(head, previous, headStart: 110, afterIntro: true)!.Value.End, 1);
    }

    [Fact]
    public void Minutes_of_familiar_frames_are_not_a_recap()
    {
        var previous = PreviousEpisode();

        // The head is the previous episode over again (a clip episode, or a copy of the file),
        // shifted so that it is not simply "the same place".
        var head = previous.Skip(400).Take(600).Select((frame, i) => frame with { Seconds = 110 + (i * Step) }).ToList();

        Assert.Null(RecapFinder.Find(head, previous, headStart: 110));
    }

    [Fact]
    public void Plain_frames_match_nothing()
    {
        var previous = PreviousEpisode().Select(frame => frame with { Hash = 0, Plain = true }).ToList();
        var head = Frames(110, 600, 0).Select(frame => frame with { Hash = 0, Plain = true }).ToList();

        Assert.Null(RecapFinder.Find(head, previous, headStart: 110));
    }

    [Fact]
    public void Raw_frames_become_signatures_with_their_times()
    {
        const int size = RecapFinder.FrameWidth * RecapFinder.FrameHeight;
        byte[] raw = new byte[size * 3];

        // Frame 0: every pixel brighter than the one to its left. Frame 1: flat grey. Frame 2: the reverse of frame 0.
        for (int y = 0; y < RecapFinder.FrameHeight; y++)
        {
            for (int x = 0; x < RecapFinder.FrameWidth; x++)
            {
                raw[(y * RecapFinder.FrameWidth) + x] = (byte)(x * 25);
                raw[size + (y * RecapFinder.FrameWidth) + x] = 128;
                raw[(2 * size) + (y * RecapFinder.FrameWidth) + x] = (byte)(200 - (x * 25));
            }
        }

        var frames = RecapFinder.Read(raw, startSeconds: 110.5);

        Assert.Equal(3, frames.Count);
        Assert.Equal(ulong.MaxValue, frames[0].Hash);
        Assert.False(frames[0].Plain);
        Assert.True(frames[1].Plain);
        Assert.Equal(0UL, frames[2].Hash);
        Assert.Equal(110.5, frames[0].Seconds);
        Assert.Equal(111.5, frames[2].Seconds);
    }
}
