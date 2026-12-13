using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OffPlay.Core.Playlists;

/// <summary>
/// Builds a <see cref="FolderPlaylist"/> for an opened video:
/// scan its folder, order by parsed episode numbers (natural sort as the
/// fallback), and start playback at the opened file — not the first one.
/// </summary>
public sealed class PlaylistBuilder
{
    private readonly IVideoFileScanner _scanner;
    private readonly EpisodeParser _parser;

    public PlaylistBuilder(IVideoFileScanner? scanner = null, EpisodeParser? parser = null)
    {
        _scanner = scanner ?? new VideoFileScanner();
        _parser = parser ?? new EpisodeParser();
    }

    public FolderPlaylist Build(string openedFilePath)
    {
        var fullPath = Path.GetFullPath(openedFilePath);
        var folder = Path.GetDirectoryName(fullPath)
            ?? throw new ArgumentException("Opened file has no parent folder.", nameof(openedFilePath));

        var candidates = _scanner.ScanFolder(folder).ToList();

        // The opened file always participates, even when its extension is outside the known list.
        if (!candidates.Any(v => string.Equals(v.Path, fullPath, StringComparison.OrdinalIgnoreCase)))
            candidates.Add(new VideoFile(fullPath, Path.GetFileName(fullPath)));

        var ordered = Order(candidates);

        int startIndex = ordered.FindIndex(
            v => string.Equals(v.Path, fullPath, StringComparison.OrdinalIgnoreCase));

        return new FolderPlaylist(ordered, startIndex);
    }

    /// <summary>The videos of one folder in the order they play. Also used by the library, so a
    /// series lists its episodes exactly as the player will run through them.</summary>
    public List<VideoFile> Order(IReadOnlyList<VideoFile> candidates)
    {
        var parsed = _parser.ParseFolder(candidates.Select(v => v.FileName).ToList());
        var entries = candidates.Select((file, i) => (File: file, parsed[i].Info, parsed[i].SeriesKey)).ToList();

        // Two shows in one folder: the same episode number under two different titles. Then each
        // show plays through before the other starts, instead of the two interleaving by number.
        // Without such a clash the titles are ignored, so a show whose names put the episode title
        // before the number still orders by number.
        bool twoShows = entries
            .Where(e => e.Info.IsParsed)
            .GroupBy(e => (Season: e.Info.Season ?? 1, e.Info.Episode))
            .Any(sameNumber => sameNumber.Select(e => e.SeriesKey).Distinct().Count() > 1);

        return entries
            .OrderBy(e => e.Info.IsParsed ? 0 : 1)                 // parsed episodes first, loose files trail
            .ThenBy(e => twoShows && e.Info.IsParsed ? e.SeriesKey : string.Empty, NaturalStringComparer.Instance)
            .ThenBy(e => e.Info.Season ?? 1)                       // parsed-without-season behaves as season 1
            .ThenBy(e => e.Info.Episode ?? int.MaxValue)
            .ThenBy(e => e.File.FileName, NaturalStringComparer.Instance)
            .Select(e => e.File)
            .ToList();
    }
}
