using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Sorting;

/// <summary>
/// Ascending order by <c>&lt;</c> and <c>&gt;</c> alone: −0 ties +0, and a NaN ties everything.
/// </summary>
/// <remarks>
/// No built-in comparer matches: <see cref="float.CompareTo(float)"/> orders NaN first instead of tying
/// it. Tying NaN keeps it where the stable sorts found it. A struct passed as a generic argument, so
/// calls are devirtualised and allocation-free.
/// </remarks>
internal readonly struct NaNEqualComparer : IComparer<float>, IComparer<double>
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Compare(float x, float y) => x < y ? -1 : (x > y ? 1 : 0);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Compare(double x, double y) => x < y ? -1 : (x > y ? 1 : 0);
}
