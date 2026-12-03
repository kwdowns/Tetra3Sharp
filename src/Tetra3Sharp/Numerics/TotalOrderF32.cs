using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Numerics;

// Struct comparers for Select and StableSort. Passing them as generic arguments keeps the calls
// devirtualised and allocation-free.

/// <summary><c>f32::total_cmp</c>, ascending.</summary>
internal readonly struct TotalOrderF32 : IComparer<float>
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Compare(float x, float y) => RustMath.TotalCmp(x, y);
}
