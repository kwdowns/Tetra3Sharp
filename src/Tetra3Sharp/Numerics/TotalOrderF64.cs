using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Numerics;

/// <summary><c>f64::total_cmp</c>, ascending.</summary>
internal readonly struct TotalOrderF64 : IComparer<double>
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Compare(double x, double y) => RustMath.TotalCmp(x, y);
}
