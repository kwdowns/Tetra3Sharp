// Ported to C# from numeris 0.6.0 (src/dynmatrix/linalg.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/dynmatrix/ops.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/dynmatrix/vector.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/dynmatrix/norm.rs), MIT; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;
using Xunit;

namespace Tetra3Sharp.Tests.Numerics;

/// <summary>
/// numeris's DynMatrix / DynVector unit tests for the pieces ported (solve, LU, Cholesky, QR,
/// transpose, product, dot, norm), plus C#-only checks that the reductions add in the SSE2 order.
/// Not ported: the determinant / inverse tests (those functions are not ported).
/// </summary>
public sealed class DynMatrixTests
{
    [Fact]
    public void LuSolve2x2()
    {
        DynMatrix a = DynMatrix.FromRows(2, 2, [3.0, 2.0, 1.0, 4.0]);
        Assert.True(a.TrySolve([7.0, 9.0], out double[] x, out _));
        Assert.True(Math.Abs(x[0] - 1.0) < 1e-12);
        Assert.True(Math.Abs(x[1] - 2.0) < 1e-12);
    }

    [Fact]
    public void LuSolve3x3()
    {
        DynMatrix a = DynMatrix.FromRows(3, 3, [2.0, 1.0, -1.0, -3.0, -1.0, 2.0, -2.0, 1.0, 2.0]);
        Assert.True(a.TrySolve([8.0, -11.0, -3.0], out double[] x, out _));
        Assert.True(Math.Abs(x[0] - 2.0) < 1e-12);
        Assert.True(Math.Abs(x[1] - 3.0) < 1e-12);
        Assert.True(Math.Abs(x[2] - (-1.0)) < 1e-12);
    }

    [Fact]
    public void LuSingular()
    {
        DynMatrix a = DynMatrix.FromRows(2, 2, [1.0, 2.0, 2.0, 4.0]);
        Assert.False(a.TryLu(out _, out LinalgError error));
        Assert.Equal(LinalgError.Singular, error);
    }

    [Fact]
    public void CholeskySolve()
    {
        DynMatrix a = DynMatrix.FromRows(2, 2, [4.0, 2.0, 2.0, 3.0]);
        double[] b = [8.0, 7.0];
        Assert.True(a.TryCholesky(out DynCholesky chol, out _));
        double[] x = chol.Solve(b);
        for (int i = 0; i < 2; i++)
        {
            double sum = 0.0;
            for (int j = 0; j < 2; j++) sum += a[i, j] * x[j];
            Assert.True(Math.Abs(sum - b[i]) < 1e-12);
        }
    }

    [Fact]
    public void CholeskyNotPd()
    {
        DynMatrix a = DynMatrix.FromRows(2, 2, [1.0, 5.0, 5.0, 1.0]);
        Assert.False(a.TryCholesky(out _, out LinalgError error));
        Assert.Equal(LinalgError.NotPositiveDefinite, error);
    }

    [Fact]
    public void QrSolveSquare()
    {
        DynMatrix a = DynMatrix.FromRows(3, 3, [2.0, 1.0, -1.0, -3.0, -1.0, 2.0, -2.0, 1.0, 2.0]);
        double[] b = [8.0, -11.0, -3.0];
        Assert.True(a.TrySolveQr(b, out double[] xQr, out _));
        Assert.True(a.TrySolve(b, out double[] xLu, out _));
        for (int i = 0; i < 3; i++) Assert.True(Math.Abs(xQr[i] - xLu[i]) < 1e-10);
    }

    [Fact]
    public void QrLeastSquares()
    {
        DynMatrix a = DynMatrix.FromRows(3, 2, [1.0, 0.0, 1.0, 1.0, 1.0, 2.0]);
        Assert.True(a.TryQr(out DynQr qr, out _));
        double[] x = qr.Solve([1.0, 2.0, 4.0]);
        Assert.True(Math.Abs(x[0] - (5.0 / 6.0)) < 1e-10);
        Assert.True(Math.Abs(x[1] - (3.0 / 2.0)) < 1e-10);
    }

