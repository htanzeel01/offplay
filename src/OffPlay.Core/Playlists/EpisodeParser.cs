using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace OffPlay.Core.Playlists;

/// <summary>A file name's episode numbers, plus the show it appears to belong to.</summary>
/// <param name="Info">Season and episode, or <see cref="EpisodeInfo.None"/>.</param>
/// <param name="SeriesKey">The text before the episode number, normalised ("[Group] My.Show - 05" gives
/// "my show"). Empty when the number comes first or nothing was parsed. Two shows that share a
/// folder have different keys.</param>
public sealed record ParsedName(EpisodeInfo Info, string SeriesKey)
{
    /// <summary>The same text as <see cref="SeriesKey"/> with its capitals kept ("My Show"): what
    /// the library calls a series when most of its files agree on it.</summary>
    public string SeriesTitle { get; init; } = string.Empty;
}

/// <summary>
/// Extracts season/episode numbers from a video's file name —
/// plan Phase 1: "Parse episode patterns (S01E02, 1x02, - 02 -) to fix order
/// when names are messy."
///
/// Recognised patterns, most specific first:
///   1. SxxEyy   — "Show S01E02.mkv", "show.s01e05.720p.x265.mkv", "Show S01E01E02" (first of a pair)
///   2. NxEee    — "Farscape 1x03.mkv"
///   3. Ep/E —  "Ep 02", "Episode 9", "ep12", "Show E07"
///   4. A number after a spaced dash — "Show - 23 - Title", "[Group] Show - 720 [1080p]".
///      This is the usual anime naming, so the number is taken as it stands.
///   5. Any other numeric group surrounded by separators — "[04]", "(05)", "Show 25", "001 Title"
///
/// A release version glued to the number ("05v2") is ignored in every pattern.
///
/// Guardrails for pattern 5: frame rates ("23.976", "60 fps") are removed first; a number
/// that looks like a resolution (480, 720, …) loses to any other candidate and is ignored
/// inside brackets; bare numbers are capped at three digits so years ("2023") stay inert.
/// Frame-rate-sized numbers on their own (23, 24, 25, 29, 30, 50, 59, 60) are ordinary
/// episode numbers.
///
/// Pattern 5 is ambiguous for one name alone ("91 Days 04", "001 The 3 Heroes"), so
/// <see cref="ParseFolder"/> settles it with the rest of the folder: a number that leads most
/// names and differs from file to file is the episode; a number most names share is part of
/// the title.
/// </summary>
public sealed class EpisodeParser
{
    private static readonly HashSet<int> ResolutionLikeNumbers = new()
    {
        120, 240, 360, 480, 576, 720, 1080, 1440, 2160, 4320,
    };

    // A second episode of a double ("E01E02", "E01-E02") and a release version ("v2") may follow the number.
    private const string AfterNumber = @"(?:[\s._\-]*e\d{1,4})*(?:v\d{1,2})?(?![a-z0-9])";

