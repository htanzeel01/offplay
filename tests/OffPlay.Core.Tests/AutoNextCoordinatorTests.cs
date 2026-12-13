using OffPlay.Core.Playback;

namespace OffPlay.Core.Tests;

public class AutoNextCoordinatorTests
{
    [Fact]
    public void No_next_episode_stops_cleanly()
    {
        var coordinator = new AutoNextCoordinator(stillWatchingAfterNAutoPlays: 3);

        Assert.Equal(AutoNextDecision.StopAtEnd, coordinator.OnEpisodeEnded(hasNextEpisode: false));
    }

    [Fact]
    public void Streak_below_the_limit_gets_a_countdown()
    {
        var coordinator = new AutoNextCoordinator(stillWatchingAfterNAutoPlays: 3);

        Assert.Equal(AutoNextDecision.AutoAdvanceCountdown, coordinator.OnEpisodeEnded(hasNextEpisode: true));
    }

    [Fact]
    public void Still_watching_prompt_appears_after_n_auto_plays()
    {
        var coordinator = new AutoNextCoordinator(stillWatchingAfterNAutoPlays: 3);

        // Episodes 1-3 roll over automatically…
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(AutoNextDecision.AutoAdvanceCountdown, coordinator.OnEpisodeEnded(true));
            coordinator.RegisterAutoPlay();
        }
        Assert.Equal(3, coordinator.ConsecutiveAutoPlays);

        // …episode 4 demands a human.
        Assert.Equal(AutoNextDecision.ShowStillWatchingPrompt, coordinator.OnEpisodeEnded(true));

        // Confirming presence proves the viewer is awake and resets the streak.
        coordinator.RegisterManualPlay();
        Assert.Equal(AutoNextDecision.AutoAdvanceCountdown, coordinator.OnEpisodeEnded(true));
    }

    [Fact]
    public void Opening_a_file_manually_resets_the_streak()
    {
        var coordinator = new AutoNextCoordinator(stillWatchingAfterNAutoPlays: 2);

        coordinator.RegisterAutoPlay();
        coordinator.RegisterAutoPlay();
        Assert.Equal(AutoNextDecision.ShowStillWatchingPrompt, coordinator.OnEpisodeEnded(true));

        coordinator.RegisterManualPlay();
        Assert.Equal(AutoNextDecision.AutoAdvanceCountdown, coordinator.OnEpisodeEnded(true));
    }

    [Fact]
    public void Prompt_disables_interpretation_for_zero()
    {
        var coordinator = new AutoNextCoordinator(stillWatchingAfterNAutoPlays: 0);

        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(AutoNextDecision.AutoAdvanceCountdown, coordinator.OnEpisodeEnded(true));
            coordinator.RegisterAutoPlay();
        }
    }
}
