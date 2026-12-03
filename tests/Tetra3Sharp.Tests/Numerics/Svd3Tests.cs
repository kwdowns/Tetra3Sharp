using Tetra3Sharp.Numerics;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Numerics;

public class Svd3Tests
{
    private static Mat3d RandomRotation(Rng rng)
    {
        var q = new Quatf(rng.Gauss(), rng.Gauss(), rng.Gauss(), rng.Gauss()).Normalize();
        // Re-orthonormalise in f64 so the reference is a rotation to ~1e-16.
        Mat3d r = q.ToRotationMatrix().ToMat3d();
        Vec3d x = new Vec3d(r.M00, r.M01, r.M02).Normalize();
        Vec3d y = new Vec3d(r.M10, r.M11, r.M12);
        y = (y - (x * x.Dot(y))).Normalize();
        Vec3d z = x.Cross(y);
        return Mat3d.FromRows(x, y, z);
    }

    private static Mat3d Diag(Vec3d s) => new(s.X, 0, 0, 0, s.Y, 0, 0, 0, s.Z);

    private static double MaxAbsDiff(Mat3d a, Mat3d b)
    {
        double m = 0;
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++) m = Math.Max(m, Math.Abs(a[i, j] - b[i, j]));
        }
        return m;
    }

    private static void AssertValidSvd(Mat3d a, Mat3d u, Vec3d s, Mat3d vt, double tol)
    {
        Assert.True(s.X >= s.Y && s.Y >= s.Z && s.Z >= 0, $"singular values not descending/non-negative: {s}");
        Assert.InRange(MaxAbsDiff(u * u.Transpose(), Mat3d.Identity), 0, 1e-12);
        Assert.InRange(MaxAbsDiff(vt * vt.Transpose(), Mat3d.Identity), 0, 1e-12);
        double scale = Math.Max(1.0, s.X);
        Assert.InRange(MaxAbsDiff(u * Diag(s) * vt, a), 0, tol * scale);
    }

    [Fact]
    public void RandomRotations_HaveUnitSingularValues_AndUVtIsTheRotation()
    {
        var rng = new Rng(2024);
        for (int t = 0; t < 2000; t++)
        {
            Mat3d r = RandomRotation(rng);
            Assert.True(Svd3.TryDecompose(r, out Mat3d u, out Vec3d s, out Mat3d vt));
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
            var a = new Mat3d(
                rng.Gauss(), rng.Gauss(), rng.Gauss(),
                rng.Gauss(), rng.Gauss(), rng.Gauss(),
                rng.Gauss(), rng.Gauss(), rng.Gauss());
            a *= scale;
            Assert.True(Svd3.TryDecompose(a, out Mat3d u, out Vec3d s, out Mat3d vt));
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
            Mat3d rTrue = RandomRotation(rng);
            Mat3d h = Mat3d.Zero;
            int n = 4 + (int)(rng.NextU64() % 20);
            for (int i = 0; i < n; i++)
            {
                Vec3d cat = rng.Direction().ToVec3d().Normalize();
                Vec3d img = rTrue * cat;
                h += img.Outer(cat); // H = sum(img ⊗ cat), as tetra3's wahba_rotation builds it
            }
            Assert.True(Svd3.TryRotationUVt(h, out Mat3d r));
            Assert.InRange(MaxAbsDiff(r, rTrue), 0, 1e-12);
            Assert.InRange(Math.Abs(r.Det() - 1), 0, 1e-12);
        }
    }

    [Fact]
    public void Reflection_DeterminantSignIsPreserved()
    {
        var rng = new Rng(4242);
        var flip = new Mat3d(-1, 0, 0, 0, 1, 0, 0, 0, 1);
        for (int t = 0; t < 500; t++)
        {
            Mat3d refl = RandomRotation(rng) * flip;
            Assert.True(Svd3.TryRotationUVt(refl, out Mat3d r));
            Assert.InRange(Math.Abs(r.Det() + 1), 0, 1e-12); // no determinant correction
            Assert.InRange(MaxAbsDiff(r, refl), 0, 1e-12);
        }
    }

    [Fact]
    public void ZeroMatrix_SucceedsWithIdentityFactors()
    {
        Assert.True(Svd3.TryDecompose(Mat3d.Zero, out Mat3d u, out Vec3d s, out Mat3d vt));
        Assert.Equal((0.0, 0.0, 0.0), (s.X, s.Y, s.Z));
        Assert.Equal(0, MaxAbsDiff(u, Mat3d.Identity));
        Assert.Equal(0, MaxAbsDiff(vt, Mat3d.Identity));
    }

    [Fact]
    public void RankDeficient_Matrices()
    {
        // Rank 1: a = x yᵀ.
        var x = new Vec3d(1, 2, 3);
        var y = new Vec3d(-1, 0.5, 2);
        Mat3d a = x.Outer(y);
        Assert.True(Svd3.TryDecompose(a, out Mat3d u, out Vec3d s, out Mat3d vt));
        AssertValidSvd(a, u, s, vt, 1e-14);
        Assert.InRange(Math.Abs(s.X - (x.Norm() * y.Norm())), 0, 1e-13);
        Assert.InRange(s.Y, 0, 1e-14);

        // Rank 2, and an exactly diagonal input with a zero entry.
        Mat3d b = x.Outer(y) + new Vec3d(0, 1, 0).Outer(new Vec3d(1, 0, 0));
        Assert.True(Svd3.TryDecompose(b, out u, out s, out vt));
        AssertValidSvd(b, u, s, vt, 1e-14);
        Assert.InRange(s.Z, 0, 1e-14);

        var d = new Mat3d(0, 0, 0, 0, 3, 0, 0, 0, -2);
        Assert.True(Svd3.TryDecompose(d, out u, out s, out vt));
        AssertValidSvd(d, u, s, vt, 1e-15);
        Assert.Equal((3.0, 2.0, 0.0), (s.X, s.Y, s.Z));
    }

    [Fact]
    public void Decompose_DoesNotAllocate()
    {
        var rng = new Rng(1);
        Mat3d a = RandomRotation(rng);
        Svd3.TryDecompose(a, out _, out _, out _);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) Svd3.TryDecompose(a, out _, out _, out _);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
