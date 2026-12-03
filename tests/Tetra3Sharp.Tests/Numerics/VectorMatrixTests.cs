using Tetra3Sharp.Numerics;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Numerics;

public class VectorMatrixTests
{
    private static uint Bits(float x) => BitConverter.SingleToUInt32Bits(x);

    private static ulong Bits(double x) => BitConverter.DoubleToUInt64Bits(x);

    [Fact]
    public void Dot_SumsLeftToRight()
    {
        // ((1e8 + -1e8) + 1) = 1, whereas 1e8 + (-1e8 + 1) = 0 in f32.
        var a = new Vec3f(1e8f, -1e8f, 1f);
        var ones = new Vec3f(1f, 1f, 1f);
        Assert.Equal(1f, a.Dot(ones));
        Assert.Equal(32f, new Vec3f(1f, 2f, 3f).Dot(new Vec3f(4f, 5f, 6f)));

        var ad = new Vec3d(1e17, -1e17, 1.0);
        Assert.Equal(1.0, ad.Dot(new Vec3d(1.0, 1.0, 1.0)));
    }

    [Fact]
    public void Dot_AllNegativeZeroProducts_GiveePositiveZero()
    {
        var a = new Vec3f(-0f, -0f, -0f);
        var b = new Vec3f(1f, 1f, 1f);
        Assert.Equal(Bits(0f), Bits(a.Dot(b)));
        Assert.Equal(Bits(0.0), Bits(new Vec3d(-0.0, -0.0, -0.0).Dot(new Vec3d(1.0, 1.0, 1.0))));

        // Matrix products accumulate from a zero matrix too.
        Mat3f m = Mat3f.Identity * -0f;
        Vec3f mv = m * b;
        Assert.Equal(Bits(0f), Bits(mv.X));
        Assert.Equal(Bits(0f), Bits((m * Mat3f.Identity).M11));
        Assert.Equal(Bits(0.0), Bits((Mat3d.Identity * -0.0 * new Vec3d(1.0, 1.0, 1.0)).Z));
    }

    [Fact]
    public void Negation_IsZeroMinusX()
    {
        Vec3f n = -new Vec3f(0f, 1f, -2f);
        Assert.Equal(Bits(0f), Bits(n.X)); // 0 - (+0) = +0, not -0
        Assert.Equal(-1f, n.Y);
        Assert.Equal(2f, n.Z);
        Assert.Equal(Bits(0f), Bits((-Mat3f.Zero).M00));
        Assert.Equal(Bits(0.0), Bits((-Vec3d.Zero).Y));
    }

    [Fact]
    public void Norm_IsKahan_NormSquared_IsPlainDot()
    {
        Assert.Equal(5f, new Vec3f(3f, 4f, 0f).Norm());
        Assert.Equal(13.0, new Vec3d(3.0, 4.0, 12.0).Norm());

        // Kahan reference written out independently.
        var rng = new Rng(21);
        for (int t = 0; t < 1000; t++)
        {
            var v = new Vec3f(rng.Gauss() * 1e3f, rng.Gauss(), rng.Gauss() * 1e-3f);
            float sum = 0f, comp = 0f;
            foreach (float c in new[] { v.X, v.Y, v.Z })
            {
                float y = (c * c) - comp;
                float s = sum + y;
                comp = (s - sum) - y;
                sum = s;
            }
            Assert.Equal(Bits(MathF.Sqrt(sum)), Bits(v.Norm()));
            float plain = 0f;
            plain += v.X * v.X;
            plain += v.Y * v.Y;
            plain += v.Z * v.Z;
            Assert.Equal(Bits(plain), Bits(v.NormSquared()));
        }
    }

    [Fact]
    public void Normalize_MultipliesByReciprocal()
    {
        var rng = new Rng(4);
        int differsFromDivide = 0;
        for (int t = 0; t < 2000; t++)
        {
            var v = new Vec3f(rng.Gauss(), rng.Gauss(), rng.Gauss());
            float inv = 1f / v.Norm();
            Vec3f u = v.Normalize();
            Assert.Equal(Bits(v.X * inv), Bits(u.X));
            Assert.Equal(Bits(v.Y * inv), Bits(u.Y));
            Assert.Equal(Bits(v.Z * inv), Bits(u.Z));
            if (Bits(v.X / v.Norm()) != Bits(u.X)) differsFromDivide++;
        }
        Assert.True(differsFromDivide > 0);

        var d = new Vec3d(3.0, 4.0, 0.0).Normalize();
        Assert.Equal(3.0 * (1.0 / 5.0), d.X);
    }

