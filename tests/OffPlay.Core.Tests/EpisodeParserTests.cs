using OffPlay.Core.Playlists;

namespace OffPlay.Core.Tests;

public class EpisodeParserTests
{
    private readonly EpisodeParser _parser = new();

    [Theory]
    [InlineData("Show S01E02.mkv", 1, 2)]
    [InlineData("show s01e02.mkv", 1, 2)]
    [InlineData("Show.S01E05.720p.x265.mkv", 1, 5)]
    [InlineData("Some Show S02E01 1080p.mkv", 2, 1)]
    [InlineData("Farscape 1x03 - Title.mkv", 1, 3)]
    [InlineData("Babylon 5 2x22.mkv", 2, 22)]
    [InlineData("Show - 02 - Pilot.mkv", null, 2)]
    [InlineData("[Subs] Show - 007 [1080p].mkv", null, 7)]
    [InlineData("Episode 10.mp4", null, 10)]
    [InlineData("ep12 The Finale.mkv", null, 12)]
    [InlineData("Show E07.mkv", null, 7)]
    [InlineData("Doctor Who 2005 S01E01.mkv", 1, 1)]
    [InlineData("S01-E02 Something dark.mkv", 1, 2)]
    [InlineData("my show s03e04e5.mkv", 3, 4)] // a double episode sorts by its first number
    public void Recognises_patterns(string fileName, int? season, int? episode)
    {
        var info = _parser.Parse(fileName);
        Assert.Equal(season, info.Season);
        Assert.Equal(episode, info.Episode);
    }

    [Theory]
    [InlineData("Cool Video 1080p.mkv")]        // resolution is not an episode
    [InlineData("Cool Video 720p HEVC.mkv")]    // even without a unit suffix
    [InlineData("Show [2160].mkv")]             // resolution in brackets
    [InlineData("Summer 2023 Special.mkv")]     // years are not episodes
    [InlineData("Behind the x264 Code.mkv")]   // codec string stays inert
    [InlineData("A Movie.mkv")]                // no digits at all
    [InlineData("Clip 23.976fps.mkv")]         // frame rate
    [InlineData("Clip 29.97 fps 1080p.mkv")]   // frame rate with a space
    [InlineData("Trailer 60 fps.mkv")]         // frame rate
    [InlineData("Show [720].mkv")]             // bracketed resolution without a unit
    [InlineData("A Movie - 2019.mkv")]         // a year after a dash is not an episode
    public void Ignores_false_positives(string fileName)
    {
        var info = _parser.Parse(fileName);
        Assert.False(info.IsParsed);
    }

    // Episode numbers that happen to equal a frame rate or a resolution (QA defect D-07).
    [Theory]
    [InlineData("Show - 23 - Title.mkv", 23)]
    [InlineData("[Group] Show - 24 [720p].mkv", 24)]
    [InlineData("Show - 25.mkv", 25)]
    [InlineData("Show 29.mkv", 29)]
    [InlineData("Show.30.mkv", 30)]
    [InlineData("Show - 50 [1080p][HEVC].mkv", 50)]
    [InlineData("Show - 59 - Title.mkv", 59)]
    [InlineData("Show - 60 - Title.mkv", 60)]
    [InlineData("Show - 120 - Title.mkv", 120)]
    [InlineData("Show - 720 [1080p].mkv", 720)]
    [InlineData("Show 720.mkv", 720)]
    [InlineData("Show - 1085 [1080p].mkv", 1085)]
    [InlineData("Spider-Man 2 - 05.mkv", 5)]
    public void Numbers_that_look_like_frame_rates_or_resolutions_are_still_episodes(string fileName, int episode)
    {
        var info = _parser.Parse(fileName);
        Assert.Null(info.Season);
        Assert.Equal(episode, info.Episode);
    }

    [Fact]
    public void Separated_number_is_not_just_a_resolution()
    {
        // "1080" is resolution-like, but a real episode number right after it still wins.
        var info = _parser.Parse("Show - 12 - (1080p).mkv");
        Assert.Equal(12, info.Episode);
    }

