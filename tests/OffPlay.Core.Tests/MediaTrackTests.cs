using OffPlay.Core.Media;
using OffPlay.Core.Playlists;

namespace OffPlay.Core.Tests;

public class MediaTrackTests
{
    private static MediaTrack Audio(int id, string? lang, int? channels = 2, string? codec = "aac", string? title = null, bool selected = false)
        => new(id, MediaTrackKind.Audio, lang, title, codec, channels, selected);

    private static MediaTrack Sub(int id, string? lang, string? title = null)
        => new(id, MediaTrackKind.Subtitle, lang, title, "ass", null, false);

    [Theory]
    [InlineData("eng", 2, "aac", null, "English · Stereo · AAC")]
    [InlineData("jpn", 1, "ac3", null, "Japanese · Mono · AC3")]
    [InlineData("eng", 6, "aac", "Commentary", "English · Commentary · 5.1 · AAC")]
    [InlineData("xyz", 2, null, null, "XYZ · Stereo")]
    [InlineData("eng", 2, "aac", "Stereo", "English · Stereo · AAC")]
    public void Audio_label_reads_naturally(string lang, int channels, string? codec, string? title, string expected)
        => Assert.Equal(expected, Audio(1, lang, channels, codec, title).Label);

    [Fact]
    public void Label_falls_back_to_the_track_number()
        => Assert.Equal("Track 3", new MediaTrack(3, MediaTrackKind.Subtitle, null, null, null, null, false).Label);

    [Fact]
    public void Subtitle_label_leaves_codec_out()
        => Assert.Equal("English · Signs & Songs", Sub(2, "eng", "Signs & Songs").Label);

    [Fact]
    public void Preference_round_trips()
    {
        Assert.Equal("2|jpn", new TrackPreference(2, "jpn").Serialize());
        Assert.Equal(new TrackPreference(2, "jpn"), TrackPreference.Parse("2|jpn"));
        Assert.Equal(new TrackPreference(4, null), TrackPreference.Parse("4|"));
        Assert.Equal("off", TrackPreference.Disabled.Serialize());
        Assert.True(TrackPreference.Parse("off")!.Off);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc|eng")]
    [InlineData("0|eng")]
    public void Preference_ignores_unreadable_values(string? stored)
        => Assert.Null(TrackPreference.Parse(stored));

    [Fact]
    public void Preference_picks_the_same_position_when_the_language_matches()
    {
        var tracks = new[] { Audio(1, "eng"), Audio(2, "jpn", 1), Audio(3, "eng", 6), Audio(4, "jpn", 1, "ac3") };

        Assert.Equal(4, new TrackPreference(4, "jpn").Resolve(tracks, MediaTrackKind.Audio)!.Id);
    }

    [Fact]
    public void Preference_falls_back_to_the_first_track_in_that_language()
    {
        // The next file has its tracks in another order.
        var tracks = new[] { Audio(1, "jpn"), Audio(2, "eng") };

        Assert.Equal(1, new TrackPreference(2, "jpn").Resolve(tracks, MediaTrackKind.Audio)!.Id);
    }

    [Fact]
    public void Preference_resolves_nothing_when_the_language_is_absent_or_it_is_off()
    {
        var tracks = new[] { Audio(1, "eng"), Sub(1, "eng") };

        Assert.Null(new TrackPreference(2, "jpn").Resolve(tracks, MediaTrackKind.Audio));
        Assert.Null(TrackPreference.Disabled.Resolve(tracks, MediaTrackKind.Subtitle));
    }

    [Fact]
    public void Preference_only_looks_at_its_own_kind()
    {
        var tracks = new[] { Audio(1, "eng"), Sub(1, "jpn") };

        Assert.Null(new TrackPreference(1, "jpn").Resolve(tracks, MediaTrackKind.Audio));
        Assert.Equal(1, new TrackPreference(1, "jpn").Resolve(tracks, MediaTrackKind.Subtitle)!.Id);
    }

    [Theory]
    [InlineData("Dragon Ball Z - S01 E002 - Reunions (1080p BluRay - QUAD Audio).mkv", "Dragon Ball Z - S01 E002 - Reunions")]
    [InlineData("[Group] Show - 07 [1080p][HEVC].mkv", "Show - 07")]
    [InlineData("Show.S01E05.720p.x265.mkv", "Show S01E05")]
    [InlineData("Some Show S02E01 1080p WEB-DL.mkv", "Some Show S02E01")]
    [InlineData("The Movie (2019).mkv", "The Movie (2019)")]
    [InlineData("Ep 3.mkv", "Ep 3")]
    [InlineData("[1080p].mkv", "[1080p]")]
    public void Display_title_drops_release_tags(string fileName, string expected)
        => Assert.Equal(expected, DisplayTitle.FromFileName(fileName));
}
