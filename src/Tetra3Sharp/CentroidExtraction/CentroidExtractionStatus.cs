// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>Outcome of one extraction call (hot-path failures are status values).</summary>
public enum CentroidExtractionStatus
{
    /// <summary>The centroids and statistics were written.</summary>
    Ok,

    /// <summary>Rust <c>Error::InvalidInput</c>; <see cref="CentroidExtractor.LastError"/> holds the message.</summary>
    InvalidInput,
}