    [Fact]
    public void Cross_RightHanded_AndAnticommutative()
    {
        var x = new Vec3f(1f, 0f, 0f);
        var y = new Vec3f(0f, 1f, 0f);
        Vec3f z = x.Cross(y);
        Assert.Equal((0f, 0f, 1f), (z.X, z.Y, z.Z));

        var a = new Vec3d(1.0, 2.0, 3.0);
        var b = new Vec3d(4.0, 5.0, 6.0);
        Vec3d ab = a.Cross(b);
        Vec3d ba = b.Cross(a);
        Assert.Equal((-3.0, 6.0, -3.0), (ab.X, ab.Y, ab.Z));
        Assert.Equal((-ab.X, -ab.Y, -ab.Z), (ba.X, ba.Y, ba.Z));
    }

    [Fact]
    public void MatrixProducts_MatchNumerisLoopOrder()
    {
        var rng = new Rng(17);
        for (int t = 0; t < 200; t++)
        {
            var a = RandomMat(rng);
            var b = RandomMat(rng);
            Mat3f c = a * b;
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    float acc = 0f;
                    for (int k = 0; k < 3; k++) acc = acc + (a[i, k] * b[k, j]);
                    Assert.Equal(Bits(acc), Bits(c[i, j]));
                }
            }

            var v = new Vec3f(rng.Gauss(), rng.Gauss(), rng.Gauss());
            Vec3f av = a * v;
            for (int i = 0; i < 3; i++)
            {
                float acc = 0f;
                for (int k = 0; k < 3; k++) acc = acc + (a[i, k] * v[k]);
                Assert.Equal(Bits(acc), Bits(av[i]));
            }
        }
    }

    [Fact]
    public void Matrix_RowMajorIndexing_Transpose_Det()
    {
        var m = new Mat3f(1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f, 10f);
        Assert.Equal(2f, m[0, 1]);
        Assert.Equal(4f, m[1, 0]);
        Assert.Equal(4f, m.Transpose()[0, 1]);
        Assert.Equal(-3f, m.Det());
        Assert.Equal(1f, Mat3f.Identity.Det());

        var md = new Mat3d(2.0, 0.0, 0.0, 0.0, 3.0, 0.0, 0.0, 0.0, 4.0);
        Assert.Equal(24.0, md.Det());
        Assert.Equal(-24.0, (md * -1.0).Det());

        Vec3f r1 = m.Row(1);
        Vec3f c2 = m.Col(2);
        Assert.Equal((4f, 5f, 6f), (r1.X, r1.Y, r1.Z));
        Assert.Equal((3f, 6f, 10f), (c2.X, c2.Y, c2.Z));
        Assert.Equal(m.Row(2).X, Mat3f.FromRows(m.Row(0), m.Row(1), m.Row(2)).M20);
    }

    [Fact]
    public void Det_Singular_And_ReflectionSign()
    {
        // numeris square.rs det_singular, at 3x3: a dependent row gives an exact zero.
        var s = new Mat3f(1f, 2f, 3f, 2f, 4f, 6f, 7f, 8f, 10f);
        Assert.Equal(0f, s.Det());
        var sd = new Mat3d(1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0, 8.0, 9.0);
        Assert.InRange(Math.Abs(sd.Det()), 0.0, 1e-12);

        // tetra3 reads det(R)'s sign as parity: a reflection is negative, a rotation positive.
        var flip = new Mat3f(1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, -1f);
        Assert.Equal(-1f, flip.Det());
        var rng = new Rng(91);
        for (int t = 0; t < 500; t++)
        {
            Quatf q = new Quatf(rng.Gauss(), rng.Gauss(), rng.Gauss(), rng.Gauss()).Normalize();
            Mat3f rot = q.ToRotationMatrix();
            Assert.InRange(rot.Det(), 1f - 1e-5f, 1f + 1e-5f);
            Assert.InRange((rot * flip).Det(), -1f - 1e-5f, -1f + 1e-5f);
        }
    }

    [Fact]
    public void Outer_And_Casts()
    {
        var a = new Vec3d(1.0, 2.0, 3.0);
        var b = new Vec3d(4.0, 5.0, 6.0);
        Mat3d o = a.Outer(b);
        Assert.Equal(4.0, o[0, 0]);
        Assert.Equal(6.0, o[0, 2]);
        Assert.Equal(15.0, o[2, 1]);

        Mat3f f = (o * 0.1).ToMat3f();
        Assert.Equal((float)(15.0 * 0.1), f[2, 1]);
        Assert.Equal((double)f[2, 1], f.ToMat3d()[2, 1]);
        Assert.Equal(2.0, new Vec3f(1f, 2f, 3f).ToVec3d().Y);
        Assert.Equal((float)0.1, new Vec3d(0.1, 0, 0).ToVec3f().X);
    }

    private static Mat3f RandomMat(Rng rng) => new(
        rng.Gauss(), rng.Gauss(), rng.Gauss(),
        rng.Gauss(), rng.Gauss(), rng.Gauss(),
        rng.Gauss(), rng.Gauss(), rng.Gauss());
}
