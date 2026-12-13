using System;
using System.Collections.Generic;

namespace OffPlay.Core.Playlists;

/// <summary>
/// Natural (human) string ordering: embedded digit runs compare numerically,
/// so "Ep 2" sorts before "Ep 10" (plan: "Sort with natural sort, so Ep 2
/// comes before Ep 10"). Case-insensitive, culture-invariant, ordinal for text.
/// </summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    public static readonly NaturalStringComparer Instance = new();

    private NaturalStringComparer() { }

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        int ix = 0, iy = 0;
        while (ix < x.Length && iy < y.Length)
        {
            char cx = x[ix], cy = y[iy];

            if (char.IsDigit(cx) && char.IsDigit(cy))
            {
                // Consume both digit runs, then compare them as numbers.
                int sx = ix, sy = iy;
                while (ix < x.Length && char.IsDigit(x[ix])) ix++;
                while (iy < y.Length && char.IsDigit(y[iy])) iy++;

                string dx = x[sx..ix].TrimStart('0');
                string dy = y[sy..iy].TrimStart('0');

                // Fewer significant digits means the smaller number; equal length falls through to ordinal.
                int cmp = dx.Length.CompareTo(dy.Length);
                if (cmp != 0) return cmp;

                cmp = string.CompareOrdinal(dx, dy);
                if (cmp != 0) return cmp;
            }
            else
            {
                int cmp = char.ToLowerInvariant(cx).CompareTo(char.ToLowerInvariant(cy));
                if (cmp != 0) return cmp;
                ix++;
                iy++;
            }
        }

        // Whatever has leftover characters sorts last.
        return (x.Length - ix).CompareTo(y.Length - iy);
    }
}
