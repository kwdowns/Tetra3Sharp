// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/runs.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>Pixel count and bounding box of one region's run list.</summary>
internal struct RegionExtent
{
    public int NPix;
    public int MinRow;
    public int MaxRow;
    public int MinCol;
    public int MaxCol;

    /// <summary>
    /// Border gate shared by both extraction paths: <c>false</c> when the bounding box comes within
    /// <paramref name="margin"/> pixels of any edge of a <paramref name="w"/>×<paramref name="h"/>
    /// image. <c>margin == 0</c> disables the gate. The <c>min_*</c> tests come first, as in Rust.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool ClearOfBorder(long margin, int w, int h) =>
        margin == 0
        || !(MinRow < margin || MinCol < margin || MaxRow >= h - margin || MaxCol >= w - margin);
}
