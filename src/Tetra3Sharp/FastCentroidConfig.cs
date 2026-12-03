// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/fast.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;

using Tetra3Sharp.Catalogs;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Format;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>Configuration for the fast single-pass path (Rust <c>FastCentroidConfig</c>).</summary>
public sealed record FastCentroidConfig
{
    /// <summary>A pixel is lit when <c>value &gt; bg(x, y) + SigmaThreshold·σ</c>; must be finite and positive. Default 5.</summary>
    public float SigmaThreshold { get; init; } = 5.0f;

    /// <summary>Coarse background-grid block size in pixels; must be ≥ 1. Default 64.</summary>
    public uint BgGrid { get; init; } = 64;

    /// <summary>Minimum pixels in a lit region. Default 2.</summary>
    public int MinPixels { get; init; } = 2;

    /// <summary>Maximum centroids returned, brightest first; null returns all. Default null.</summary>
    public int? MaxCentroids { get; init; }

    /// <summary>Maximum DAOFIND-style sharpness; null disables. Default 0.9.</summary>
    public float? MaxSharpness { get; init; } = 0.9f;

    /// <summary>Raw peak level at or above which refinement is skipped. Default null.</summary>
    public float? SaturationLevel { get; init; }

    /// <summary>Maximum pixels in a region. Default 10000.</summary>
    public int MaxPixels { get; init; } = 10000;

    /// <summary>Maximum elongation from the intensity-weighted moments; null disables. Default null.</summary>
    public float? MaxElongation { get; init; }

    /// <summary>Drop regions whose bounding box comes within this many pixels of an edge; 0 disables. Default 0.</summary>
    public uint BorderMargin { get; init; }
}
