using System.IO;
using OffPlay.Core.Playlists;

namespace OffPlay.Core.Tests;

public class PlaylistBuilderTests : IDisposable
{
    private readonly string _root;
    private readonly PlaylistBuilder _builder = new();

    public PlaylistBuilderTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "offplay-tests-" + Path.GetRandomFileName());
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { /* best effort */ }
    }

    private string Touch(string fileName)
    {
        var path = Path.Combine(_root, fileName);
        File.WriteAllText(path, "x");
        return path;
    }

    [Fact]
    public void Orders_by_parsed_episode_then_natural_sort()
    {
        Touch("Ep 1.mkv");
        Touch("Ep 2.mkv");
        Touch("Ep 10.mkv");
        Touch("Extras S00E01.mkv"); // special: season 0 sorts first
        Touch("episode 22.mp4");

        var playlist = _builder.Build(Path.Combine(_root, "Ep 1.mkv"));

        var names = playlist.Items.Select(f => f.FileName).ToArray();

        Assert.Equal(
            new[] { "Extras S00E01.mkv", "Ep 1.mkv", "Ep 2.mkv", "Ep 10.mkv", "episode 22.mp4" },
            names);
    }

    [Theory]
    [InlineData("Show - {0:00} - Title.mkv")]
    [InlineData("[Group] Show - {0:00} [720p].mkv")]
    [InlineData("Show {0}.mkv")]
    public void Bare_episode_numbers_stay_in_order_through_frame_rate_sized_values(string pattern)
    {
        for (int episode = 35; episode >= 1; episode--)
            Touch(string.Format(pattern, episode));

        var playlist = _builder.Build(Path.Combine(_root, string.Format(pattern, 1)));

        Assert.Equal(
            Enumerable.Range(1, 35).Select(episode => string.Format(pattern, episode)),
            playlist.Items.Select(f => f.FileName));
    }

    [Fact]
    public void Loose_files_trail_parsed_episodes_and_order_naturally()
    {
        Touch("A Movie.mkv");
        Touch("z-movie.mkv");
        Touch("Show S01E05.mkv");

        var playlist = _builder.Build(Path.Combine(_root, "A Movie.mkv"));

        Assert.Equal("Show S01E05.mkv", playlist.Items[0].FileName);
        Assert.Equal("A Movie.mkv", playlist.Items[1].FileName);
        Assert.Equal("z-movie.mkv", playlist.Items[2].FileName);
    }

    [Fact]
    public void Two_shows_in_one_folder_each_play_through_before_the_other()
    {
        foreach (int episode in new[] { 3, 1, 2 })
        {
            Touch($"[Subs] Beta Show - {episode:00} [720p].mkv");
            Touch($"Alpha.Show.-.{episode:00}.mkv");
        }

        var playlist = _builder.Build(Path.Combine(_root, "[Subs] Beta Show - 02 [720p].mkv"));

        Assert.Equal(
            new[]
            {
                "Alpha.Show.-.01.mkv", "Alpha.Show.-.02.mkv", "Alpha.Show.-.03.mkv",
                "[Subs] Beta Show - 01 [720p].mkv", "[Subs] Beta Show - 02 [720p].mkv", "[Subs] Beta Show - 03 [720p].mkv",
            },
            playlist.Items.Select(f => f.FileName));
        Assert.Equal("[Subs] Beta Show - 02 [720p].mkv", playlist.Current.FileName);
        Assert.Equal("[Subs] Beta Show - 03 [720p].mkv", playlist.Next!.FileName);
    }

    [Fact]
    public void Episode_titles_before_the_number_do_not_split_one_show()
    {
        Touch("The Arrival - 01.mkv");
        Touch("A Quiet Day - 02.mkv");
        Touch("Zero Hour - 03.mkv");

        var playlist = _builder.Build(Path.Combine(_root, "The Arrival - 01.mkv"));

        Assert.Equal(
            new[] { "The Arrival - 01.mkv", "A Quiet Day - 02.mkv", "Zero Hour - 03.mkv" },
            playlist.Items.Select(f => f.FileName));
    }

    [Fact]
    public void Number_first_names_order_by_their_leading_number()
    {
        Touch("010 The Dragon Balls Are Stolen.mp4");
        Touch("002 The 3 Wishes.mp4");
        Touch("001 Secret Of The Dragon Balls.mp4");
        Touch("003 The Nimbus Cloud Of Roshi.mp4");

        var playlist = _builder.Build(Path.Combine(_root, "001 Secret Of The Dragon Balls.mp4"));

        Assert.Equal(
            new[]
            {
                "001 Secret Of The Dragon Balls.mp4", "002 The 3 Wishes.mp4",
                "003 The Nimbus Cloud Of Roshi.mp4", "010 The Dragon Balls Are Stolen.mp4",
            },
            playlist.Items.Select(f => f.FileName));
    }

    [Fact]
    public void Starts_at_the_opened_file_and_walks_forward()
    {
        Touch("Ep 1.mkv");
        Touch("Ep 2.mkv");
        Touch("Ep 3.mkv");

        var playlist = _builder.Build(Path.Combine(_root, "Ep 2.mkv"));

        Assert.Equal("Ep 2.mkv", playlist.Current.FileName);
        Assert.Equal("Ep 3.mkv", playlist.Next!.FileName);
        Assert.Equal("Ep 1.mkv", playlist.Previous!.FileName);

        var last = _builder.Build(Path.Combine(_root, "Ep 3.mkv"));
        Assert.Null(last.Next); // playback stops cleanly at the last file
    }

    [Fact]
    public void Ignores_non_video_files()
    {
        Touch("Ep 1.mkv");
        Touch("notes.txt");
        Touch("cover.jpg");
        Touch("subs.srt");

        var playlist = _builder.Build(Path.Combine(_root, "Ep 1.mkv"));

        Assert.Single(playlist.Items);
    }
}
