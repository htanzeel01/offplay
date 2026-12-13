using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OffPlay.Core.Library;

/// <summary>A series the viewer added to another one ("Add a series to this one").</summary>
/// <param name="Child">The series that becomes part of <paramref name="Parent"/>.</param>
/// <param name="Parent">The series it joins. Merges are kept in the order they were made.</param>
public sealed record SeriesMerge(string Child, string Parent);

/// <summary>The viewer's corrections to how folders were read into series.</summary>
/// <param name="Splits">Series shown as one series per season folder.</param>
/// <param name="Merges">Series shown as part of another, in the order they were merged.</param>
public sealed record SeriesArrangement(IReadOnlyCollection<string> Splits, IReadOnlyList<SeriesMerge> Merges)
{
    public static SeriesArrangement None { get; } = new([], []);
}

/// <summary>
/// Applies <see cref="SeriesArrangement"/> to what a scan found, before it is stored. Nothing on
/// disk changes: the folders stay as they are, and a correction is undone by forgetting it.
/// </summary>
/// <remarks>
/// Splits come first, so a season split off one series can then be merged into another. A merge
/// joins only series found in the same added folder; one whose partner is not in this scan is
/// left as it is. A merged series lists the parent's seasons, then each merged series' seasons
/// in the order they were merged; a season with no name of its own takes its series' name.
/// </remarks>
public static class LibraryArrangement
{
    public static IReadOnlyList<ScannedSeries> Apply(IReadOnlyList<ScannedSeries> found, SeriesArrangement arrangement)
    {
        if (arrangement.Splits.Count == 0 && arrangement.Merges.Count == 0)
            return found;

        var splits = new HashSet<string>(arrangement.Splits.Select(Normalize), StringComparer.OrdinalIgnoreCase);
        var series = new List<ScannedSeries>();
        foreach (var one in found)
        {
            if (splits.Contains(Normalize(one.Path)) && one.Seasons.Count >= 2)
                series.AddRange(Split(one));
            else
                series.Add(one);
        }

        var byPath = series.ToDictionary(one => Normalize(one.Path), StringComparer.OrdinalIgnoreCase);
        var parentOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var childrenOf = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var merge in arrangement.Merges)
        {
            string child = Normalize(merge.Child);
            string parent = Normalize(merge.Parent);
            if (!byPath.ContainsKey(child) || !byPath.ContainsKey(parent) || parentOf.ContainsKey(child))
                continue;

            // A merge into a series that is itself merged goes to the top of the chain; a merge
            // that would make a loop is ignored.
            string top = parent;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { child };
            while (parentOf.TryGetValue(top, out string? above) && seen.Add(top))
                top = above;
            if (seen.Contains(top))
                continue;

            parentOf[child] = top;
            if (!childrenOf.TryGetValue(top, out var list))
                childrenOf[top] = list = [];
            list.Add(child);

            // A child that already had children brings them along.
            if (childrenOf.Remove(child, out var grandchildren))
            {
                foreach (string grandchild in grandchildren)
                {
                    parentOf[grandchild] = top;
                    list.Add(grandchild);
                }
            }
        }

        var result = new List<ScannedSeries>();
        foreach (var one in series)
        {
            string path = Normalize(one.Path);
            if (parentOf.ContainsKey(path))
                continue;

            if (!childrenOf.TryGetValue(path, out var children))
            {
                result.Add(one);
                continue;
            }

            var seasons = new List<ScannedSeason>(Named(one));
            foreach (string child in children)
                seasons.AddRange(Named(byPath[child]));
            result.Add(one with { Seasons = seasons });
        }

        return result;
    }

    /// <summary>One series per season folder: "Show · Season 2". Episodes loose in the series folder keep the series' name.</summary>
    private static IEnumerable<ScannedSeries> Split(ScannedSeries series)
        => series.Seasons.Select(season => new ScannedSeries(
            season.Path,
            season.Name.Length == 0 || string.Equals(Normalize(season.Path), Normalize(series.Path), StringComparison.OrdinalIgnoreCase)
                ? series.Name
                : series.Name + " · " + season.Name,
            [season with { Name = "" }]));

    /// <summary>The series' seasons as part of a bigger one: an unnamed season gets the series' name.</summary>
    private static IEnumerable<ScannedSeason> Named(ScannedSeries series)
        => series.Seasons.Select(season => season.Name.Length == 0
            ? season with { Name = series.Name }
            : series.Seasons.Count == 1 ? season : season with { Name = series.Name + " · " + season.Name });

    private static string Normalize(string path)
        => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
