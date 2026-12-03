using Tetra3Sharp.Numerics;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Numerics;

public class QuatfTests
{
    private const float Tol = 2e-6f;

    private static Quatf RandomUnitQuat(Rng rng) =>
        new Quatf(rng.Gauss(), rng.Gauss(), rng.Gauss(), rng.Gauss()).Normalize();

    private static void AssertSameRotation(Quatf a, Quatf b, float tol)
    {
        // q and -q are the same rotation.
        float s = a.Dot(b) < 0f ? -1f : 1f;
        Assert.InRange(MathF.Abs(a.W - (s * b.W)), 0f, tol);
        Assert.InRange(MathF.Abs(a.X - (s * b.X)), 0f, tol);
        Assert.InRange(MathF.Abs(a.Y - (s * b.Y)), 0f, tol);
        Assert.InRange(MathF.Abs(a.Z - (s * b.Z)), 0f, tol);
    }

    private static void AssertMatNear(Mat3f a, Mat3f b, float tol)
    {
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++) Assert.InRange(MathF.Abs(a[i, j] - b[i, j]), 0f, tol);
        }
    }

    [Fact]
    public void Quaternion_Matrix_Quaternion_RoundTrip()
    {
        var rng = new Rng(1234);
        for (int t = 0; t < 5000; t++)
        {
            Quatf q = RandomUnitQuat(rng);
            Quatf back = Quatf.FromRotationMatrix(q.ToRotationMatrix());
            AssertSameRotation(q, back, Tol);
        }
    }

    [Fact]
    public void Matrix_Quaternion_Matrix_RoundTrip_FromRaDecRoll()
    {
        var rng = new Rng(77);
        for (int t = 0; t < 2000; t++)
        {
            float ra = rng.Unit() * MathF.Tau;
            float dec = (rng.Unit() - 0.5f) * MathF.PI * 0.999f;
            float roll = rng.Unit() * MathF.Tau;
            Mat3f r = SyntheticSky.RotationFromRaDecRoll(ra, dec, roll);
            Assert.InRange(MathF.Abs(r.Det() - 1f), 0f, 1e-5f);
            Mat3f back = Quatf.FromRotationMatrix(r).ToRotationMatrix();
            AssertMatNear(r, back, 5e-6f);
        }
    }

    [Theory]
    [InlineData(1f, 0f, 0f)]
    [InlineData(0f, 1f, 0f)]
    [InlineData(0f, 0f, 1f)]
    [InlineData(1f, 1f, 0f)]
    [InlineData(0f, 1f, 1f)]
    public void FromRotationMatrix_EveryBranch_HalfTurns(float ax, float ay, float az)
    {
        // A 180° turn has trace -1, so it exercises the three diagonal branches.
        Quatf q = Quatf.FromAxisAngle(new Vec3f(ax, ay, az), MathF.PI);
        Mat3f r = q.ToRotationMatrix();
        Assert.True(r.M00 + r.M11 + r.M22 <= 0f);
        AssertMatNear(r, Quatf.FromRotationMatrix(r).ToRotationMatrix(), 5e-6f);
        AssertSameRotation(q, Quatf.FromRotationMatrix(r), 1e-6f);
    }

    [Fact]
    public void FromRotationMatrix_Identity_And_Literal()
    {
        Quatf q = Quatf.FromRotationMatrix(Mat3f.Identity);
        Assert.Equal((1f, 0f, 0f, 0f), (q.W, q.X, q.Y, q.Z));

        // 90° about z: trace = 1 > 0 branch. s = sqrt(2), w = s * 0.5, k = 0.5 / s.
        var rz = new Mat3f(0f, -1f, 0f, 1f, 0f, 0f, 0f, 0f, 1f);
        Quatf qz = Quatf.FromRotationMatrix(rz);
        float s = MathF.Sqrt(2f);
        Assert.Equal(s * 0.5f, qz.W);
        Assert.Equal((1f - (-1f)) * (0.5f / s), qz.Z);
        Assert.Equal(0f, qz.X);
    }

    [Fact]
    public void HamiltonProduct_ComposesLikeMatrices()
    {
        var rng = new Rng(55);
        for (int t = 0; t < 2000; t++)
        {
            Quatf a = RandomUnitQuat(rng);
            Quatf b = RandomUnitQuat(rng);
            AssertMatNear((a * b).ToRotationMatrix(), a.ToRotationMatrix() * b.ToRotationMatrix(), 1e-5f);
        }

        // i * j = k
        Quatf k = new Quatf(0f, 1f, 0f, 0f) * new Quatf(0f, 0f, 1f, 0f);
        Assert.Equal((0f, 0f, 0f, 1f), (k.W, k.X, k.Y, k.Z));
    }

    [Fact]
    public void RotateVector_MatchesMatrix_And_Inverse()
    {
        var rng = new Rng(66);
        for (int t = 0; t < 2000; t++)
        {
            Quatf q = RandomUnitQuat(rng);
            Vec3f v = rng.Direction();
            Vec3f byQ = q * v;
            Vec3f byM = q.ToRotationMatrix() * v;
            Assert.InRange((byQ - byM).Norm(), 0f, 2e-6f);

            Quatf id = q * q.Inverse();
            AssertSameRotation(Quatf.Identity, id, 2e-6f);
            AssertSameRotation(q.Inverse(), q.Conjugate(), 2e-6f);
        }
    }

    [Fact]
    public void FromAxisAngle_MatchesRodrigues()
    {
        var rng = new Rng(88);
        for (int t = 0; t < 1000; t++)
        {
            Vec3f axis = rng.Direction() * (0.5f + rng.Unit()); // unnormalised on purpose
            float angle = (rng.Unit() - 0.5f) * 2f * MathF.PI;
            Mat3f r = Quatf.FromAxisAngle(axis, angle).ToRotationMatrix();

            Vec3f k = axis.Normalize();
            Vec3f v = rng.Direction();
            Vec3f expected = (v * MathF.Cos(angle)) + (k.Cross(v) * MathF.Sin(angle)) + (k * (k.Dot(v) * (1f - MathF.Cos(angle))));
            Assert.InRange(((r * v) - expected).Norm(), 0f, 3e-6f);
        }

        // Degenerate axis (norm <= eps) is used as-is.
        Quatf q0 = Quatf.FromAxisAngle(Vec3f.Zero, 1f);
        Assert.Equal(MathF.Cos(0.5f), q0.W);
        Assert.Equal(0f, q0.X);
    }

    [Fact]
    public void Inverse_NonUnit_ScalesConjugate()
    {
        // numeris quaternion.rs inverse_non_unit: q * q^-1 = identity for |q| != 1.
        var q = new Quatf(1f, 2f, 3f, 4f);
        Quatf qi = q.Inverse();
        float invN2 = 1f / 30f;
        Assert.Equal((1f * invN2, -2f * invN2, -3f * invN2, -4f * invN2), (qi.W, qi.X, qi.Y, qi.Z));
        Quatf c = q.Conjugate();
        Assert.NotEqual(c.W, qi.W); // a plain conjugate would fail here

        Quatf p = q * qi;
        Assert.InRange(MathF.Abs(p.W - 1f), 0f, 1e-6f);
        Assert.InRange(MathF.Abs(p.X), 0f, 1e-6f);
        Assert.InRange(MathF.Abs(p.Y), 0f, 1e-6f);
        Assert.InRange(MathF.Abs(p.Z), 0f, 1e-6f);

        var rng = new Rng(77);
        for (int t = 0; t < 1000; t++)
        {
            float s = 0.1f + (rng.Unit() * 9.9f);
            Quatf u = RandomUnitQuat(rng);
            var big = new Quatf(u.W * s, u.X * s, u.Y * s, u.Z * s);
            Quatf id = big * big.Inverse();
            AssertSameRotation(Quatf.Identity, id, 4e-6f);
            Assert.InRange(MathF.Abs(id.Norm() - 1f), 0f, 4e-6f);
        }
    }

    [Fact]
    public void Dot_And_Rotate180AboutY()
    {
        // numeris quaternion.rs dot_product and rotate_vector_180_about_y.
        Assert.Equal(70f, new Quatf(1f, 2f, 3f, 4f).Dot(new Quatf(5f, 6f, 7f, 8f)));

        Vec3f r = Quatf.FromAxisAngle(new Vec3f(0f, 1f, 0f), MathF.PI) * new Vec3f(1f, 0f, 0f);
        Assert.InRange(MathF.Abs(r.X + 1f), 0f, Tol);
        Assert.InRange(MathF.Abs(r.Y), 0f, Tol);
        Assert.InRange(MathF.Abs(r.Z), 0f, Tol);
    }

    [Fact]
    public void Normalize_Norm_Negation()
    {
        var q = new Quatf(1f, 2f, 3f, 4f);
        Assert.Equal(30f, q.NormSquared());
        Quatf n = q.Normalize();
        float inv = 1f / MathF.Sqrt(30f);
        Assert.Equal((1f * inv, 2f * inv, 3f * inv, 4f * inv), (n.W, n.X, n.Y, n.Z));
        Quatf neg = -new Quatf(0f, 1f, 0f, 0f);
        Assert.Equal(BitConverter.SingleToUInt32Bits(0f), BitConverter.SingleToUInt32Bits(neg.W));
        Assert.Equal(-1f, neg.X);
    }
}
