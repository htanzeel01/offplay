using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using OffPlay.Core.Playlists;

namespace OffPlay.Core.Library;

/// <summary>One folder of episodes inside a series, in the order they play.</summary>
/// <param name="Path">The folder.</param>
/// <param name="Name">Its name; empty for episodes that sit in the series folder itself.</param>
/// <param name="IsExtras">"Specials", "OVA" and the like: listed, but never continued into.</param>
public sealed record ScannedSeason(string Path, string Name, bool IsExtras, IReadOnlyList<VideoFile> Episodes);

/// <summary>A series found on disk: a folder of episodes, or a folder of season folders.</summary>
public sealed record ScannedSeries(string Path, string Name, IReadOnlyList<ScannedSeason> Seasons)
{
    public IEnumerable<VideoFile> Episodes => Seasons.SelectMany(season => season.Episodes);
}

/// <summary>
/// Finds the series in a folder the viewer added (plan Phase 4: "Series library view"). Nothing
/// is copied, moved or written: the library is a reading of the folders as they are.
///
/// A folder whose subfolders are named like seasons (<see cref="SeasonNaming"/>) is one series.
/// Any other folder that holds videos is a series of one season, and its subfolders are looked
/// at in turn, so a folder of many series can be added in one go.
/// </summary>
public sealed class LibraryScanner
{
    /// <summary>How far below an added folder series are looked for.</summary>
    public const int MaxDepth = 4;

    private static readonly Regex BracketedGroupRegex = new(@"\[[^\]]*\]", RegexOptions.Compiled);
    private static readonly Regex SpaceRunRegex = new(@"\s{2,}", RegexOptions.Compiled);

    // Words that come before an episode number without being a title: "Episode 126-The Androids Appear".
    private static readonly HashSet<string> NotATitle = new(StringComparer.OrdinalIgnoreCase)
    {
        "episode", "episodes", "ep", "e", "part", "chapter", "video", "file", "the", "a",
    };

    private readonly ILibraryFileSystem _files;
    private readonly PlaylistBuilder _ordering;
    private readonly EpisodeParser _parser = new();

    public LibraryScanner(ILibraryFileSystem? files = null, PlaylistBuilder? ordering = null)
    {
        _files = files ?? new LibraryFileSystem();
        _ordering = ordering ?? new PlaylistBuilder();
    }

    /// <summary>Every series at or below <paramref name="folder"/>.</summary>
    public IReadOnlyList<ScannedSeries> Scan(string folder)
    {
        var results = new List<ScannedSeries>();
        ScanInto(folder, depth: 0, results);
        return results;
    }

    /// <summary>The series that is exactly <paramref name="folder"/>, or null when it holds no episodes.</summary>
    public ScannedSeries? ScanSeries(string folder)
        => Scan(folder).FirstOrDefault(series => SamePath(series.Path, folder));

    /// <summary>
    /// The series a folder of episodes belongs to: its parent when the folder is one of that
    /// parent's seasons, otherwise the folder itself. Lets a series be recognised from any file
    /// opened inside it.
    /// </summary>
    public string FindSeriesRoot(string folder)
    {
        string? parent = Path.GetDirectoryName(folder);
        if (string.IsNullOrEmpty(parent))
            return folder;

        var siblings = _files.GetDirectories(parent).Where(sibling => _files.GetVideos(sibling).Count > 0).ToList();
        bool isOneOfThem = siblings.Any(sibling => SamePath(sibling, folder));

        return isOneOfThem && SeasonNaming.AreSeasons(siblings.Select(NameOf).ToList()) ? parent : folder;
    }

    /// <summary>
    /// Where a series goes on after the last episode in <paramref name="seasonFolder"/>: the
    /// first episode of its next season (plan Phase 4: "Next-season continue"). Null when this
    /// is the last season, or the folder is not part of a series with seasons. Extras are skipped.
    /// </summary>
    public VideoFile? FirstEpisodeOfNextSeason(string seasonFolder)
    {
        var series = ScanSeries(FindSeriesRoot(seasonFolder));
        if (series is null)
            return null;

        int index = series.Seasons.ToList().FindIndex(season => SamePath(season.Path, seasonFolder));
        if (index < 0 || series.Seasons[index].IsExtras)
            return null;

        return series.Seasons
            .Skip(index + 1)
            .FirstOrDefault(season => !season.IsExtras && season.Episodes.Count > 0)?
            .Episodes[0];
    }

