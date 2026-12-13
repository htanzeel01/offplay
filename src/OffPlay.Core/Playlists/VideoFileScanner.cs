using System;
using System.Collections.Generic;
using System.IO;

namespace OffPlay.Core.Playlists;

/// <summary>Scans a single folder (non-recursive in Phase 1) for files with known video extensions.</summary>
public interface IVideoFileScanner
{
    IReadOnlyList<VideoFile> ScanFolder(string folderPath);
}

/// <summary>Default file-system implementation.</summary>
public sealed class VideoFileScanner : IVideoFileScanner
{
    /// <summary>The extensions treated as video, each with its leading dot.</summary>
    public static IReadOnlySet<string> VideoExtensions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm",
        ".mpg", ".mpeg", ".m2ts", ".mts", ".ts", ".ogv", ".3gp", ".divx",
        ".vob", ".rmvb",
    };

    public IReadOnlyList<VideoFile> ScanFolder(string folderPath)
    {
        var files = new List<VideoFile>();

        foreach (var path in Directory.EnumerateFiles(folderPath))
        {
            if (!VideoExtensions.Contains(Path.GetExtension(path)))
                continue;

            files.Add(new VideoFile(path, Path.GetFileName(path)));
        }

        return files;
    }
}
