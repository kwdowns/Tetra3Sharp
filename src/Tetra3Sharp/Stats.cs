// Ported to C# from tetra3 0.14.0 (src/stats.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;

namespace Tetra3Sharp;

/// <summary>Small robust-statistics helpers shared by the WCS refinement and the distortion fitters.</summary>
internal static class Stats
{
    /// <summary>Scale factor turning a median absolute deviation into a Gaussian σ estimate.</summary>
    internal const double MadScale = 1.4826;

    /// <summary>
    /// Median and MAD-derived σ estimate (<c>MadScale · MAD</c>) of <paramref name="vals"/>.
    /// Both order statistics use the sorted midpoint <c>v[len / 2]</c>, selected via partial
    /// ordering rather than a full sort, under <c>f64::total_cmp</c> (NaNs after every finite
    /// value). <paramref name="vals"/> is reordered in place; an empty span yields (0, 0).
    /// </summary>
    internal static (double Median, double Sigma) MedianMadSigma(Span<double> vals)
    {
        if (vals.IsEmpty)
        {
            return (0.0, 0.0);
        }

        int mid = vals.Length / 2;
        double median = Select.Nth(vals, mid);
        for (int i = 0; i < vals.Length; i++)
        {
            vals[i] = Math.Abs(vals[i] - median);
        }

        return (median, MadScale * Select.Nth(vals, mid));
    }
}
