namespace Tetra3Sharp.LinearAlgebra;

/// <summary>
/// numeris <c>DenseVector&lt;f64&gt;</c> operations on a plain <c>double[]</c> / span: the dot product
/// and the compensated (Kahan) L2 norm.
/// </summary>
internal static class DenseVector
{
    /// <summary><c>dot</c>, through <see cref="FixedOrderKernels.Dot"/>.</summary>
    public static double Dot(ReadOnlySpan<double> a, ReadOnlySpan<double> b) => FixedOrderKernels.Dot(a, b);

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
