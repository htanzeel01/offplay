using OffPlay.Core.Settings;

namespace OffPlay.Core.Tests;

public class SettingsResolverTests
{
    [Fact]
    public void Defaults_match_the_plan_table()
    {
        var settings = new SettingsResolver().Resolve(null, null);

        Assert.False(settings.AutoSkipIntro);
        Assert.False(settings.AutoSkipCredits);
        Assert.False(settings.AutoSkipRecap); // opt-in, as the other auto-skips
        Assert.True(settings.AutoNext);
        Assert.Equal(10, settings.UpNextCountdownSeconds);
        Assert.Equal(3, settings.StillWatchingAfterNAutoPlays);
        Assert.False(settings.SkipIntroInFirstEpisodeOfSeason);
        Assert.False(settings.ContinueIntoNextSeasonFolder);
    }

    [Fact]
    public void Still_watching_prompt_is_off_unless_switched_on()
    {
        // Owner's requirement (Dec 6, 2026): a folder plays to its end unless the viewer stops it.
        var defaults = new PlayerSettings();
        Assert.False(defaults.StillWatchingPrompt);
        Assert.Equal(0, defaults.EffectiveStillWatchingAfter);

        var on = defaults with { StillWatchingPrompt = true };
        Assert.Equal(3, on.EffectiveStillWatchingAfter);

        Assert.Equal(5, (on with { StillWatchingAfterNAutoPlays = 5 }).EffectiveStillWatchingAfter);
        Assert.Equal(0, (on with { StillWatchingAfterNAutoPlays = -2 }).EffectiveStillWatchingAfter);
    }

    [Fact]
    public void Series_cannot_switch_the_still_watching_prompt()
    {
        var series = new PlayerSettings { StillWatchingPrompt = true };

        Assert.False(new SettingsResolver().Resolve(series, null).StillWatchingPrompt);
    }

    [Fact]
    public void Series_overrides_change_everything_except_still_watching()
    {
        var resolver = new SettingsResolver();
        var series = new PlayerSettings
        {
            AutoSkipIntro = true,
            AutoSkipCredits = true,
            AutoNext = false,
            UpNextCountdownSeconds = 15,
            SkipIntroInFirstEpisodeOfSeason = true,
            ContinueIntoNextSeasonFolder = true,
            StillWatchingAfterNAutoPlays = 99, // must be ignored — not series-settable per the plan matrix
        };

        var settings = resolver.Resolve(series, null);

        Assert.True(settings.AutoSkipIntro);
        Assert.True(settings.AutoSkipCredits);
        Assert.False(settings.AutoNext);
        Assert.Equal(15, settings.UpNextCountdownSeconds);
        Assert.True(settings.SkipIntroInFirstEpisodeOfSeason);
        Assert.True(settings.ContinueIntoNextSeasonFolder);
        Assert.Equal(3, settings.StillWatchingAfterNAutoPlays); // global default preserved
    }

    [Fact]
    public void Session_toggles_win_over_series_and_global()
    {
        var resolver = new SettingsResolver();
        var series = new PlayerSettings { AutoNext = true };

        var settings = resolver.Resolve(series, new SessionOverrides { AutoNext = false });

        Assert.False(settings.AutoNext);
    }

    [Fact]
    public void Session_leaves_series_values_alone_when_unset()
    {
        var resolver = new SettingsResolver();
        var series = new PlayerSettings { AutoSkipIntro = true };

        var settings = resolver.Resolve(series, new SessionOverrides());

        Assert.True(settings.AutoSkipIntro);
    }

    [Fact]
    public void Custom_global_defaults_are_respected()
    {
        var resolver = new SettingsResolver(new PlayerSettings { AutoNext = false, UpNextCountdownSeconds = 20 });

        var settings = resolver.Resolve(null, new SessionOverrides { AutoNext = true });

        Assert.True(settings.AutoNext);   // session override applied
        Assert.Equal(20, settings.UpNextCountdownSeconds);
    }
}
