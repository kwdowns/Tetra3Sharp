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

/// <summary>Configuration for the default (connected-component) extraction path.</summary>
public sealed record CentroidExtractionConfig
{
    /// <summary>Detection threshold in sigmas above background. Zero and negative are allowed. Default 5.</summary>
    public float SigmaThreshold { get; init; } = 5.0f;

    /// <summary>Minimum pixels in a blob. Default 3.</summary>
    public int MinPixels { get; init; } = 3;

    /// <summary>Maximum pixels in a blob. Default 10000.</summary>
    public int MaxPixels { get; init; } = 10000;

    /// <summary>Maximum number of centroids returned, brightest first; null returns all. Default null.</summary>
    public int? MaxCentroids { get; init; }

    /// <summary>Iterations of the sigma-clipped background estimate. Default 5 (not exposed by the Python wheel).</summary>
    public int SigmaClipIterations { get; init; } = 5;

    /// <summary>Sigma-clipping factor. Default 3 (not exposed by the Python wheel).</summary>
    public float SigmaClipFactor { get; init; } = 3.0f;

    /// <summary>Block size for the local background grid; null uses the global background only. Default 64.</summary>
    public uint? LocalBgBlockSize { get; init; } = 64;

    /// <summary>Maximum major/minor axis ratio from the intensity-weighted moments; null disables. Default 3.</summary>
    public float? MaxElongation { get; init; } = 3.0f;

    /// <summary>Gaussian matched-filter sigma (px) for the detection mask; null (or non-finite / ≤ 0) disables. Default 1.5.</summary>
    public float? MatchedFilterSigma { get; init; } = 1.5f;

    /// <summary>Maximum DAOFIND-style sharpness; null disables. Default 0.9.</summary>
    public float? MaxSharpness { get; init; } = 0.9f;

    /// <summary>Raw pixel level at or above which a blob is saturated (refinement and deblend skipped). Default null.</summary>
    public float? SaturationLevel { get; init; }

    /// <summary>Deblending policy. Default <see cref="DeblendMode.Off"/>.</summary>
    public DeblendMode Deblend { get; init; } = DeblendMode.Off;

    /// <summary>Drop blobs whose bounding box comes within this many pixels of an edge; 0 disables. Default 0.</summary>
    public uint BorderMargin { get; init; }
}
