using OffPlay.Core.Markers;

namespace OffPlay.Detection;

/// <summary>One neighbour's opinion of where a section sits in an episode (seconds in that episode).</summary>
public sealed record SectionCandidate(double StartSeconds, double EndSeconds, double Similarity, bool Overlong = false);

/// <summary>The section an episode's neighbours agree on, and how far to trust it.</summary>
public sealed record ConsensusSection(double StartSeconds, double EndSeconds, double Confidence, int Votes);

/// <summary>
/// Each episode is compared with up to four neighbours. A section two of them place at the same
/// spot is trusted enough to skip automatically; a section only one of them found gets a button.
/// </summary>
public static class SectionConsensus
{
    /// <summary>Two opinions agree when both edges are within this many seconds.</summary>
    public const double AgreementToleranceSeconds = 3.0;

    /// <summary>Ceiling for a section only one neighbour found, and for one longer than the heuristics allow.</summary>
    public const double UnconfirmedCeiling = 0.8;

    public const double OverlongCeiling = 0.6;

    /// <summary>Confirmed sections start at the auto-skip threshold.</summary>
    private const double Confirmed = Marker.AutoSkipConfidenceThreshold;

    public static ConsensusSection? Resolve(IReadOnlyList<SectionCandidate> candidates)
    {
        List<SectionCandidate>? best = null;

        foreach (SectionCandidate candidate in candidates)
        {
            var group = candidates
                .Where(other => Math.Abs(other.StartSeconds - candidate.StartSeconds) <= AgreementToleranceSeconds
                    && Math.Abs(other.EndSeconds - candidate.EndSeconds) <= AgreementToleranceSeconds)
                .ToList();

            if (best is null
                || group.Count > best.Count
                || (group.Count == best.Count && group.Average(c => c.Similarity) > best.Average(c => c.Similarity)))
            {
                best = group;
            }
        }

        if (best is null)
            return null;

        // The middle opinion; with an even count, the later start and the earlier end, so a
        // skip never starts before the section or lands past it.
        var starts = best.Select(c => c.StartSeconds).Order().ToList();
        var ends = best.Select(c => c.EndSeconds).Order().ToList();
        double start = starts[starts.Count / 2];
        double end = ends[(ends.Count - 1) / 2];
        if (end <= start)
            return null;

        double similarity = best.Average(c => c.Similarity);
        double confidence = best.Count >= 2
            ? Confirmed + ((1 - Confirmed) * Math.Clamp((similarity - 0.8) / 0.2, 0, 1))
            : 0.5 + ((UnconfirmedCeiling - 0.5) * Math.Clamp(similarity, 0, 1));

        if (best.Count(c => c.Overlong) * 2 > best.Count)
            confidence = Math.Min(confidence, OverlongCeiling);

        return new ConsensusSection(start, end, confidence, best.Count);
    }
}
