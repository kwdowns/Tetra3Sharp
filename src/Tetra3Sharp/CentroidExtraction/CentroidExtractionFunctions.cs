// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>
/// The crate's free functions (<c>extract_centroids_from_raw</c>, <c>extract_centroids_fast</c>):
/// each is exactly a fresh <see cref="CentroidExtractor"/> sized for the frame. They allocate;
/// the frame loop uses one extractor instead.
/// </summary>
internal static class CentroidExtractionFunctions
{
    /// <summary><c>extract_centroids_from_raw</c>; throws <see cref="PlateSolveException"/> on invalid input.</summary>
    public static CentroidExtractionResult ExtractCentroidsFromRaw(ReadOnlySpan<float> pixels, int width, int height, CentroidExtractionConfig config)
    {
        var ex = new CentroidExtractor(Math.Max(width, 1), Math.Max(height, 1));
        return ex.ExtractFromRaw(pixels, width, height, config);
    }

    /// <summary><c>extract_centroids_fast</c>; throws <see cref="PlateSolveException"/> on invalid input.</summary>
    public static CentroidExtractionResult ExtractCentroidsFast(ReadOnlySpan<float> pixels, int width, int height, FastCentroidConfig config)
    {
        var ex = new CentroidExtractor(Math.Max(width, 1), Math.Max(height, 1));
        return ex.ExtractFast(pixels, width, height, config);
    }
}
