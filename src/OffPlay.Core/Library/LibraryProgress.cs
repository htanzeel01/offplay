using System;
using System.Collections.Generic;
using System.Linq;
using OffPlay.Core.Playlists;

namespace OffPlay.Core.Library;

/// <summary>One episode of a library series with what the store knows about it.</summary>
/// <param name="WatchedUtc">When it was finished, or null. Timestamps are the store's
/// "yyyy-MM-dd HH:mm:ss" strings, which order correctly as text.</param>
/// <param name="ResumeUtc">When its resume position was last saved, or null when there is none.</param>
public sealed record EpisodeProgress(
    string Path,
    string FileName,
    string SeasonPath,
    string SeasonName,
    string? WatchedUtc,
    double ResumeSeconds,
    double DurationSeconds,
    string? ResumeUtc)
{
    /// <summary>In a "Specials" or "OVA" folder: listed with the series, but not part of watching it through.</summary>
    public bool IsExtras { get; init; }

    public string Title => DisplayTitle.FromFileName(FileName);

    public bool Watched => WatchedUtc is not null;

    /// <summary>Stopped part-way: far enough in to be worth resuming, and not as good as finished.</summary>
    public bool InProgress
        => ResumeUtc is not null
        && ResumeSeconds >= 5
        && (DurationSeconds <= 0 || ResumeSeconds < DurationSeconds * 0.95);

    /// <summary>0 to 1: how much has been seen, for a progress bar.</summary>
    public double Fraction
        => InProgress && DurationSeconds > 0 ? Math.Clamp(ResumeSeconds / DurationSeconds, 0, 1)
        : Watched ? 1
        : 0;

    public double RemainingSeconds => InProgress && DurationSeconds > 0 ? Math.Max(0, DurationSeconds - ResumeSeconds) : 0;

    /// <summary>The last time the viewer was in this episode, or null if never.</summary>
    public string? LastActivityUtc
        => string.CompareOrdinal(WatchedUtc, ResumeUtc) >= 0 ? WatchedUtc ?? ResumeUtc : ResumeUtc;
}

/// <summary>Where a series is picked up again.</summary>
/// <param name="Resumes">True: mid-episode, at its saved position. False: the next episode, from its start.</param>
public sealed record ContinuePoint(EpisodeProgress Episode, bool Resumes);

/// <summary>A library series with its episodes in play order and the viewer's progress through them.</summary>
/// <param name="FolderName">The name the folder gives the series, when the viewer has given it another (<paramref name="Name"/>).</param>
/// <param name="HasOwnPoster">The poster is a picture the viewer chose.</param>
public sealed record SeriesProgress(
    string Path,
    string Name,
    string? PosterPath,
    IReadOnlyList<EpisodeProgress> Episodes,
    string? FolderName = null,
    bool HasOwnPoster = false)
{
    /// <summary>The folder the viewer added that this series was found in; series of one added folder can be merged.</summary>
    public string? LibraryFolder { get; init; }

    /// <summary>Other series were merged into this one.</summary>
    public bool IsMerged { get; init; }

    /// <summary>The series this one was split off, or null.</summary>
    public string? SplitFrom { get; init; }

    public int WatchedCount => Episodes.Count(episode => episode.Watched);

    /// <summary>Every episode watched. Extras do not count, unless the series is nothing but extras.</summary>
    public bool Finished
    {
        get
        {
            var main = Episodes.Where(episode => !episode.IsExtras).ToList();
            var counted = main.Count > 0 ? main : Episodes;
            return counted.Count > 0 && counted.All(episode => episode.Watched);
        }
    }

    /// <summary>The last time anything in the series was played, or null for one never started.</summary>
    public string? LastActivityUtc
        => Episodes.Select(episode => episode.LastActivityUtc).Where(time => time is not null).Max(StringComparer.Ordinal);

    /// <summary>Where "Continue watching" goes; null for a series never started or all watched.</summary>
    public ContinuePoint? Continue => LibraryProgress.ContinuePointOf(Episodes);

    /// <summary>What "Play" does: continue, or start at the first episode.</summary>
    public ContinuePoint? PlayPoint
        => Continue ?? (Episodes.Count > 0 ? new ContinuePoint(Episodes[0], Resumes: false) : null);

    /// <summary>The episodes grouped into their season folders, in order.</summary>
    public IReadOnlyList<SeasonProgress> Seasons
    {
        get
        {
            var seasons = new List<SeasonProgress>();
            foreach (var episode in Episodes)
            {
                if (seasons.Count == 0 || !string.Equals(seasons[^1].Path, episode.SeasonPath, StringComparison.OrdinalIgnoreCase))
                    seasons.Add(new SeasonProgress(episode.SeasonPath, episode.SeasonName, new List<EpisodeProgress>()));

                ((List<EpisodeProgress>)seasons[^1].Episodes).Add(episode);
            }

            return seasons;
        }
    }
}

public sealed record SeasonProgress(string Path, string Name, IReadOnlyList<EpisodeProgress> Episodes);

/// <summary>The rule behind "Continue watching".</summary>
public static class LibraryProgress
{
    /// <summary>
    /// Finds the episode the viewer was in most recently. If they stopped part-way, that is where
    /// to continue (from its start, if they had barely begun). If they finished it, continue
    /// with the next episode after it that is not watched yet. Nothing to continue when the series was never started, or nothing is left.
    /// Finishing the last season does not lead on into the extras; being in the extras does.
    /// </summary>
    public static ContinuePoint? ContinuePointOf(IReadOnlyList<EpisodeProgress> episodesInOrder)
    {
        int last = -1;
        for (int i = 0; i < episodesInOrder.Count; i++)
        {
            string? time = episodesInOrder[i].LastActivityUtc;
            if (time is not null && (last < 0 || string.CompareOrdinal(time, episodesInOrder[last].LastActivityUtc) >= 0))
                last = i;
        }

        if (last < 0)
            return null;

        var latest = episodesInOrder[last];
        bool openedLast = latest.ResumeUtc is not null && string.CompareOrdinal(latest.ResumeUtc, latest.WatchedUtc) >= 0;
        if (openedLast && latest.InProgress)
            return new ContinuePoint(latest, Resumes: true);

        // Opened and left within its first seconds: still the episode to watch, from its start.
        if (openedLast && !latest.Watched)
            return new ContinuePoint(latest, Resumes: false);

        for (int i = last + 1; i < episodesInOrder.Count; i++)
        {
            var episode = episodesInOrder[i];
            if (episode.IsExtras && !latest.IsExtras)
                continue;

            if (episode.InProgress)
                return new ContinuePoint(episode, Resumes: true);

            if (!episode.Watched)
                return new ContinuePoint(episode, Resumes: false);
        }

        return null;
    }
}
