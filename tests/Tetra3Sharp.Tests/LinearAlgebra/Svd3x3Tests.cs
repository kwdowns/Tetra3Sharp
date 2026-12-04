using System.Numerics;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.LinearAlgebra;

public class Svd3x3Tests
{
    private static Double3x3 RandomRotation(Rng rng)
    {
        Quaternion q = Quaternion.Normalize(QuaternionMath.Create(rng.Gauss(), rng.Gauss(), rng.Gauss(), rng.Gauss()));
        // Re-orthonormalise in f64 so the reference is a rotation to ~1e-16.
        Double3x3 r = QuaternionMath.ToRotationMatrix(q).ToDouble3x3();
        Double3 x = new Double3(r.M00, r.M01, r.M02).Normalize();
        Double3 y = new Double3(r.M10, r.M11, r.M12);
        y = (y - (x * x.Dot(y))).Normalize();
        Double3 z = x.Cross(y);
        return Double3x3.FromRows(x, y, z);
    }

    private static Double3x3 Diag(Double3 s) => new(s.X, 0, 0, 0, s.Y, 0, 0, 0, s.Z);

    private static double MaxAbsDiff(Double3x3 a, Double3x3 b)
    {
        double m = 0;
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++) m = Math.Max(m, Math.Abs(a[i, j] - b[i, j]));
        }
        return m;
    }

    private static void AssertValidSvd(Double3x3 a, Double3x3 u, Double3 s, Double3x3 vt, double tol)
    {
        Assert.True(s.X >= s.Y && s.Y >= s.Z && s.Z >= 0, $"singular values not descending/non-negative: {s}");
        Assert.InRange(MaxAbsDiff(u * u.Transpose(), Double3x3.Identity), 0, 1e-12);
        Assert.InRange(MaxAbsDiff(vt * vt.Transpose(), Double3x3.Identity), 0, 1e-12);
        double scale = Math.Max(1.0, s.X);
        Assert.InRange(MaxAbsDiff(u * Diag(s) * vt, a), 0, tol * scale);
    }

    [Fact]
    public void RandomRotations_HaveUnitSingularValues_AndUVtIsTheRotation()
    {
        var rng = new Rng(2024);
        for (int t = 0; t < 2000; t++)
        {
            Double3x3 r = RandomRotation(rng);
            Assert.True(Svd3x3.TryDecompose(r, out Double3x3 u, out Double3 s, out Double3x3 vt));
            AssertValidSvd(r, u, s, vt, 1e-13);
            Assert.InRange(Math.Abs(s.X - 1), 0, 1e-13);
            Assert.InRange(Math.Abs(s.Z - 1), 0, 1e-13);
            Assert.InRange(MaxAbsDiff(u * vt, r), 0, 1e-13);
        }
    }

    [Fact]
    public void RandomGeneralMatrices_Reconstruct()
    {
        var rng = new Rng(9);
        for (int t = 0; t < 3000; t++)
        {
            double scale = Math.Pow(10, (rng.UnitF64() * 12) - 6);
            var a = new Double3x3(
                rng.Gauss(), rng.Gauss(), rng.Gauss(),
                rng.Gauss(), rng.Gauss(), rng.Gauss(),
                rng.Gauss(), rng.Gauss(), rng.Gauss());
            a *= scale;
            Assert.True(Svd3x3.TryDecompose(a, out Double3x3 u, out Double3 s, out Double3x3 vt));
            AssertValidSvd(a, u, s, vt, 1e-14 * 50);
            Assert.InRange(Math.Abs((s.X * s.Y * s.Z) - Math.Abs(a.Det())), 0, 1e-12 * Math.Max(1, s.X * s.X * s.X));
        }
    }

    [Fact]
    public void Wahba_FromOuterProducts_RecoversRotation()
    {
        var rng = new Rng(31337);
        for (int t = 0; t < 500; t++)
        {
            Double3x3 rTrue = RandomRotation(rng);
            Double3x3 h = Double3x3.Zero;
            int n = 4 + (int)(rng.NextU64() % 20);
            for (int i = 0; i < n; i++)
            {
                Double3 cat = rng.Direction().ToDouble3().Normalize();
                Double3 img = rTrue * cat;
                h += img.Outer(cat); // H = sum(img ⊗ cat), as tetra3's wahba_rotation builds it
            }
            Assert.True(Svd3x3.TryRotationUVt(h, out Double3x3 r));
            Assert.InRange(MaxAbsDiff(r, rTrue), 0, 1e-12);
            Assert.InRange(Math.Abs(r.Det() - 1), 0, 1e-12);
        }
    }

    [Fact]
    public void Reflection_DeterminantSignIsPreserved()
    {
        var rng = new Rng(4242);
        var flip = new Double3x3(-1, 0, 0, 0, 1, 0, 0, 0, 1);
        for (int t = 0; t < 500; t++)
        {
            Double3x3 refl = RandomRotation(rng) * flip;
            Assert.True(Svd3x3.TryRotationUVt(refl, out Double3x3 r));
            Assert.InRange(Math.Abs(r.Det() + 1), 0, 1e-12); // no determinant correction
            Assert.InRange(MaxAbsDiff(r, refl), 0, 1e-12);
        }
    }

    [Fact]
    public void ZeroMatrix_SucceedsWithIdentityFactors()
    {
        Assert.True(Svd3x3.TryDecompose(Double3x3.Zero, out Double3x3 u, out Double3 s, out Double3x3 vt));
        Assert.Equal((0.0, 0.0, 0.0), (s.X, s.Y, s.Z));
        Assert.Equal(0, MaxAbsDiff(u, Double3x3.Identity));
        Assert.Equal(0, MaxAbsDiff(vt, Double3x3.Identity));
    }

    [Fact]
    public void RankDeficient_Matrices()
    {
        // Rank 1: a = x yᵀ.
        var x = new Double3(1, 2, 3);
        var y = new Double3(-1, 0.5, 2);
        Double3x3 a = x.Outer(y);
        Assert.True(Svd3x3.TryDecompose(a, out Double3x3 u, out Double3 s, out Double3x3 vt));
        AssertValidSvd(a, u, s, vt, 1e-14);
        Assert.InRange(Math.Abs(s.X - (x.Norm() * y.Norm())), 0, 1e-13);
        Assert.InRange(s.Y, 0, 1e-14);

        // Rank 2, and an exactly diagonal input with a zero entry.
        Double3x3 b = x.Outer(y) + new Double3(0, 1, 0).Outer(new Double3(1, 0, 0));
        Assert.True(Svd3x3.TryDecompose(b, out u, out s, out vt));
        AssertValidSvd(b, u, s, vt, 1e-14);
        Assert.InRange(s.Z, 0, 1e-14);

        var d = new Double3x3(0, 0, 0, 0, 3, 0, 0, 0, -2);
        Assert.True(Svd3x3.TryDecompose(d, out u, out s, out vt));
        AssertValidSvd(d, u, s, vt, 1e-15);
        Assert.Equal((3.0, 2.0, 0.0), (s.X, s.Y, s.Z));
    }

    [Fact]
    public void Decompose_DoesNotAllocate()
    {
        var rng = new Rng(1);
        Double3x3 a = RandomRotation(rng);
        Svd3x3.TryDecompose(a, out _, out _, out _);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) Svd3x3.TryDecompose(a, out _, out _, out _);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
