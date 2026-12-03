// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>Rust <c>CentroidExtractionResult</c> (allocating convenience form; centroids brightest first, centre origin).</summary>
internal sealed class CentroidExtractionResult
{
    public CentroidExtractionResult(Centroid[] centroids, in CentroidExtractionStats stats)
    {
        Centroids = centroids;
        ImageWidth = stats.ImageWidth;
        ImageHeight = stats.ImageHeight;
        BackgroundMean = stats.BackgroundMean;
        BackgroundSigma = stats.BackgroundSigma;
        Threshold = stats.Threshold;
        NumBlobsRaw = stats.NumBlobsRaw;
    }

    public Centroid[] Centroids { get; }

    public int ImageWidth { get; }

    public int ImageHeight { get; }

    public float BackgroundMean { get; }

    public float BackgroundSigma { get; }

    public float Threshold { get; }

    public int NumBlobsRaw { get; }
}
