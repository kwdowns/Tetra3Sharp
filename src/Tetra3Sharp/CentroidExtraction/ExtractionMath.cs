// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>The shared helpers of <c>centroid_extraction/mod.rs</c>.</summary>
internal static class ExtractionMath
{
    /// <summary>
    /// Upper-midpoint order statistic <c>v[len/2]</c> (selection in place, <c>total_cmp</c>); 0 for
    /// an empty slice.
    /// </summary>
    public static float MidpointF32(Span<float> values)
    {
        if (values.IsEmpty) return 0f;
        return Select.Nth(values, values.Length / 2);
    }

    /// <summary>
    /// Median (selection in place): even lengths average <c>v[n/2]</c> and the max of the lower
    /// partition, <c>(prev + nth) / 2</c> in f32. 0 for an empty slice.
    /// </summary>
    public static float MedianF32(Span<float> values)
    {
        if (values.IsEmpty) return 0f;
        int n = values.Length;
        float nth = Select.Nth(values, n / 2);
        if (n % 2 == 0)
        {
            float prev = float.NegativeInfinity;
            ReadOnlySpan<float> lower = values[..(n / 2)];
            for (int i = 0; i < lower.Length; i++) prev = RustMath.Max(prev, lower[i]);
            return (prev + nth) / 2.0f;
        }
        return nth;
    }

    /// <summary>
    /// Elongation ratio <c>√(λmax/λmin)</c> of the 2×2 covariance <c>[[cxx, cxy], [cxy, cyy]]</c>,
    /// λmin floored at 1e-12/2.
    /// </summary>
    public static float ElongationFromCov(double cxx, double cyy, double cxy)
    {
        double trace = cxx + cyy;
        double det = (cxx * cyy) - (cxy * cxy);
        double disc = Math.Sqrt(RustMath.Max((trace * trace) - (4.0 * det), 0.0));
        double lambdaMax = (trace + disc) / 2.0;
        double lambdaMin = RustMath.Max(trace - disc, 1e-12) / 2.0;
        return (float)Math.Sqrt(lambdaMax / lambdaMin);
    }

    /// <summary>
    /// Sub-pixel peak offset <c>(x_off, y_off)</c> from a 2-D quadratic fit to the 3×3 neighbourhood
    /// <paramref name="v"/> (row-major, <c>v[(dy + 1)·3 + dx + 1]</c>); false when degenerate or
    /// beyond half a pixel.
    /// </summary>
    public static bool QuadraticPeakOffset(ReadOnlySpan<double> v, out double xOff, out double yOff)
    {
        // v(dy, dx) = v[(dy + 1) * 3 + dx + 1]
        double vC = v[4], vE = v[5], vW = v[3], vS = v[7], vN = v[1];
        double vSE = v[8], vSW = v[6], vNE = v[2], vNW = v[0];
        double b = (vE - vW) / 2.0;
        double cCoeff = (vS - vN) / 2.0;
        double d = (vE + vW - (2.0 * vC)) / 2.0;
        double f = (vS + vN - (2.0 * vC)) / 2.0;
        double e = (vSE - vSW - vNE + vNW) / 4.0;

        double denom = (4.0 * d * f) - (e * e);
        xOff = 0;
        yOff = 0;
        if (Math.Abs(denom) <= 1e-10) return false;
        double x = ((e * cCoeff) - (2.0 * f * b)) / denom;
        double y = ((e * b) - (2.0 * d * cCoeff)) / denom;
        if (Math.Abs(x) <= 0.5 && Math.Abs(y) <= 0.5)
        {
            xOff = x;
            yOff = y;
            return true;
        }
        return false;
    }

