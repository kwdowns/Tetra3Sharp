using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Numerics;

/// <summary><c>a.partial_cmp(b).unwrap_or(Equal)</c> for f64, ascending.</summary>
internal readonly struct PartialOrderF64 : IComparer<double>
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Compare(double x, double y) => x < y ? -1 : (x > y ? 1 : 0);
}
