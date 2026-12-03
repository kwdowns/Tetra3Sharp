// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Tetra3Sharp.Numerics;

using Tetra3Sharp.Catalogs;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Format;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>Rust <c>ExtractionResult</c> (allocating convenience form; centroids brightest first, centre origin).</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(Serialization.ExtractionResultJsonConverter))]
public sealed class ExtractionResult
{
    internal ExtractionResult(Centroid[] centroids, in CentroidExtractionStats stats)
    {
        _centroids = centroids;
        ImageWidth = stats.ImageWidth;
        ImageHeight = stats.ImageHeight;
        BackgroundMean = stats.BackgroundMean;
        BackgroundSigma = stats.BackgroundSigma;
        Threshold = stats.Threshold;
        NumBlobsRaw = stats.NumBlobsRaw;
    }

    private readonly Centroid[] _centroids;

    /// <summary>The detected centroids, brightest first.</summary>
    public ReadOnlySpan<Centroid> Centroids => _centroids;

    /// <summary>Image width, pixels.</summary>
    public int ImageWidth { get; }

    /// <summary>Image height, pixels.</summary>
    public int ImageHeight { get; }

    /// <summary>Estimated background level.</summary>
    public float BackgroundMean { get; }

    /// <summary>Estimated background noise (σ).</summary>
    public float BackgroundSigma { get; }

    /// <summary>The detection threshold used.</summary>
    public float Threshold { get; }

    /// <summary>Connected blobs found before the size, shape and saturation filters.</summary>
    public int NumBlobsRaw { get; }
}
