// Ported to C# from numeris 0.6.0 (src/dynmatrix/vector.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/dynmatrix/norm.rs), MIT; modified by Kyle Downs, 2026.

namespace Tetra3Sharp.Numerics;

/// <summary>
/// numeris <c>DynVector&lt;f64&gt;</c> operations on a plain <c>double[]</c> / span: the dot product
/// and the compensated (Kahan) L2 norm.
/// </summary>
internal static class DynVector
{
    /// <summary><c>dot</c>, through <see cref="SimdF64.Dot"/>.</summary>
    public static double Dot(ReadOnlySpan<double> a, ReadOnlySpan<double> b) => SimdF64.Dot(a, b);

    /// <summary><c>norm</c>: Kahan-summed squares, then the square root.</summary>
    public static double Norm(ReadOnlySpan<double> v)
    {
        double sum = 0.0;
        double comp = 0.0;
        for (int i = 0; i < v.Length; i++)
        {
            double m = Math.Abs(v[i]);
            double prod = m * m;
            double y = prod - comp;
            double t = sum + y;
            comp = (t - sum) - y;
            sum = t;
        }
        return Math.Sqrt(sum);
    }
}
