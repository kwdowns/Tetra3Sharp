namespace Tetra3Sharp;

// Array forms of PixelToWorld / WorldToPixel: element by element through the scalar transforms,
// with the results of the tetra3rs Python binding's array forms.
public sealed partial class Solution
{
    /// <summary>The positive quiet NaN (.NET's <see cref="double.NaN"/> has the sign bit set).</summary>
    private static readonly double PositiveNaN = BitConverter.Int64BitsToDouble(0x7FF8_0000_0000_0000);

    /// <summary>
    /// <see cref="PixelToWorld(double, double)"/> for each (<paramref name="x"/>[i], <paramref name="y"/>[i]),
    /// writing degrees to <paramref name="raDeg"/>[i] and <paramref name="decDeg"/>[i] (the
    /// transform is defined everywhere, so it writes no NaN of its own).
    /// </summary>
    /// <exception cref="ArgumentException">The input lengths differ, or an output is shorter than the input.</exception>
    public void PixelToWorld(ReadOnlySpan<double> x, ReadOnlySpan<double> y, Span<double> raDeg, Span<double> decDeg)
    {
        CheckLengths(x.Length, y.Length, raDeg.Length, decDeg.Length, "x and y arrays must have the same length");
        for (int i = 0; i < x.Length; i++)
        {
            (raDeg[i], decDeg[i]) = PixelToWorld(x[i], y[i]);
        }
    }

    /// <summary>
    /// <see cref="WorldToPixel(double, double, out double, out double)"/> for each
    /// (<paramref name="raDeg"/>[i], <paramref name="decDeg"/>[i]), writing centred pixel coordinates to
    /// <paramref name="x"/>[i] and <paramref name="y"/>[i], or NaN for both where the point is behind the
    /// camera.
    /// </summary>
    /// <exception cref="ArgumentException">The input lengths differ, or an output is shorter than the input.</exception>
    public void WorldToPixel(ReadOnlySpan<double> raDeg, ReadOnlySpan<double> decDeg, Span<double> x, Span<double> y)
    {
        CheckLengths(raDeg.Length, decDeg.Length, x.Length, y.Length, "ra_deg and dec_deg arrays must have the same length");
        for (int i = 0; i < raDeg.Length; i++)
        {
            if (WorldToPixel(raDeg[i], decDeg[i], out double px, out double py))
            {
                x[i] = px;
                y[i] = py;
            }
            else
            {
                x[i] = PositiveNaN;
                y[i] = PositiveNaN;
            }
        }
    }

    private static void CheckLengths(int a, int b, int outA, int outB, string mismatch)
    {
        if (a != b) throw new ArgumentException(mismatch);
        if (outA < a || outB < a) throw new ArgumentException($"the output spans must hold at least {a} elements");
    }
}