    // Double episodes and release versions (QA defect D-29).
    [Theory]
    [InlineData("Show S01E01E02.mkv", 1, 1)]
    [InlineData("Show.S02E05-E06.1080p.mkv", 2, 5)]
    [InlineData("Show E01E02.mkv", null, 1)]
    [InlineData("[Group] Show - 05v2 [1080p].mkv", null, 5)]
    [InlineData("Show S01E03v2.mkv", 1, 3)]
    [InlineData("Show 07v3.mkv", null, 7)]
    [InlineData("Show 1x04v2.mkv", 1, 4)]
    public void Double_episodes_and_release_versions_keep_their_first_number(string fileName, int? season, int episode)
    {
        var info = _parser.Parse(fileName);
        Assert.Equal(season, info.Season);
        Assert.Equal(episode, info.Episode);
    }

    // Names from the real test library (Dec 6, 2026), as found on disk.
    [Theory]
    [InlineData("001 Secret Of The Dragon Balls.mp4", null, 1)]
    [InlineData("024 Krillin's Frantic Attack!.mp4", null, 24)]
    [InlineData("Dragonball.Z.-.108.-.1080p.BluRay.x264.GRP.mkv", null, 108)]
    [InlineData("[DBNL]Dragonball_Z_-_140_-_Seized_with_Fear_[DR][x264][769D076D].mkv", null, 140)]
    [InlineData("[DBNL]Dragonball_Z_-_147_-_Time_Chamber_[DR][x264][E3FEF8B4].mkv", null, 147)]
    [InlineData("[DBNL]Dragonball_Z_-_152_-_Say_Goodbye,_17_[DR][x264][D0F6DA0C].mkv", null, 152)]
    [InlineData("[DBNL]Dragonball_Z_-_146_-_Our_Hero_Awakens_[DR][x264][90486221].mkv", null, 146)]
    [InlineData("Episode  126-The Androids Appear.mp4", null, 126)]
    [InlineData("Episode  152-Say Goodbye, 17.mp4", null, 152)]
    [InlineData("[Group] Dr. Stone - S01E19.mkv", 1, 19)]
    public void Real_library_names(string fileName, int? season, int episode)
    {
        var info = _parser.Parse(fileName);
        Assert.Equal(season, info.Season);
        Assert.Equal(episode, info.Episode);
    }

    [Fact]
    public void A_number_that_leads_every_name_is_the_episode_even_when_the_title_has_one_too()
    {
        var parsed = _parser.ParseFolder(
        [
            "001 Secret Of The Dragon Balls.mp4",
            "002 The 3 Wishes.mp4",
            "003 Goku Meets 17.mp4",
            "004 Oolong The Terrible.mp4",
        ]);

        Assert.Equal(new int?[] { 1, 2, 3, 4 }, parsed.Select(p => p.Info.Episode));
        Assert.All(parsed, p => Assert.Equal(string.Empty, p.SeriesKey));
    }

    [Theory]
    [InlineData("91 Days {0:00}.mkv")]
    [InlineData("Mob Psycho 100 {0:00}.mkv")]
    [InlineData("86 {0:00} [1080p].mkv")]
    [InlineData("3-gatsu no Lion {0:00}.mkv")]
    public void A_number_every_name_shares_belongs_to_the_title(string pattern)
    {
        var names = Enumerable.Range(1, 12).Select(episode => string.Format(pattern, episode)).ToList();

        var parsed = _parser.ParseFolder(names);

        Assert.Equal(Enumerable.Range(1, 12).Cast<int?>(), parsed.Select(p => p.Info.Episode));
    }

    [Fact]
    public void A_title_number_is_not_mistaken_when_the_folder_holds_two_files()
    {
        var parsed = _parser.ParseFolder(["91 Days 04.mkv", "91 Days 05.mkv"]);

        Assert.Equal(new int?[] { 4, 5 }, parsed.Select(p => p.Info.Episode));
    }

    [Theory]
    [InlineData("[Group] My.Show - 05 [1080p].mkv", "my show")]
    [InlineData("My Show S01E05.mkv", "my show")]
    [InlineData("my_show_-_05.mkv", "my show")]
    [InlineData("My Show (Dub) - 05.mkv", "my show")]
    [InlineData("Episode 05.mkv", "")]
    [InlineData("A Movie.mkv", "")]
    public void The_series_key_is_the_title_before_the_number(string fileName, string key)
    {
        Assert.Equal(key, _parser.ParseFolder([fileName])[0].SeriesKey);
    }
}
