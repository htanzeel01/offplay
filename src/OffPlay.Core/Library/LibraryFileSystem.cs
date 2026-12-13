using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OffPlay.Core.Playlists;

namespace OffPlay.Core.Library;

/// <summary>What the library scan needs from a disk; a seam so the rules can be tested without one.</summary>
public interface ILibraryFileSystem
{
    /// <summary>Full paths of the folders directly inside <paramref name="path"/>; empty when it cannot be read.</summary>
    IReadOnlyList<string> GetDirectories(string path);

    /// <summary>The video files directly inside <paramref name="path"/>; empty when it cannot be read.</summary>
    IReadOnlyList<VideoFile> GetVideos(string path);
}

/// <summary>The real disk. A folder that is missing, offline or not readable is simply empty.</summary>
public sealed class LibraryFileSystem : ILibraryFileSystem
{
    private readonly VideoFileScanner _scanner = new();

    public IReadOnlyList<string> GetDirectories(string path)
    {
        try
        {
            return Directory.EnumerateDirectories(path).Where(IsOrdinaryFolder).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public IReadOnlyList<VideoFile> GetVideos(string path)
    {
        try
        {
            return _scanner.ScanFolder(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool IsOrdinaryFolder(string path)
    {
        string name = Path.GetFileName(path);
        if (name.Length == 0 || name[0] is '.' or '$')
            return false; // ".git", "$RECYCLE.BIN"

        try
        {
            return (File.GetAttributes(path) & (FileAttributes.Hidden | FileAttributes.System)) == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
