using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Sorting;

/// <summary>
/// Ascending IEEE 754 <c>totalOrder</c>: −NaN &lt; −∞ &lt; … &lt; −0 &lt; +0 &lt; … &lt; +∞ &lt; +NaN, NaNs
/// further ordered by payload (<see cref="FloatMath.TotalOrder(float, float)"/>).
/// </summary>
/// <remarks>
/// <see cref="float.CompareTo(float)"/> is a different total order (every NaN first, −0 equal to +0).
/// .NET 9 adds <c>TotalOrderIeee754Comparer&lt;T&gt;</c>, which net8.0 lacks. As a struct passed as a
/// generic argument, this comparer is devirtualised and allocation-free in <see cref="Select"/> and
/// <see cref="StableSort"/>.
/// </remarks>
internal readonly struct TotalOrderComparer : IComparer<float>, IComparer<double>
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Compare(float x, float y) => FloatMath.TotalOrder(x, y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Compare(double x, double y) => FloatMath.TotalOrder(x, y);
}
