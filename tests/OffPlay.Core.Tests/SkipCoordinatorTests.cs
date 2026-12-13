using OffPlay.Core.Markers;
using OffPlay.Core.Playback;

namespace OffPlay.Core.Tests;

public class SkipCoordinatorTests
{
    private static readonly Marker Intro = new("h", MarkerKind.Intro, MarkerSource.EmbeddedChapter, 10, 100);
    private static readonly Marker Credits = new("h", MarkerKind.Credits, MarkerSource.EmbeddedChapter, 1800, 1900);
    private static readonly Marker Guess = new("h", MarkerKind.Intro, MarkerSource.BlackFrameSilence, 20, 90);
    private static readonly Marker WeakFingerprint = new("h", MarkerKind.Intro, MarkerSource.AudioFingerprint, 30, 120, Confidence: 0.5);
    private static readonly Marker StrongFingerprint = new("h", MarkerKind.Intro, MarkerSource.AudioFingerprint, 5, 95, Confidence: 0.99);

    private static SkipCoordinator Coordinator(
        SkipOptions? options = null,
        bool firstEpisode = false,
        IReadOnlyList<Marker>? markers = null)
        => new(
            markers ?? new[] { Intro, Credits },
            options ?? new SkipOptions(AutoSkipIntro: true, AutoSkipCredits: true, SkipIntroInFirstEpisodeOfSeason: false),
            firstEpisode);

    [Fact]
    public void Trusted_intro_auto_skips_inside_its_section()
    {
        var coordinator = Coordinator();

        Assert.Null(coordinator.EvaluateAutoSkip(5)); // before the intro
        Assert.Same(Intro, coordinator.EvaluateAutoSkip(50));
        Assert.Null(coordinator.EvaluateAutoSkip(150)); // after
    }

    [Fact]
    public void No_last_second_skips()
    {
        var coordinator = Coordinator();

        Assert.Null(coordinator.EvaluateAutoSkip(99.5)); // within MarginSeconds of the end
    }

    [Fact]
    public void Untrusted_sources_get_a_button_not_an_auto_skip()
    {
        var coordinator = Coordinator(markers: new[] { Guess, WeakFingerprint });

        Assert.NotNull(coordinator.MarkerAt(50)); // button shows for tier-4 guesses and weak fingerprints
        Assert.Null(coordinator.EvaluateAutoSkip(50));
    }

    [Fact]
    public void Fingerprint_auto_skip_requires_confidence_threshold()
    {
        var coordinator = Coordinator(markers: new[] { StrongFingerprint });

        Assert.Same(StrongFingerprint, coordinator.EvaluateAutoSkip(10));
    }

    [Fact]
    public void Settings_off_disables_auto_skip_but_not_the_button()
    {
        var coordinator = Coordinator(new SkipOptions(AutoSkipIntro: false, AutoSkipCredits: false, SkipIntroInFirstEpisodeOfSeason: false));

        Assert.Null(coordinator.EvaluateAutoSkip(50));
        Assert.NotNull(coordinator.MarkerAt(50)); // the Skip button still appears (plan Phase 2 feature 1)
        Assert.NotNull(coordinator.MarkerAt(1850)); // including for credits
    }

    [Fact]
    public void Skipped_once_never_skips_again_after_seek_back()
    {
        var coordinator = Coordinator();

        Assert.NotNull(coordinator.EvaluateAutoSkip(50));
        coordinator.MarkAutoSkipped(Intro);

        Assert.Null(coordinator.EvaluateAutoSkip(50)); // the user flew back in deliberately
        Assert.NotNull(coordinator.MarkerAt(50)); // …but the manual button remains available
    }

    [Fact]
    public void First_episode_rule_blocks_intro_auto_skip_when_setting_off()
    {
        var coordinator = Coordinator(firstEpisode: true);

        Assert.Null(coordinator.EvaluateAutoSkip(50));
        Assert.Equal(Intro, coordinator.MarkerAt(50)); // button remains
    }

    [Fact]
    public void First_episode_rule_respects_the_opt_in_setting()
    {
        var coordinator = Coordinator(
            new SkipOptions(AutoSkipIntro: true, AutoSkipCredits: true, SkipIntroInFirstEpisodeOfSeason: true),
            firstEpisode: true);

        Assert.NotNull(coordinator.EvaluateAutoSkip(50));
    }

    [Fact]
    public void Credits_auto_skip_follows_its_own_setting()
    {
        var coordinator = Coordinator(new SkipOptions(AutoSkipIntro: true, AutoSkipCredits: false, SkipIntroInFirstEpisodeOfSeason: false));

        Assert.Null(coordinator.EvaluateAutoSkip(1850));
        Assert.Equal(Credits, coordinator.MarkerAt(1850));
    }

    [Fact]
    public void Intro_marked_skipped_leaves_credits_skippable()
    {
        var coordinator = Coordinator();

        coordinator.MarkAutoSkipped(coordinator.EvaluateAutoSkip(50)!);

        Assert.Same(Credits, coordinator.EvaluateAutoSkip(1850)); // independent sections
    }
}
