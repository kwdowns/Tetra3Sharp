using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

using Tetra3Sharp.Catalogs;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Format;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>
/// The scalar fields of an <see cref="ExtractionResult"/>, plus the centroid count.
/// <see cref="Count"/> is the number of centroids kept (after <c>max_centroids</c>); the number written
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
