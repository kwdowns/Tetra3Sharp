using System.Numerics;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.LinearAlgebra;

public class QuaternionMathTests
{
    private const float Tol = 2e-6f;

    private static Quaternion RandomUnitQuat(Rng rng) =>
        Quaternion.Normalize(QuaternionMath.Create(rng.Gauss(), rng.Gauss(), rng.Gauss(), rng.Gauss()));

    private static void AssertSameRotation(Quaternion a, Quaternion b, float tol)
    {
        // q and -q are the same rotation.
        float s = Quaternion.Dot(a, b) < 0f ? -1f : 1f;
        Assert.InRange(MathF.Abs(a.W - (s * b.W)), 0f, tol);
        Assert.InRange(MathF.Abs(a.X - (s * b.X)), 0f, tol);
        Assert.InRange(MathF.Abs(a.Y - (s * b.Y)), 0f, tol);
        Assert.InRange(MathF.Abs(a.Z - (s * b.Z)), 0f, tol);
    }

    private static void AssertMatNear(Float3x3 a, Float3x3 b, float tol)
    {
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++) Assert.InRange(MathF.Abs(a[i, j] - b[i, j]), 0f, tol);
        }
    }

    [Fact]
    public void Create_IsScalarFirst()
    {
        Quaternion q = QuaternionMath.Create(1f, 2f, 3f, 4f);
        Assert.Equal((1f, 2f, 3f, 4f), (q.W, q.X, q.Y, q.Z));
    }

    [Fact]
    public void Quaternion_Matrix_Quaternion_RoundTrip()
    {
        var rng = new Rng(1234);
        for (int t = 0; t < 5000; t++)
        {
            Quaternion q = RandomUnitQuat(rng);
            Quaternion back = QuaternionMath.FromRotationMatrix(QuaternionMath.ToRotationMatrix(q));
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
            Float3x3 r = SyntheticSky.RotationFromRaDecRoll(ra, dec, roll);
            Assert.InRange(MathF.Abs(r.Det() - 1f), 0f, 1e-5f);
            Float3x3 back = QuaternionMath.ToRotationMatrix(QuaternionMath.FromRotationMatrix(r));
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
        Quaternion q = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(ax, ay, az)), MathF.PI);
        Float3x3 r = QuaternionMath.ToRotationMatrix(q);
        Assert.True(r.M00 + r.M11 + r.M22 <= 0f);
        AssertMatNear(r, QuaternionMath.ToRotationMatrix(QuaternionMath.FromRotationMatrix(r)), 5e-6f);
        AssertSameRotation(q, QuaternionMath.FromRotationMatrix(r), 1e-6f);
    }

    [Fact]
    public void FromRotationMatrix_Identity_And_Literal()
    {
        Quaternion q = QuaternionMath.FromRotationMatrix(Float3x3.Identity);
        Assert.Equal(Quaternion.Identity, q);

        // 90° about z: trace = 1 > 0 branch. s = sqrt(2), w = s * 0.5, k = 0.5 / s.
        var rz = new Float3x3(0f, -1f, 0f, 1f, 0f, 0f, 0f, 0f, 1f);
        Quaternion qz = QuaternionMath.FromRotationMatrix(rz);
        float s = MathF.Sqrt(2f);
        Assert.Equal(s * 0.5f, qz.W);
        Assert.Equal((1f - (-1f)) * (0.5f / s), qz.Z);
        Assert.Equal(0f, qz.X);
    }

    /// <summary>
    /// The conversions follow System.Numerics' own quaternion conventions: its product composes like
    /// the matrices (Hamilton), and <see cref="Vector3.Transform(Vector3, Quaternion)"/> rotates like
    /// the column-vector matrix, so <see cref="Solution.Quaternion"/> works with System.Numerics directly.
    /// </summary>
    [Fact]
    public void AgreesWithSystemNumericsConventions()
    {
        var rng = new Rng(55);
        for (int t = 0; t < 2000; t++)
        {
            Quaternion a = RandomUnitQuat(rng);
            Quaternion b = RandomUnitQuat(rng);
            AssertMatNear(
                QuaternionMath.ToRotationMatrix(a * b),
                QuaternionMath.ToRotationMatrix(a) * QuaternionMath.ToRotationMatrix(b),
                1e-5f);

            Float3 v = rng.Direction();
            Vector3 byQ = Vector3.Transform(new Vector3(v.X, v.Y, v.Z), a);
            Float3 byM = QuaternionMath.ToRotationMatrix(a) * v;
            Assert.InRange((new Float3(byQ.X, byQ.Y, byQ.Z) - byM).Norm(), 0f, 2e-6f);
        }

        // i * j = k
        Quaternion k = QuaternionMath.Create(0f, 1f, 0f, 0f) * QuaternionMath.Create(0f, 0f, 1f, 0f);
        Assert.Equal((0f, 0f, 0f, 1f), (k.W, k.X, k.Y, k.Z));
    }

    [Fact]
    public void Matrix3F_FromQuaternion_IsTheRotationMatrix()
    {
        var rng = new Rng(9);
        for (int t = 0; t < 100; t++)
        {
            Quaternion q = RandomUnitQuat(rng);
            Assert.Equal(Matrix3F.From(QuaternionMath.ToRotationMatrix(q)), Matrix3F.FromQuaternion(q));
        }
    }
}
