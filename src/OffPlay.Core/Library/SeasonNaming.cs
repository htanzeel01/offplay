using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace OffPlay.Core.Library;

/// <summary>
/// Decides, from folder names alone, whether the folders inside one folder are the seasons of a
/// single series or are series of their own.
///
/// They are seasons when every one of them is named like one:
///   • a season word and a number — "Season 2", "S03", "Staffel 1", "Book 2", "Part 3";
///   • a title and a season number, the same title on all of them — "Show S1", "Show Season 2";
///   • a running number in front, zero-padded or followed by punctuation — "01. The Saiyan Saga",
///     "02 Tournament Saga", "3 - Book Three" — so "86 Eighty Six" beside "91 Days" are two series;
///   • or an extras folder — "Specials", "OVA", "Extras", "Movies".
/// One folder that fits none of these and they are all separate series.
/// </summary>
public static class SeasonNaming
{
    private const string SeasonWords = "season|series|saison|staffel|temporada|stagione|sezon|book|part|volume|vol|cour|arc|disc|disk";

    // "Season 2", "season_02", "S3", "Part 1 - The Beginning".
    private static readonly Regex PureSeasonRegex = new(
        @"^(?:(?:" + SeasonWords + @")[\s._\-]*\d{1,3}|s\d{1,3})(?![a-z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // "Show Season 2", "[Group] Show S01", "Show - S2 (1080p)": the title is group 1.
    private static readonly Regex TitledSeasonRegex = new(
        @"^(.*?[^\s._\-])[\s._\-]+(?:(?:" + SeasonWords + @")[\s._\-]*\d{1,3}|s\d{1,3})(?![a-z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ExtrasRegex = new(
        @"^(?:\d{1,3}[\s._\-)\]]+)?(?:specials?|extras?|ovas?|oads?|onas?|movies?|films?|bonus(?:es)?|featurettes?|shorts|nc(?:op|ed)s?|sp)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // A running number in front, written the way people number parts and not the way titles
    // start: zero-padded ("02 Title"), or followed by punctuation ("1. Title", "1a. Title",
    // "3) Title", "3 - Title"). "91 Days", "3-gatsu no Lion" and "30 Rock" are titles.
    private static readonly Regex OrdinalRegex = new(
        @"^(?:(?<n>0\d{1,2})[a-z]?[\s._\-)\]]+|(?<n>\d{1,3})[a-z]?(?:[.)\]]\s*|\s+[-–—]\s+))\S",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex BracketedGroupRegex = new(@"\[[^\]]*\]|\([^\)]*\)", RegexOptions.Compiled);

    /// <summary>True for "Specials", "OVA" and the like: part of the series, but not a season to continue into.</summary>
    public static bool IsExtras(string folderName) => ExtrasRegex.IsMatch(folderName.Trim());

    /// <summary>True for a name that is only a season ("Season 4", "S02"), with no title of its own.</summary>
    public static bool IsPureSeason(string folderName) => PureSeasonRegex.IsMatch(folderName.Trim());

    /// <summary>Whether folders with these names, side by side in one folder, are one series' seasons.</summary>
    public static bool AreSeasons(IReadOnlyList<string> folderNames)
    {
        if (folderNames.Count == 0)
            return false;

        var ordinals = new List<int>();
        var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int named = 0; // season words and extras

        foreach (string raw in folderNames)
        {
            string name = raw.Trim();

            if (ExtrasRegex.IsMatch(name) || PureSeasonRegex.IsMatch(name))
            {
                named++;
            }
            else if (TitledSeasonRegex.Match(name) is { Success: true } titled)
            {
                named++;
                titles.Add(BracketedGroupRegex.Replace(titled.Groups[1].Value, " ").Trim(' ', '.', '_', '-'));
            }
            else if (OrdinalRegex.Match(name) is { Success: true } ordinal)
            {
                ordinals.Add(int.Parse(ordinal.Groups["n"].Value));
            }
            else
            {
                return false;
            }
        }

        if (titles.Count > 1)
            return false; // "Show A S1" beside "Show B S2": two series

        if (ordinals.Count == 0)
            return true;

        // Running numbers: at least two parts in all, and no number twice. Gaps are fine: a
        // viewer may only have parts 1, 2 and 10 of something.
        return ordinals.Count + named >= 2
            && ordinals.Distinct().Count() == ordinals.Count;
    }
}
