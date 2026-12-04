using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Sorting;

/// <summary>Descending counterpart of <see cref="NaNEqualComparer"/>: −0 ties +0, and a NaN ties everything.</summary>
internal readonly struct NaNEqualDescendingComparer : IComparer<float>, IComparer<double>
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Compare(float x, float y) => y < x ? -1 : (y > x ? 1 : 0);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Compare(double x, double y) => y < x ? -1 : (y > x ? 1 : 0);
}