    private static readonly Regex SeasonEpisodeRegex = new(
        @"(?<![a-z0-9])s(\d{1,4})[\s._\-]*e(\d{1,4})" + AfterNumber,
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SeasonByEpisodeRegex = new(
        @"(?<![a-z0-9])(\d{1,2})x(\d{1,4})(?:v\d{1,2})?(?![a-z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex EpisodeWordRegex = new(
        @"(?<![a-z0-9])ep?(?:isode)?[\s._\-]*(\d{1,4})" + AfterNumber,
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // "Show - 23 - Title": a dash with whitespace (or the start of the name) before it.
    private static readonly Regex DashNumberRegex = new(
        @"(?<=(?:^|\s)[-–—]\s*)(\d{1,4})(?:v\d{1,2})?(?![0-9a-z])(?=[\s._\-\[\(\]\)]|$)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SeparatedNumberRegex = new(
        @"(?<=^|[\s._\-\[\(])(\d{1,3})(?:v\d{1,2})?(?![0-9a-z])(?=[\s._\-\]\)]|$)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // "23.976", "29.97 fps", "24 fps" — frame rates, never episodes.
    private static readonly Regex FrameRateRegex = new(
        @"(?<![0-9a-z])(?:(?:23\.976|23\.98|29\.97|59\.94|119\.88)(?:\s*fps)?|\d{2,3}(?:\.\d+)?\s*fps)(?![a-z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex BracketedGroupRegex = new(@"\[[^\]]*\]|\([^\)]*\)", RegexOptions.Compiled);

    private static readonly Regex SeparatorRunRegex = new(@"[\s._\-–—]+", RegexOptions.Compiled);

    /// <summary>A separated number in a name that patterns 1–4 did not settle.</summary>
    private readonly record struct Candidate(int Number, int Index, bool Leading, bool ResolutionLike, bool Bracketed);

    /// <summary>One name, read as far as it can be without its folder.</summary>
    private sealed record Draft(string Name, EpisodeInfo? Settled, int TokenIndex, IReadOnlyList<Candidate> Candidates);

    /// <summary>Parses one file name on its own (without needing the file to exist).</summary>
    public EpisodeInfo Parse(string fileName)
    {
        var draft = Read(fileName);
        return draft.Settled ?? (Choose(draft.Candidates) is { } chosen ? new EpisodeInfo(null, chosen.Number) : EpisodeInfo.None);
    }

    /// <summary>Parses the names of one folder together; results are in the order given.</summary>
    public IReadOnlyList<ParsedName> ParseFolder(IReadOnlyList<string> fileNames)
    {
        var drafts = fileNames.Select(Read).ToList();
        var open = drafts.Where(d => d.Settled is null && d.Candidates.Count > 0).ToList();

        // Number-first naming ("001 Title", "002 Title"): most names lead with a number and the numbers differ.
        var leading = open.Where(d => d.Candidates[0].Leading).ToList();
        bool numberFirst = leading.Count >= 2
            && leading.Count * 10 >= open.Count * 6
            && leading.Select(d => d.Candidates[0].Number).Distinct().Count() * 10 >= leading.Count * 9;

        // A number most names share ("91 Days 04", "Mob Psycho 100 05") belongs to the title.
        int shareNeeded = Math.Max(2, (int)Math.Ceiling(open.Count * 0.6));
        var titleNumbers = open
            .SelectMany(d => d.Candidates.Select(c => c.Number).Distinct())
            .GroupBy(number => number)
            .Where(group => group.Count() >= shareNeeded)
            .Select(group => group.Key)
            .ToHashSet();

        var results = new List<ParsedName>(drafts.Count);
        foreach (var draft in drafts)
        {
            if (draft.Settled is { } settled)
            {
                results.Add(Named(settled, draft.Name, draft.TokenIndex));
                continue;
            }

            Candidate? chosen;
            if (numberFirst && draft.Candidates.Count > 0 && draft.Candidates[0].Leading)
                chosen = draft.Candidates[0];
            else if (open.Count >= 2)
                chosen = Choose(WithoutTitleNumbers(draft.Candidates, titleNumbers));
            else
                chosen = Choose(draft.Candidates);

            results.Add(chosen is { } candidate
                ? Named(new EpisodeInfo(null, candidate.Number), draft.Name, candidate.Index)
                : new ParsedName(EpisodeInfo.None, string.Empty));
        }

        return results;
    }

    private static Draft Read(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);

        var match = SeasonEpisodeRegex.Match(name);
        if (match.Success)
            return Settled(name, new EpisodeInfo(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value)), match.Index);

        match = SeasonByEpisodeRegex.Match(name);
        if (match.Success)
            return Settled(name, new EpisodeInfo(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value)), match.Index);

        match = EpisodeWordRegex.Match(name);
        if (match.Success)
            return Settled(name, new EpisodeInfo(null, int.Parse(match.Groups[1].Value)), match.Index);

        // Blank frame rates out, keeping every other character where it was.
        string cleaned = FrameRateRegex.Replace(name, m => new string(' ', m.Length));

