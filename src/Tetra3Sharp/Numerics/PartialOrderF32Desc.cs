using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Numerics;

/// <summary><c>b.partial_cmp(a).unwrap_or(Equal)</c>: descending counterpart of <see cref="PartialOrderF32"/>.</summary>
internal readonly struct PartialOrderF32Desc : IComparer<float>
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Compare(float x, float y) => y < x ? -1 : (y > x ? 1 : 0);
}