    private void ScanInto(string folder, int depth, List<ScannedSeries> results)
    {
        var videos = _files.GetVideos(folder);
        var subfolders = _files.GetDirectories(folder);
        var withVideos = subfolders
            .Select(path => (Path: path, Videos: _files.GetVideos(path)))
            .Where(sub => sub.Videos.Count > 0)
            .ToList();

        if (SeasonNaming.AreSeasons(withVideos.Select(sub => NameOf(sub.Path)).ToList()))
        {
            results.Add(BuildSeries(folder, videos, withVideos));
            return; // whatever lies deeper belongs to this series, not to another
        }

        if (videos.Count > 0)
            results.Add(BuildSeries(folder, videos, []));

        if (depth >= MaxDepth)
            return;

        foreach (string subfolder in subfolders.OrderBy(NameOf, NaturalStringComparer.Instance))
            ScanInto(subfolder, depth + 1, results);
    }

    private ScannedSeries BuildSeries(
        string folder,
        IReadOnlyList<VideoFile> ownVideos,
        IReadOnlyList<(string Path, IReadOnlyList<VideoFile> Videos)> seasonFolders)
    {
        var seasons = new List<ScannedSeason>();

        if (ownVideos.Count > 0)
            seasons.Add(new ScannedSeason(folder, string.Empty, IsExtras: false, _ordering.Order(ownVideos)));

        // Numbered seasons in natural order ("Season 2" before "Season 10"), extras after them.
        foreach (var season in seasonFolders
            .Select(sub => (sub.Path, sub.Videos, Name: NameOf(sub.Path)))
            .OrderBy(sub => SeasonNaming.IsExtras(sub.Name) ? 1 : 0)
            .ThenBy(sub => sub.Name, NaturalStringComparer.Instance))
        {
            seasons.Add(new ScannedSeason(season.Path, season.Name, SeasonNaming.IsExtras(season.Name), _ordering.Order(season.Videos)));
        }

        return new ScannedSeries(folder, NameSeries(folder, seasons), seasons);
    }

    /// <summary>
    /// What to call a series: the title most of its files carry before their episode number
    /// ("Dragon Ball Z - S01 E001 - …" gives "Dragon Ball Z"), or else the folder's name.
    /// </summary>
    private string NameSeries(string folder, IReadOnlyList<ScannedSeason> seasons)
    {
        var titles = seasons
            .Where(season => !season.IsExtras)
            .SelectMany(season => _parser.ParseFolder(season.Episodes.Select(episode => episode.FileName).ToList()))
            .ToList();

        var mostCommon = titles
            .Where(parsed => parsed.SeriesTitle.Length >= 2 && !NotATitle.Contains(parsed.SeriesTitle))
            .GroupBy(parsed => parsed.SeriesKey)
            .OrderByDescending(group => group.Count())
            .FirstOrDefault();

        if (mostCommon is not null && mostCommon.Count() * 10 >= titles.Count * 6)
        {
            // Of the spellings that share the key, the one used most ("Dragon Ball Z", not "DRAGON BALL Z").
            string title = mostCommon.GroupBy(parsed => parsed.SeriesTitle).OrderByDescending(group => group.Count()).First().Key;

            // A lone "Season 4" folder beside a lone "Season 5" folder: both are "Dragonball Z" by
            // their files, so the season is said too, or the library would show the name twice.
            string folderName = NameOf(folder);
            return SeasonNaming.IsPureSeason(folderName) ? title + " · " + folderName : title;
        }

        return FolderTitle(folder);
    }

    /// <summary>A folder's name as a title: release tags dropped, and a bare "Season 4" given its parent's name.</summary>
    public static string FolderTitle(string folder)
    {
        string name = NameOf(folder);
        string cleaned = SpaceRunRegex.Replace(BracketedGroupRegex.Replace(name, " "), " ").Trim();
        if (cleaned.Length == 0)
            cleaned = name;

        if (SeasonNaming.IsPureSeason(cleaned) && Path.GetDirectoryName(folder) is { Length: > 0 } parent && NameOf(parent).Length > 0)
            return NameOf(parent) + " · " + cleaned;

        return cleaned;
    }

    private static string NameOf(string path)
    {
        string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string name = Path.GetFileName(trimmed);
        return name.Length > 0 ? name : trimmed; // a drive root has no name: "H:"
    }

    private static bool SamePath(string a, string b)
        => string.Equals(
            a.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            b.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
}
