using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Numerics;

/// <summary><c>a.partial_cmp(b).unwrap_or(Equal)</c>, ascending: −0 ties +0, and NaN ties everything.</summary>
internal readonly struct PartialOrderF32 : IComparer<float>
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Compare(float x, float y) => x < y ? -1 : (x > y ? 1 : 0);
}
