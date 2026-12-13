using OffPlay.Core.Library;

namespace OffPlay.Core.Tests;

/// <summary>"Continue watching": where a series is picked up again.</summary>
public sealed class LibraryProgressTests
{
    private const double Length = 1440;

    private static EpisodeProgress Unseen(int number)
        => new($@"D:\Show\Show - {number:00}.mkv", $"Show - {number:00}.mkv", @"D:\Show", "", null, 0, 0, null);

    private static EpisodeProgress Watched(int number, string when)
        => Unseen(number) with { WatchedUtc = when };

    private static EpisodeProgress Stopped(int number, double at, string when)
        => Unseen(number) with { ResumeSeconds = at, DurationSeconds = Length, ResumeUtc = when };

    [Fact]
    public void A_series_never_started_has_nothing_to_continue_and_plays_from_its_first_episode()
    {
        var series = new SeriesProgress(@"D:\Show", "Show", null, [Unseen(1), Unseen(2)]);

        Assert.Null(series.Continue);
        Assert.Equal("Show - 01.mkv", series.PlayPoint?.Episode.FileName);
        Assert.False(series.PlayPoint?.Resumes);
        Assert.Null(series.LastActivityUtc);
    }

    [Fact]
    public void An_episode_stopped_part_way_is_resumed()
    {
        var point = LibraryProgress.ContinuePointOf([Watched(1, "2026-12-01 20:00:00"), Stopped(2, 600, "2026-12-01 20:30:00"), Unseen(3)]);

        Assert.Equal("Show - 02.mkv", point?.Episode.FileName);
        Assert.True(point?.Resumes);
    }

    [Fact]
    public void An_episode_left_in_its_first_seconds_is_not_stepped_over()
    {
        // Up next started episode 2, and the viewer closed the player two seconds in.
        var point = LibraryProgress.ContinuePointOf([Watched(1, "2026-12-01 20:00:00"), Stopped(2, 2, "2026-12-01 20:00:05"), Unseen(3)]);

        Assert.Equal("Show - 02.mkv", point?.Episode.FileName);
        Assert.False(point?.Resumes);
    }

    [Fact]
    public void After_a_finished_episode_comes_the_next_one_from_its_start()
    {
        var point = LibraryProgress.ContinuePointOf([Watched(1, "2026-12-01 20:00:00"), Watched(2, "2026-12-01 20:30:00"), Unseen(3)]);

        Assert.Equal("Show - 03.mkv", point?.Episode.FileName);
        Assert.False(point?.Resumes);
    }

    [Fact]
    public void The_most_recent_activity_decides_not_the_furthest_episode()
    {
        // Episode 5 was left part-way last week; yesterday the viewer went back and finished episode 2.
        var point = LibraryProgress.ContinuePointOf(
        [
            Watched(1, "2026-11-20 20:00:00"), Watched(2, "2026-12-05 21:00:00"), Watched(3, "2026-11-21 20:00:00"),
            Unseen(4), Stopped(5, 300, "2026-11-28 20:00:00"),
        ]);

        Assert.Equal("Show - 04.mkv", point?.Episode.FileName);
    }

    [Fact]
    public void Watched_episodes_after_the_last_one_touched_are_stepped_over()
    {
        var point = LibraryProgress.ContinuePointOf(
            [Watched(1, "2026-12-05 21:00:00"), Watched(2, "2026-11-01 20:00:00"), Watched(3, "2026-11-02 20:00:00"), Unseen(4)]);

        Assert.Equal("Show - 04.mkv", point?.Episode.FileName);
    }

    [Fact]
    public void A_series_watched_to_the_end_has_nothing_to_continue()
    {
        var series = new SeriesProgress(@"D:\Show", "Show", null, [Watched(1, "2026-12-01 20:00:00"), Watched(2, "2026-12-01 20:30:00")]);

        Assert.Null(series.Continue);
        Assert.True(series.Finished);
        Assert.Equal(2, series.WatchedCount);
        Assert.Equal("2026-12-01 20:30:00", series.LastActivityUtc);
    }

    [Fact]
    public void Finishing_the_last_season_does_not_lead_into_the_extras()
    {
        var special = Unseen(3) with { IsExtras = true };
        var series = new SeriesProgress(@"D:\Show", "Show", null, [Watched(1, "2026-12-01 20:00:00"), Watched(2, "2026-12-01 20:30:00"), special]);

        Assert.Null(series.Continue);
        Assert.True(series.Finished);
    }

    [Fact]
    public void A_viewer_who_is_in_the_extras_continues_through_them()
    {
        var first = Watched(3, "2026-12-02 20:00:00") with { IsExtras = true };
        var second = Unseen(4) with { IsExtras = true };

        var point = LibraryProgress.ContinuePointOf([Watched(1, "2026-12-01 20:00:00"), Watched(2, "2026-12-01 20:30:00"), first, second]);

        Assert.Equal("Show - 04.mkv", point?.Episode.FileName);
    }

    [Fact]
    public void Watching_a_finished_episode_again_resumes_it()
    {
        var again = Watched(1, "2026-12-01 20:00:00") with { ResumeSeconds = 400, DurationSeconds = Length, ResumeUtc = "2026-12-06 19:00:00" };

        var point = LibraryProgress.ContinuePointOf([again, Unseen(2)]);

        Assert.Equal("Show - 01.mkv", point?.Episode.FileName);
        Assert.True(point?.Resumes);
    }

    [Fact]
    public void A_position_in_the_first_seconds_or_at_the_very_end_is_not_in_progress()
    {
        Assert.False(Stopped(1, 3, "2026-12-01 20:00:00").InProgress);
        Assert.False(Stopped(1, Length * 0.97, "2026-12-01 20:00:00").InProgress);
        Assert.True(Stopped(1, 600, "2026-12-01 20:00:00").InProgress);
        Assert.Equal(600 / Length, Stopped(1, 600, "2026-12-01 20:00:00").Fraction, 3);
        Assert.Equal(Length - 600, Stopped(1, 600, "2026-12-01 20:00:00").RemainingSeconds, 3);
    }

    [Fact]
    public void Episodes_group_into_their_seasons_in_order()
    {
        var series = new SeriesProgress(@"D:\Show", "Show", null,
        [
            Unseen(1) with { SeasonPath = @"D:\Show\Season 1", SeasonName = "Season 1" },
            Unseen(2) with { SeasonPath = @"D:\Show\Season 1", SeasonName = "Season 1" },
            Unseen(3) with { SeasonPath = @"D:\Show\Season 2", SeasonName = "Season 2" },
        ]);

        Assert.Equal(["Season 1", "Season 2"], series.Seasons.Select(season => season.Name));
        Assert.Equal([2, 1], series.Seasons.Select(season => season.Episodes.Count));
    }
}
