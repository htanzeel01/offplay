using OffPlay.Core.Playlists;

namespace OffPlay.Core.Tests;

public class PlaylistSessionTests
{
    private PlaylistSession BuildSession(params string[] fileNames)
    {
        var root = Directory.CreateTempSubdirectory("offplay-session-").FullName;
        foreach (var name in fileNames)
            File.WriteAllText(Path.Combine(root, name), "x");

        var playlist = new PlaylistBuilder().Build(Path.Combine(root, fileNames[0]));
        return new PlaylistSession(playlist);
    }

    private PlaylistSession BuildSessionOpenedAt(string opened, params string[] fileNames)
    {
        var root = Directory.CreateTempSubdirectory("offplay-session-").FullName;
        foreach (var name in fileNames)
            File.WriteAllText(Path.Combine(root, name), "x");

        return new PlaylistSession(new PlaylistBuilder().Build(Path.Combine(root, opened)));
    }

    [Fact]
    public void Starts_at_a_file_opened_in_the_middle_of_the_folder()
    {
        var session = BuildSessionOpenedAt("Ep 3.mkv", "Ep 1.mkv", "Ep 2.mkv", "Ep 3.mkv", "Ep 4.mkv");

        Assert.Equal(2, session.CurrentIndex);
        Assert.Equal("Ep 3.mkv", session.Current.FileName);
        Assert.Equal("Ep 4.mkv", session.Next!.FileName);
        Assert.Equal("Ep 2.mkv", session.Previous!.FileName);
    }

    [Fact]
    public void Opened_at_the_last_file_has_no_next()
    {
        var session = BuildSessionOpenedAt("Ep 3.mkv", "Ep 1.mkv", "Ep 2.mkv", "Ep 3.mkv");

        Assert.Equal("Ep 3.mkv", session.Current.FileName);
        Assert.Null(session.Next);
        Assert.Null(session.JumpToNext());
    }

    [Fact]
    public void JumpToPrevious_steps_back_and_stops_at_the_first_file()
    {
        var session = BuildSessionOpenedAt("Ep 2.mkv", "Ep 1.mkv", "Ep 2.mkv", "Ep 3.mkv");

        Assert.Equal("Ep 1.mkv", session.JumpToPrevious()!.FileName);
        Assert.Null(session.Previous);
        Assert.Null(session.JumpToPrevious());
        Assert.Equal(0, session.CurrentIndex);
    }

    [Fact]
    public void JumpTo_moves_to_any_entry_and_rejects_out_of_range()
    {
        var session = BuildSession("Ep 1.mkv", "Ep 2.mkv", "Ep 3.mkv");

        Assert.Equal("Ep 3.mkv", session.JumpTo(2)!.FileName);
        Assert.Null(session.JumpTo(3));
        Assert.Null(session.JumpTo(-1));
        Assert.Equal(2, session.CurrentIndex);
    }

    [Fact]
    public void Starts_at_the_opened_file()
    {
        var session = BuildSession("Ep 1.mkv", "Ep 2.mkv", "Ep 3.mkv");

        Assert.Equal("Ep 1.mkv", session.Current.FileName);
        Assert.Equal("Ep 2.mkv", session.Next!.FileName);
    }

    [Fact]
    public void JumpToNext_walks_forward_to_the_end()
    {
        var session = BuildSession("Ep 1.mkv", "Ep 2.mkv", "Ep 3.mkv");

        Assert.Equal("Ep 2.mkv", session.JumpToNext()!.FileName);
        Assert.Equal("Ep 3.mkv", session.JumpToNext()!.FileName);
        Assert.Null(session.JumpToNext()); // stops cleanly at the last file
    }

    [Fact]
    public void Index_tracks_position()
    {
        var session = BuildSession("Ep 1.mkv", "Ep 2.mkv", "Ep 3.mkv");

        session.JumpToNext();

        Assert.Equal(1, session.CurrentIndex);
        Assert.Equal("Ep 2.mkv", session.Current.FileName);
    }
}
