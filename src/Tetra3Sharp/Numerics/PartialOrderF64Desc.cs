using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Numerics;

/// <summary><c>b.partial_cmp(a).unwrap_or(Equal)</c> for f64: descending.</summary>
internal readonly struct PartialOrderF64Desc : IComparer<double>
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Compare(double x, double y) => y < x ? -1 : (y > x ? 1 : 0);
}
