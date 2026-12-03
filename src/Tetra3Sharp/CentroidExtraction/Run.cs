// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/runs.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>A horizontal run of lit pixels: columns <c>C0..=C1</c> of <c>Row</c>.</summary>
internal readonly record struct Run(uint Row, uint C0, uint C1)
{
    public int Len
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (int)(C1 - C0 + 1);
    }
}
