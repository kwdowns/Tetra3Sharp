using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>
/// One-shot centroid extraction: each call is exactly a fresh <see cref="CentroidExtractor"/> sized for the frame. They allocate;
/// the frame loop uses one extractor instead.
/// </summary>
internal static class CentroidExtractionFunctions
{
    /// <summary>The connected-component path on a row-major float image; throws <see cref="Tetra3Exception"/> on invalid input.</summary>
    public static ExtractionResult ExtractCentroidsFromRaw(ReadOnlySpan<float> pixels, int width, int height, CentroidExtractionConfig config)
    {
        return CentroidExtractor.ExtractCentroids(pixels, width, height, config);
    }

    /// <summary>The fast single-pass path on a row-major float image; throws <see cref="Tetra3Exception"/> on invalid input.</summary>
    public static ExtractionResult ExtractCentroidsFast(ReadOnlySpan<float> pixels, int width, int height, FastCentroidConfig config)
    {
        return CentroidExtractor.ExtractCentroidsFast(pixels, width, height, config);
    }
}
