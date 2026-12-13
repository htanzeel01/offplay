using System;
using System.Collections.Generic;
using System.IO;

namespace OffPlay.Core.Playlists;

/// <summary>A video file discovered in the file system.</summary>
public sealed record VideoFile(string Path, string FileName)
{
    /// <summary>File extension including the leading dot (case preserved).</summary>
    public string Extension => System.IO.Path.GetExtension(FileName);
}

/// <summary>
/// The ordered queue built from one opened video's folder
/// (plan: "Folder playlist — open one file and every video in its folder
/// is queued in the right episode order", Phase 1).
/// </summary>
public sealed record FolderPlaylist(IReadOnlyList<VideoFile> Items, int StartIndex)
{
    public VideoFile Current => Items[StartIndex];

    /// <summary>Next file in episode order; null when the playlist has ended (plan: playback stops cleanly at the last file).</summary>
    public VideoFile? Next => StartIndex + 1 < Items.Count ? Items[StartIndex + 1] : null;

    public VideoFile? Previous => StartIndex > 0 ? Items[StartIndex - 1] : null;
}
