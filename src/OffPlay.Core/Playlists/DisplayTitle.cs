using System.IO;
using System.Text.RegularExpressions;

namespace OffPlay.Core.Playlists;

/// <summary>
/// Turns a file name into something to show a viewer: no extension, no release tags.
/// "Show - S01 E002 - Reunions (1080p BluRay - QUAD Audio).mkv" becomes "Show - S01 E002 - Reunions".
/// </summary>
public static class DisplayTitle
{
    // Bracketed groups: "[Group]", "[1080p]", "[A1B2C3D4]".
    private static readonly Regex SquareTagRegex = new(@"\[[^\]]*\]", RegexOptions.Compiled);

    // Parenthesised groups that carry release details rather than part of the title.
    private static readonly Regex RoundTagRegex = new(
        @"\((?=[^)]*(?:\d{3,4}[pi]\b|\bblu-?ray\b|\bbd(?:rip)?\b|\bweb(?:-?dl|rip)?\b|\bdvd(?:rip)?\b|\bhdtv\b|\bx26[45]\b|\bh\.?26[45]\b|\bhevc\b|\bavc\b|\baac\b|\bac3\b|\bflac\b|\bopus\b|\bdual\b|\bmulti\b|\baudio\b|\b10-?bit\b|\bremux\b))[^)]*\)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Dotted or spaced scene tags from the first resolution/source token to the end.
    private static readonly Regex TrailingSceneTagsRegex = new(
        @"[\s._-]+(?:\d{3,4}[pi]|blu-?ray|bdrip|web-?dl|webrip|hdtv|dvdrip|x26[45]|h\.?26[45]|hevc)\b.*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string FromFileName(string fileName)
    {
        string name = Path.GetFileNameWithoutExtension(fileName);
        string original = name;

        name = SquareTagRegex.Replace(name, " ");
        name = RoundTagRegex.Replace(name, " ");
        name = TrailingSceneTagsRegex.Replace(name, "");

        // Dots and underscores used as spaces: "Show.S01E02.Title" → "Show S01E02 Title".
        if (!name.Contains(' '))
            name = name.Replace('.', ' ').Replace('_', ' ');

        name = Regex.Replace(name, @"\s{2,}", " ").Trim(' ', '-', '_', '.');

        return name.Length > 0 ? name : original;
    }
}
