using OffPlay.Core.Markers;

namespace OffPlay.Detection.Tests;

public class SectionConsensusTests
{
    [Fact]
    public void No_opinions_no_section()
    {
        Assert.Null(SectionConsensus.Resolve([]));
    }

    [Fact]
    public void Two_neighbours_that_agree_are_trusted_for_auto_skip()
    {
        var section = SectionConsensus.Resolve(
        [
            new SectionCandidate(0, 109.5, 0.99),
            new SectionCandidate(0, 110.1, 0.98),
        ]);

        Assert.NotNull(section);
        Assert.Equal(2, section!.Votes);
        Assert.True(section.Confidence >= Marker.AutoSkipConfidenceThreshold);
        Assert.Equal(0, section.StartSeconds);
        Assert.Equal(109.5, section.EndSeconds); // of two opinions, the earlier end
    }

    [Fact]
    public void One_neighbour_alone_gets_a_button_only()
    {
        var section = SectionConsensus.Resolve([new SectionCandidate(0, 109.5, 1.0)]);

        Assert.NotNull(section);
        Assert.Equal(1, section!.Votes);
        Assert.True(section.Confidence < Marker.AutoSkipConfidenceThreshold);
        Assert.True(section.Confidence <= SectionConsensus.UnconfirmedCeiling);
    }

    [Fact]
    public void The_majority_outvotes_a_neighbour_that_disagrees()
    {
        // Three neighbours hear the opening end near 110 s; one, whose own opening differs, at 105 s.
        var section = SectionConsensus.Resolve(
        [
            new SectionCandidate(0, 110.7, 0.99),
            new SectionCandidate(0, 105.3, 0.98),
            new SectionCandidate(0, 110.0, 1.0),
            new SectionCandidate(0, 109.6, 0.99),
        ]);

        Assert.NotNull(section);
        Assert.Equal(3, section!.Votes);
        Assert.Equal(110.0, section.EndSeconds); // the middle of the three
    }

    [Fact]
    public void Opinions_that_all_disagree_leave_a_button_only()
    {
        var section = SectionConsensus.Resolve(
        [
            new SectionCandidate(0, 60, 0.95),
            new SectionCandidate(30, 100, 0.99),
        ]);

        Assert.NotNull(section);
        Assert.Equal(1, section!.Votes);
        Assert.Equal(30, section.StartSeconds); // the more alike of the two
        Assert.True(section.Confidence < Marker.AutoSkipConfidenceThreshold);
    }

    [Fact]
    public void An_overlong_section_is_never_trusted_even_when_confirmed()
    {
        var section = SectionConsensus.Resolve(
        [
            new SectionCandidate(0, 200, 1.0, Overlong: true),
            new SectionCandidate(0, 200.4, 1.0, Overlong: true),
        ]);

        Assert.NotNull(section);
        Assert.True(section!.Confidence <= SectionConsensus.OverlongCeiling);
    }

    [Fact]
    public void Credits_close_to_the_end_run_to_the_end_of_the_file()
    {
        var agreed = new ConsensusSection(1355.2, 1447.3, 1.0, 4);

        Marker marker = DetectionService.ToMarker("h", MarkerKind.Credits, agreed, durationSeconds: 1453.5);

        Assert.Equal(1355.2, marker.StartSeconds);
        Assert.Equal(1453.5, marker.EndSeconds);
        Assert.Equal(MarkerSource.AudioFingerprint, marker.Source);
        Assert.True(marker.IsTrustedForAutoSkip);
    }

    [Fact]
    public void Credits_followed_by_a_preview_keep_their_own_end()
    {
        var agreed = new ConsensusSection(1200, 1290, 1.0, 4);

        Marker marker = DetectionService.ToMarker("h", MarkerKind.Credits, agreed, durationSeconds: 1380);

        Assert.Equal(1290, marker.EndSeconds); // 90 s of preview follow: Skip Credits lands on it
    }

    [Fact]
    public void A_short_preview_after_the_credits_is_not_taken_for_credits()
    {
        // Dr. Stone: an 18-second next-episode preview after the ending (measured Dec 7, 2026).
        var agreed = new ConsensusSection(1335.8, 1441.1, 1.0, 4);

        Marker marker = DetectionService.ToMarker("h", MarkerKind.Credits, agreed, durationSeconds: 1459.2);

        Assert.Equal(1441.1, marker.EndSeconds);
    }

    [Fact]
    public void An_intro_that_begins_within_two_seconds_begins_at_the_start()
    {
        Marker marker = DetectionService.ToMarker("h", MarkerKind.Intro, new ConsensusSection(1.4, 90, 0.95, 2), 1400);

        Assert.Equal(0, marker.StartSeconds);
        Assert.Equal(90, marker.EndSeconds);
    }

    [Theory]
    [InlineData(5, 0, new[] { 0, 1, 2, 3, 4 })]
    [InlineData(5, 2, new[] { 2, 3, 1, 4, 0 })]
    [InlineData(5, 4, new[] { 4, 3, 2, 1, 0 })]
    [InlineData(3, 9, new[] { 2, 1, 0 })]
    [InlineData(0, 0, new int[0])]
    public void Analysis_starts_at_the_watched_episode_and_moves_outward(int count, int start, int[] expected)
    {
        Assert.Equal(expected, DetectionService.PriorityOrder(count, start));
    }
}
