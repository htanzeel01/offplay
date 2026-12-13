namespace OffPlay.Core.Playlists;

/// <summary>
/// Season/episode numbers parsed from a file name.
/// Either may be null when the file carries no recognizable pattern
/// (movies, specials, manual rips) — such files order by natural sort.
/// </summary>
public sealed record EpisodeInfo(int? Season, int? Episode)
{
    public static readonly EpisodeInfo None = new(null, null);

    public bool IsParsed => Season is not null || Episode is not null;
}
