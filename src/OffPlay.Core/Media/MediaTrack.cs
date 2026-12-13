using System.Globalization;

namespace OffPlay.Core.Media;

public enum MediaTrackKind
{
    Video,
    Audio,
    Subtitle,
}

/// <summary>One selectable stream of the playing file, as the engine reports it.</summary>
public sealed record MediaTrack(
    int Id,
    MediaTrackKind Kind,
    string? Language,
    string? Title,
    string? Codec,
    int? Channels,
    bool Selected)
{
    private static readonly Dictionary<string, string> LanguageNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["eng"] = "English", ["en"] = "English",
        ["jpn"] = "Japanese", ["ja"] = "Japanese",
        ["spa"] = "Spanish", ["es"] = "Spanish",
        ["fre"] = "French", ["fra"] = "French", ["fr"] = "French",
        ["ger"] = "German", ["deu"] = "German", ["de"] = "German",
        ["ita"] = "Italian", ["it"] = "Italian",
        ["por"] = "Portuguese", ["pt"] = "Portuguese",
        ["rus"] = "Russian", ["ru"] = "Russian",
        ["kor"] = "Korean", ["ko"] = "Korean",
        ["chi"] = "Chinese", ["zho"] = "Chinese", ["zh"] = "Chinese",
        ["ara"] = "Arabic", ["ar"] = "Arabic",
        ["hin"] = "Hindi", ["hi"] = "Hindi",
        ["urd"] = "Urdu", ["ur"] = "Urdu",
        ["tur"] = "Turkish", ["tr"] = "Turkish",
        ["pol"] = "Polish", ["pl"] = "Polish",
        ["dut"] = "Dutch", ["nld"] = "Dutch", ["nl"] = "Dutch",
        ["und"] = "Unknown",
    };

    /// <summary>What a viewer reads in the track menu: "Japanese · Mono · AC3", "English · Signs &amp; Songs".</summary>
    public string Label
    {
        get
        {
            var parts = new List<string>();

            if (!string.IsNullOrWhiteSpace(Language))
                parts.Add(LanguageNames.TryGetValue(Language, out var name) ? name : Language.ToUpperInvariant());

            if (!string.IsNullOrWhiteSpace(Title))
                parts.Add(Title.Trim());

            if (Kind == MediaTrackKind.Audio)
            {
                // Many files title a track "Stereo" or "5.1": say it once.
                if (ChannelLayout(Channels) is { } layout
                    && !parts.Contains(layout, StringComparer.OrdinalIgnoreCase))
                {
                    parts.Add(layout);
                }

                if (!string.IsNullOrWhiteSpace(Codec))
                    parts.Add(Codec.ToUpperInvariant());
            }

            return parts.Count > 0
                ? string.Join(" · ", parts)
                : "Track " + Id.ToString(CultureInfo.InvariantCulture);
        }
    }

    private static string? ChannelLayout(int? channels) => channels switch
    {
        1 => "Mono",
        2 => "Stereo",
        6 => "5.1",
        8 => "7.1",
        null or <= 0 => null,
        _ => channels.Value.ToString(CultureInfo.InvariantCulture) + " ch",
    };
}

/// <summary>
/// A viewer's track choice, remembered per series so the next episode (and the next
/// session) uses the same audio and subtitles. Stored as "id|language", or "off".
/// </summary>
public sealed record TrackPreference(int Id, string? Language, bool Off = false)
{
    public static readonly TrackPreference Disabled = new(0, null, Off: true);

    public static TrackPreference From(MediaTrack track) => new(track.Id, track.Language);

    public string Serialize()
        => Off ? "off" : Id.ToString(CultureInfo.InvariantCulture) + "|" + (Language ?? "");

    public static TrackPreference? Parse(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
            return null;

        if (stored == "off")
            return Disabled;

        string[] parts = stored.Split('|', 2);
        if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || id <= 0)
            return null;

        string? language = parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null;
        return new TrackPreference(id, language);
    }

    /// <summary>
    /// The track of <paramref name="kind"/> this preference points at in another file:
    /// the same position when its language still matches, otherwise the first track in
    /// that language. Null when nothing fits (leave the engine's own choice alone).
    /// </summary>
    public MediaTrack? Resolve(IEnumerable<MediaTrack> tracks, MediaTrackKind kind)
    {
        if (Off)
            return null;

        var candidates = tracks.Where(t => t.Kind == kind).ToList();

        var samePosition = candidates.FirstOrDefault(t => t.Id == Id);
        if (samePosition is not null && SameLanguage(samePosition.Language, Language))
            return samePosition;

        return Language is null
            ? null
            : candidates.FirstOrDefault(t => SameLanguage(t.Language, Language));
    }

    private static bool SameLanguage(string? a, string? b)
        => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);
}