    [Fact]
    public void QrRankDeficientIsSingular()
    {
        DynMatrix a = DynMatrix.FromRows(3, 2, [1.0, 0.0, 1.0, 0.0, 1.0, 0.0]);
        Assert.False(a.TrySolveQr([1.0, 2.0, 3.0], out _, out LinalgError error));
        Assert.Equal(LinalgError.Singular, error);
    }

    [Fact]
    public void Transpose()
    {
        DynMatrix a = DynMatrix.FromRows(2, 3, [1.0, 2.0, 3.0, 4.0, 5.0, 6.0]);
        DynMatrix t = a.Transpose();
        Assert.Equal(3, t.NRows);
        Assert.Equal(2, t.NCols);
        Assert.Equal(1.0, t[0, 0]);
        Assert.Equal(2.0, t[1, 0]);
        Assert.Equal(6.0, t[2, 1]);
    }

    [Fact]
    public void IdentityMultiply()
    {
        DynMatrix a = DynMatrix.FromRows(2, 2, [1.0, 2.0, 3.0, 4.0]);
        DynMatrix id = DynMatrix.FromRows(2, 2, [1.0, 0.0, 0.0, 1.0]);
        Assert.Equal(a.Data.ToArray(), (a * id).Data.ToArray());
        Assert.Equal(a.Data.ToArray(), (id * a).Data.ToArray());
    }

    [Fact]
    public void DotProduct() => Assert.Equal(32.0, DynVector.Dot([1.0, 2.0, 3.0], [4.0, 5.0, 6.0]));

    [Fact]
    public void VectorNorm() => Assert.True(Math.Abs(DynVector.Norm([3.0, 4.0]) - 5.0) < 1e-12);

    // ── C#-only: summation order ──

    [Fact]
    public void DotAddsInTheSse2Order()
    {
        // 13 elements: one block of 8, a pair-wise remainder of 4, then one scalar.
        double[] a = [1e16, 1.0, -1e16, 1.0, 3.0, 1.0, 5.0, 1.0, 1e16, 1.0, -1e16, 1.0, 0.5];
        double[] b = new double[a.Length];
        Array.Fill(b, 1.0);
        double lo = (a[0] + a[2]) + (a[4] + a[6]);
        double hi = (a[1] + a[3]) + (a[5] + a[7]);
        double expected = lo + hi;
        expected += (a[8] + a[10]) + (a[9] + a[11]);
        expected += a[12];
        Assert.Equal(expected, DynVector.Dot(a, b));
        double sequential = 0.0;
        foreach (double v in a) sequential += v;
        Assert.NotEqual(sequential, expected);
    }

    [Fact]
    public void MatmulRestartsTheKSumEvery256()
    {
        // (8×600)·(600×8): the k-sum is split into blocks [0,256), [256,512), [512,600).
        const int m = 8, n = 600, p = 8;
        var rng = new Random(7);
        DynMatrix a = DynMatrix.Zeros(m, n);
        DynMatrix b = DynMatrix.Zeros(n, p);
        for (int i = 0; i < m; i++)
        {
            for (int k = 0; k < n; k++) a[i, k] = (rng.NextDouble() - 0.5) * Math.Pow(10, rng.Next(-8, 8));
        }
        for (int k = 0; k < n; k++)
        {
            for (int j = 0; j < p; j++) b[k, j] = (rng.NextDouble() - 0.5) * Math.Pow(10, rng.Next(-8, 8));
        }
        DynMatrix c = a * b;
        for (int i = 0; i < m; i++)
        {
            for (int j = 0; j < p; j++)
            {
                double total = 0.0;
                for (int kb = 0; kb < n; kb += 256)
                {
                    double block = 0.0;
                    for (int k = kb; k < Math.Min(kb + 256, n); k++) block += a[i, k] * b[k, j];
                    total += block;
                }
                Assert.Equal(total, c[i, j]);
            }
        }
    }
}