    /// <summary>
    /// 3×3 parabola refinement at the integer peak, gated as in both paths: ≥ 5 pixels, peak off the
    /// border, and the fitted position within 0.5 px of the CoM. Fits log intensity when all nine
    /// samples are positive. False keeps the CoM.
    /// </summary>
    public static bool AcceptedPeakRefine<TS>(int npix, int pc, int pr, int w, int h, double comX, double comY, ref TS v, out double qx, out double qy)
        where TS : IPeakSampler
    {
        qx = 0;
        qy = 0;
        if (npix < 5 || pc < 1 || pr < 1 || pc + 1 >= w || pr + 1 >= h) return false;
        Span<double> vals = stackalloc double[9];
        bool allPositive = true;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                double val = v.V(dy, dx);
                vals[((dy + 1) * 3) + dx + 1] = val;
                allPositive &= val > 0.0;
            }
        }
        if (allPositive)
        {
            for (int i = 0; i < 9; i++) vals[i] = Math.Log(vals[i]);
        }
        if (!QuadraticPeakOffset(vals, out double xOff, out double yOff)) return false;
        double x = pc + xOff;
        double y = pr + yOff;
        double distSq = ((x - comX) * (x - comX)) + ((y - comY) * (y - comY));
        if (distSq < 0.25)
        {
            qx = x;
            qy = y;
            return true;
        }
        return false;
    }

    /// <summary>
    /// DAOFIND-style sharpness <c>(peak − mean(in-bounds 8 neighbours)) / peak</c>; false when the
    /// peak is non-positive or has no in-bounds neighbour.
    /// </summary>
    public static bool PeakSharpness<TS>(int pc, int pr, int w, int h, ref TS v, out double sharpness)
        where TS : IPeakSampler
    {
        sharpness = 0;
        double peak = v.V(0, 0);
        if (peak <= 0.0) return false;
        double sum = 0.0;
        uint n = 0;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dy == 0 && dx == 0) continue;
                long rr = (long)pr + dy;
                long cc = (long)pc + dx;
                if (rr < 0 || cc < 0 || rr >= h || cc >= w) continue;
                sum += v.V(dy, dx);
                n++;
            }
        }
        if (n == 0) return false;
        sharpness = (peak - (sum / n)) / peak;
        return true;
    }

    /// <summary>
    /// Shared tail of the per-region pipeline: the sharpness gate, the peak refinement (skipped when
    /// saturated) and assembly in centre-origin coordinates. False when rejected as a hot pixel.
    /// </summary>
    public static bool FinishRegion<TS>(
        int npix,
        int pc,
        int pr,
        int w,
        int h,
        double comX,
        double comY,
        double cxx,
        double cyy,
        double cxy,
        double mass,
        bool saturated,
        float? maxSharpness,
        float cx,
        float cy,
        ref TS v,
        out Centroid centroid)
        where TS : IPeakSampler
    {
        centroid = default;
        if (maxSharpness is float maxSharp)
        {
            if (PeakSharpness(pc, pr, w, h, ref v, out double s) && s > maxSharp) return false;
        }
        double fx = comX;
        double fy = comY;
        if (!saturated && AcceptedPeakRefine(npix, pc, pr, w, h, fx, fy, ref v, out double qx, out double qy))
        {
            fx = qx;
            fy = qy;
        }
        centroid = new Centroid(
            (float)fx - cx,
            (float)fy - cy,
            (float)mass,
            new Matrix2F((float)cxx, (float)cxy, (float)cxy, (float)cyy));
        return true;
    }

    /// <summary>Validate that a raw pixel buffer matches the claimed dimensions (Rust <c>check_pixel_len</c>).</summary>
    public static string? CheckPixelLen(int len, int width, int height)
    {
        if (width < 0 || height < 0)
        {
            return $"image dimensions {width}x{height} are negative";
        }
        long expected = (long)width * height;
        if (expected > int.MaxValue)
        {
            return $"image dimensions {width}x{height} overflow usize";
        }
        if (len != expected)
        {
            return $"Pixel data length ({len}) does not match width*height ({width}x{height}={expected})";
        }
        return null;
    }
}
