// Ported to C# from tetra3 0.14.0 (src/solver/preprocess.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Centroid preprocessing shared by every solve mode: drop non-finite inputs, subtract the optical
/// centre, undistort, order by brightness, and build camera-frame unit vectors at a given pixel
/// scale. Every routine writes into caller-owned spans (the solver's pooled scratch) instead of
/// returning a fresh <c>Vec</c>.
/// </summary>
internal static class Preprocess
{
    /// <summary>
    /// <c>preprocess</c>: subtract CRPIX and undistort every finite centroid, writing the working
    /// centroids (input order minus the dropped entries) and, for each, the index in
    /// <paramref name="input"/> it came from. Non-finite positions, and positions that undistort to
    /// non-finite values, are dropped; a non-finite mass becomes unknown. Parity and the pixel scale
    /// are not applied. Returns the number of working centroids. Both outputs must be at least
    /// <c>input.Length</c> long.
    /// </summary>
    public static int Run(ReadOnlySpan<Centroid> input, in CameraModel cam, Span<Centroid> working, Span<int> origIndices)
    {
        int n = 0;
        for (int idx = 0; idx < input.Length; idx++)
        {
            ref readonly Centroid c = ref input[idx];
            if (!(float.IsFinite(c.X) && float.IsFinite(c.Y))) continue;
            // Subtract optical center offset
            double cx = (double)c.X - cam.CrpixX;
            double cy = (double)c.Y - cam.CrpixY;
            // Undistort (distorted observed → ideal pinhole)
            (double uxd, double uyd) = CameraModel.Undistort(cx, cy);
            float ux = (float)uxd;
            float uy = (float)uyd;
            if (!(float.IsFinite(ux) && float.IsFinite(uy))) continue;
            // A non-finite mass would feed NaN into the brightness sort's comparator; treat as unknown.
            float? mass = c.Mass is float m && float.IsFinite(m) ? m : null;
            working[n] = new Centroid(ux, uy, mass, c.Cov);
            origIndices[n] = idx;
            n++;
        }
        if (n < input.Length && Log.For(LogLevel.Debug) is { } log) Log.DroppedNonFinite(log, input.Length - n);
        return n;
    }

    /// <summary>
    /// <c>centroid_sigma_px</c>: per-centroid position uncertainty in pixels, in brightness order:
    /// <c>sqrt(0.5·(cov[0,0] + cov[1,1]))</c> when the covariance is present and that mean is finite
    /// and positive, else 0 (unknown).
    /// </summary>
    public static void CentroidSigmaPx(ReadOnlySpan<Centroid> centroids, ReadOnlySpan<int> sortedIndices, Span<float> sigma)
    {
        for (int k = 0; k < sortedIndices.Length; k++)
        {
            ref readonly Centroid c = ref centroids[sortedIndices[k]];
            float s = 0.0f;
            if (c.Cov is Matrix2F cov)
            {
                float v = 0.5f * (cov.M00 + cov.M11);
                if (float.IsFinite(v) && v > 0.0f) s = MathF.Sqrt(v);
            }
            sigma[k] = s;
        }
    }

    /// <summary>
    /// <c>sort_indices_by_brightness</c>: indices 0..n−1 stably sorted by mass descending (no mass
    /// sorts as <c>f32::MIN</c>, last), ties in input order. <paramref name="keys"/> and
    /// <paramref name="scratch"/> are working space of at least n elements.
    /// </summary>
    public static void SortIndicesByBrightness(ReadOnlySpan<Centroid> centroids, Span<int> sortedIndices, Span<float> keys, Span<int> scratch)
    {
        int n = centroids.Length;
        for (int i = 0; i < n; i++) keys[i] = centroids[i].Mass ?? float.MinValue;
        StableSort.SortIndicesByKey<float, PartialOrderF32Desc>(keys[..n], sortedIndices[..n], scratch[..n], default);
    }

    /// <summary>
    /// <c>centroid_unit_vectors</c>: <c>normalize(parity·x·ps, y·ps, 1)</c> for the brightness-ordered
    /// centroids into <paramref name="output"/>.
    /// </summary>
    public static void CentroidUnitVectors(
        ReadOnlySpan<Centroid> centroids,
        ReadOnlySpan<int> sortedIndices,
        float pixelScale,
        float paritySign,
        Span<Vec3f> output)
    {
        for (int k = 0; k < sortedIndices.Length; k++)
        {
            output[k] = UnitVectorFromPixels(centroids[sortedIndices[k]], pixelScale, paritySign);
        }
    }

    /// <summary>
    /// <c>unit_vector_from_pixels</c>, written out as tetra3 writes it (plain f32 arithmetic, not
    /// the numeris norm): <c>x = (sign·cx)·ps, y = cy·ps, z = 1</c>, divided by
    /// <c>sqrt((x² + y²) + z²)</c>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec3f UnitVectorFromPixels(in Centroid centroid, float pixelScale, float paritySign)
    {
        float x = paritySign * centroid.X * pixelScale;
        float y = centroid.Y * pixelScale;
        const float z = 1.0f;
        float norm = MathF.Sqrt((x * x) + (y * y) + (z * z));
        return new Vec3f(x / norm, y / norm, z / norm);
    }
}
