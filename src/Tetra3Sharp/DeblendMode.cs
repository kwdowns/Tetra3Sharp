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

/// <summary>
/// Deblending policy for blobs containing more than one distinct intensity peak (a blended star
/// pair yields a single centroid at the flux-weighted midpoint).
/// </summary>
public enum DeblendMode
{
    /// <summary>Keep blended blobs as a single merged centroid (historical behaviour).</summary>
    Off,

    /// <summary>
    /// Reject blobs with more than one distinct peak: a strict local maximum over its
    /// 8-neighbourhood, above 30% of the blob's peak (over the local background), more than 2 px
    /// from any brighter accepted peak. Saturated blobs are exempt.
    /// </summary>
    Reject,
}
