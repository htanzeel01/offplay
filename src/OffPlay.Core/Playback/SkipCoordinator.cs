using OffPlay.Core.Markers;

namespace OffPlay.Core.Playback;

/// <summary>Auto-skip behaviour for one playback of one file (resolved settings + freshness context).</summary>
public sealed record SkipOptions(bool AutoSkipIntro, bool AutoSkipCredits, bool SkipIntroInFirstEpisodeOfSeason);

/// <summary>
/// Drives the plan's Phase-2 skip features over one file's markers:
/// a manual Skip button appears inside any known intro/credits section, while
/// automatic skipping honours the guardrails — trusted markers only, no
/// re-skip after the user seeks back into a section, optional
/// "not in the season's first episode" rule, and no last-second skips.
/// </summary>
public sealed class SkipCoordinator
{
    private const double SkipMarginSeconds = 2;

    private readonly IReadOnlyList<Marker> _markers;
    private readonly SkipOptions _options;
    private readonly bool _isFirstEpisodeOfSeason;
    private readonly HashSet<Marker> _autoSkipped = new();

    public SkipCoordinator(IReadOnlyList<Marker> markers, SkipOptions options, bool isFirstEpisodeOfSeason)
    {
        _markers = markers;
        _options = options;
        _isFirstEpisodeOfSeason = isFirstEpisodeOfSeason;
    }

    public IReadOnlyList<Marker> Markers => _markers;

    /// <summary>The skip-button marker at a playhead position — trusted or not (tier 4 gets a button only).</summary>
    public Marker? MarkerAt(double positionSeconds)
    {
        foreach (var marker in _markers)
        {
            if (positionSeconds >= marker.StartSeconds && positionSeconds < marker.EndSeconds)
                return marker;
        }

        return null;
    }

    /// <summary>A marker that should be skipped automatically right now, or null.</summary>
    public Marker? EvaluateAutoSkip(double positionSeconds)
    {
        foreach (var marker in _markers)
        {
            if (!marker.IsTrustedForAutoSkip)
                continue;

            if (_autoSkipped.Contains(marker))
                continue; // the user sought back deliberately — plan: not skipped again

            if (marker.Kind == MarkerKind.Intro)
            {
                if (!_options.AutoSkipIntro)
                    continue;
                if (_isFirstEpisodeOfSeason && !_options.SkipIntroInFirstEpisodeOfSeason)
                    continue; // plan's optional first-episode rule
            }
            else
            {
                if (!_options.AutoSkipCredits)
                    continue;
            }

            if (positionSeconds >= marker.StartSeconds && positionSeconds < marker.EndSeconds - SkipMarginSeconds)
                return marker;
        }

        return null;
    }

    /// <summary>Records an auto-skip so the same marker never triggers twice in one playback.</summary>
    public void MarkAutoSkipped(Marker marker) => _autoSkipped.Add(marker);
}
