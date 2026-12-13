namespace OffPlay.Core.Playlists;

/// <summary>
/// Cursor over a built folder playlist. It starts at the opened file; the auto-next flow
/// advances it, and the viewer can step to the previous or next file or jump to any entry.
/// </summary>
public sealed class PlaylistSession
{
    private readonly FolderPlaylist _playlist;

    public PlaylistSession(FolderPlaylist playlist)
    {
        _playlist = playlist;
        CurrentIndex = playlist.StartIndex >= 0 && playlist.StartIndex < playlist.Items.Count
            ? playlist.StartIndex
            : 0;
    }

    public IReadOnlyList<VideoFile> Items => _playlist.Items;

    public int CurrentIndex { get; private set; }

    public VideoFile Current => _playlist.Items[CurrentIndex];

    public VideoFile? Next => CurrentIndex + 1 < _playlist.Items.Count
        ? _playlist.Items[CurrentIndex + 1]
        : null;

    public VideoFile? Previous => CurrentIndex > 0
        ? _playlist.Items[CurrentIndex - 1]
        : null;

    /// <summary>Advances and returns the new current file, or null when the playlist has ended.</summary>
    public VideoFile? JumpToNext()
    {
        if (Next is null)
            return null;

        CurrentIndex++;
        return Current;
    }

    /// <summary>Steps back and returns the new current file, or null at the first file.</summary>
    public VideoFile? JumpToPrevious()
    {
        if (Previous is null)
            return null;

        CurrentIndex--;
        return Current;
    }

    /// <summary>Moves to the entry at <paramref name="index"/>; returns null and stays put when it is out of range.</summary>
    public VideoFile? JumpTo(int index)
    {
        if (index < 0 || index >= _playlist.Items.Count)
            return null;

        CurrentIndex = index;
        return Current;
    }
}