        for (match = DashNumberRegex.Match(cleaned); match.Success; match = match.NextMatch())
        {
            int number = int.Parse(match.Groups[1].Value);
            bool looksLikeYear = match.Groups[1].Length == 4 && number is >= 1900 and <= 2099;
            if (!looksLikeYear)
                return Settled(name, new EpisodeInfo(null, number), match.Index);
        }

        var candidates = new List<Candidate>();
        for (match = SeparatedNumberRegex.Match(cleaned); match.Success; match = match.NextMatch())
        {
            int number = int.Parse(match.Groups[1].Value);
            candidates.Add(new Candidate(
                number,
                match.Index,
                Leading: match.Index == 0,
                ResolutionLike: ResolutionLikeNumbers.Contains(number),
                Bracketed: IsBracketed(cleaned, match)));
        }

        return new Draft(name, null, -1, candidates);

        static Draft Settled(string name, EpisodeInfo info, int tokenIndex) => new(name, info, tokenIndex, []);
    }

    /// <summary>
    /// The episode among a name's separated numbers: one inside the name before one that leads it
    /// ("91 Days 04" is episode 4), anything before a resolution-sized number, and a resolution-sized
    /// number only when it is all there is and not in brackets ("One Piece 720.mkv").
    /// </summary>
    private static Candidate? Choose(IReadOnlyList<Candidate> candidates)
    {
        foreach (var candidate in candidates)
        {
            if (!candidate.ResolutionLike && !candidate.Leading)
                return candidate;
        }

        foreach (var candidate in candidates)
        {
            if (!candidate.ResolutionLike)
                return candidate;
        }

        foreach (var candidate in candidates)
        {
            if (!candidate.Bracketed)
                return candidate;
        }

        return null;
    }

    /// <summary>
    /// Drops each title number once, at its first appearance, so an episode whose number equals
    /// the title's ("3-gatsu no Lion 03") keeps its own.
    /// </summary>
    private static List<Candidate> WithoutTitleNumbers(IReadOnlyList<Candidate> candidates, HashSet<int> titleNumbers)
    {
        var dropped = new HashSet<int>();
        var kept = new List<Candidate>(candidates.Count);

        foreach (var candidate in candidates)
        {
            if (titleNumbers.Contains(candidate.Number) && dropped.Add(candidate.Number))
                continue;

            kept.Add(candidate);
        }

        return kept;
    }

    private static ParsedName Named(EpisodeInfo info, string name, int tokenIndex)
        => new(info, SeriesKeyOf(name, tokenIndex)) { SeriesTitle = SeriesTitleOf(name, tokenIndex) };

    private static string SeriesKeyOf(string name, int tokenIndex)
    {
        if (tokenIndex <= 0)
            return string.Empty;

        string prefix = BracketedGroupRegex.Replace(name[..tokenIndex], " ");
        return SeparatorRunRegex.Replace(prefix, " ").Trim().ToLowerInvariant();
    }

    /// <summary>
    /// The title as a person would write it: "Dr. Stone - " gives "Dr. Stone", and a name that
    /// uses dots or underscores for spaces ("Dragonball.Z.-.") gives "Dragonball Z".
    /// </summary>
    private static string SeriesTitleOf(string name, int tokenIndex)
    {
        if (tokenIndex <= 0)
            return string.Empty;

        string prefix = BracketedGroupRegex.Replace(name[..tokenIndex], " ").Trim();
        if (!prefix.Contains(' '))
            prefix = prefix.Replace('.', ' ').Replace('_', ' ');

        prefix = Regex.Replace(prefix, @"\s{2,}", " ");
        return prefix.Trim(' ', '-', '–', '—', '_').TrimEnd('.').Trim();
    }

    private static bool IsBracketed(string name, Match match)
    {
        char before = match.Index > 0 ? name[match.Index - 1] : ' ';
        int end = match.Index + match.Length;
        char after = end < name.Length ? name[end] : ' ';
        return before is '[' or '(' || after is ']' or ')';
    }
}
