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
/// The scalar fields of Rust's <c>ExtractionResult</c>, plus the centroid count.
/// <see cref="Count"/> is <c>centroids.len()</c> (after <c>max_centroids</c>); the number written
/// to a caller's span is <c>min(Count, span.Length)</c>, brightest first.
/// </summary>
public readonly record struct CentroidExtractionStats(
    int ImageWidth,
    int ImageHeight,
    float BackgroundMean,
    float BackgroundSigma,
    float Threshold,
    int NumBlobsRaw,
    int Count);
