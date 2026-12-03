// Ported to C# from tetra3 0.14.0 (src/distortion/polynomial.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;
using Xunit;

namespace Tetra3Sharp.Tests.Distortions;

/// <summary>The <c>polynomial.rs</c> unit tests.</summary>
public sealed class PolynomialDistortionTests
{
    [Fact]
    public void NumCoeffs()
    {
        Assert.Equal(1UL, PolynomialDistortion.NumCoeffs(0));
        Assert.Equal(3UL, PolynomialDistortion.NumCoeffs(1));
        Assert.Equal(6UL, PolynomialDistortion.NumCoeffs(2));
        Assert.Equal(10UL, PolynomialDistortion.NumCoeffs(3));
        Assert.Equal(15UL, PolynomialDistortion.NumCoeffs(4));
        Assert.Equal(21UL, PolynomialDistortion.NumCoeffs(5));
    }

    [Fact]
    public void CoeffIndex()
    {
        Assert.Equal(0, PolynomialDistortion.CoeffIndex(0, 0));
        Assert.Equal(1, PolynomialDistortion.CoeffIndex(1, 0));
        Assert.Equal(2, PolynomialDistortion.CoeffIndex(0, 1));
        Assert.Equal(3, PolynomialDistortion.CoeffIndex(2, 0));
        Assert.Equal(4, PolynomialDistortion.CoeffIndex(1, 1));
        Assert.Equal(5, PolynomialDistortion.CoeffIndex(0, 2));
        Assert.Equal(6, PolynomialDistortion.CoeffIndex(3, 0));
        Assert.Equal(7, PolynomialDistortion.CoeffIndex(2, 1));
        Assert.Equal(8, PolynomialDistortion.CoeffIndex(1, 2));
        Assert.Equal(9, PolynomialDistortion.CoeffIndex(0, 3));
        Assert.Equal(10, PolynomialDistortion.CoeffIndex(4, 0));
        Assert.Equal(11, PolynomialDistortion.CoeffIndex(3, 1));
        Assert.Equal(12, PolynomialDistortion.CoeffIndex(2, 2));
        Assert.Equal(13, PolynomialDistortion.CoeffIndex(1, 3));
        Assert.Equal(14, PolynomialDistortion.CoeffIndex(0, 4));
    }

    [Fact]
    public void TermPairs()
    {
        Assert.Equal(
            new (uint, uint)[] { (0, 0), (1, 0), (0, 1), (2, 0), (1, 1), (0, 2), (3, 0), (2, 1), (1, 2), (0, 3) },
            PolynomialDistortion.TermPairs(3));
    }

    [Fact]
    public void NumCoeffsNoOverflow()
    {
        // (o+1)(o+2)/2 at o = 2³²−1 is 2⁶³ + 2³¹.
        Assert.Equal((1UL << 63) + (1UL << 31), PolynomialDistortion.NumCoeffs(uint.MaxValue));
    }

    [Fact]
    public void ValidateCatchesInconsistentFields()
    {
        PolynomialDistortion good = PolynomialDistortion.Zero(4, 1024.0);
        good.Validate();
        double[] a = good.ACoeffs.ToArray();
        double[] b = good.BCoeffs.ToArray();
        double[] ap = good.ApCoeffs.ToArray();
        double[] bp = good.BpCoeffs.ToArray();

        Assert.Throws<Tetra3Exception>(() => new PolynomialDistortion(4, 1024.0, a[..3], b, ap, bp).Validate());
        Assert.Throws<Tetra3Exception>(() => new PolynomialDistortion(PolynomialDistortion.MaxPolyOrder + 1, 1024.0, a, b, ap, bp).Validate());
        Assert.Throws<Tetra3Exception>(() => new PolynomialDistortion(4, 0.0, a, b, ap, bp).Validate());
        double[] bNan = (double[])b.Clone();
        bNan[2] = double.NaN;
        Assert.Throws<Tetra3Exception>(() => new PolynomialDistortion(4, 1024.0, a, bNan, ap, bp).Validate());
    }

    [Fact]
    public void UndistortNanInputReturnsWithoutThrowing()
    {
        PolynomialDistortion d = PolynomialDistortion.Zero(4, 1024.0);
        (double x, double y) = d.Undistort(double.NaN, 100.0);
        Assert.True(double.IsNaN(x));
        Assert.True(double.IsFinite(y) || double.IsNaN(y));
    }

    [Fact]
    public void ZeroDistortionRoundtrip()
    {
        PolynomialDistortion d = PolynomialDistortion.Zero(4, 1024.0);
        (double xu, double yu) = d.Undistort(100.0, -200.0);
        Assert.True(Math.Abs(xu - 100.0) < 1e-12);
        Assert.True(Math.Abs(yu + 200.0) < 1e-12);
        (double xd, double yd) = d.Distort(100.0, -200.0);
        Assert.True(Math.Abs(xd - 100.0) < 1e-12);
        Assert.True(Math.Abs(yd + 200.0) < 1e-12);
    }

    [Fact]
    public void NewtonUndistortExactInverse()
    {
        int n = (int)PolynomialDistortion.NumCoeffs(4);
        var a = new double[n];
        var b = new double[n];
        a[PolynomialDistortion.CoeffIndex(2, 0)] = 0.01;
        a[PolynomialDistortion.CoeffIndex(0, 2)] = 0.005;
        a[PolynomialDistortion.CoeffIndex(1, 1)] = -0.003;
        b[PolynomialDistortion.CoeffIndex(2, 0)] = -0.004;
        b[PolynomialDistortion.CoeffIndex(0, 2)] = 0.012;
        b[PolynomialDistortion.CoeffIndex(3, 0)] = 0.001;
        var d = new PolynomialDistortion(4, 1024.0, a, b);
        foreach ((double x, double y) in new[] { (0.0, 0.0), (100.0, -200.0), (500.0, 400.0), (-800.0, 100.0) })
        {
            (double xd, double yd) = d.Distort(x, y);
            (double xu, double yu) = d.Undistort(xd, yd);
            Assert.True(Math.Abs(xu - x) < 1e-9, $"x roundtrip {x} -> {xd} -> {xu}");
            Assert.True(Math.Abs(yu - y) < 1e-9, $"y roundtrip {y} -> {yd} -> {yu}");
        }
    }

    [Fact]
    public void DistortUndistortBasic()
    {
        int n = (int)PolynomialDistortion.NumCoeffs(4);
        var a = new double[n];
        var b = new double[n];
        a[PolynomialDistortion.CoeffIndex(2, 0)] = 0.01;
        b[PolynomialDistortion.CoeffIndex(0, 2)] = -0.005;
        var d = new PolynomialDistortion(4, 1024.0, a, b);
        (double xd, double yd) = d.Distort(0.0, 0.0);
        Assert.True(Math.Abs(xd) < 1e-12);
        Assert.True(Math.Abs(yd) < 1e-12);
        // u = v = 0.5: dx = 0.01·0.25 (normalised) · 1024 = 2.56 px.
        (xd, _) = d.Distort(512.0, 512.0);
        Assert.True(Math.Abs(xd - 512.0 - 2.56) < 1e-10);
    }

    // ── C#-only ──

    [Fact]
    public void ConstructorRejectsWhatRustPanicsOn()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PolynomialDistortion(13, 1.0, new double[105], new double[105]));
        Assert.Throws<ArgumentException>(() => new PolynomialDistortion(2, 1.0, new double[5], new double[6]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PolynomialDistortion.Zero(13, 1.0));
    }

    [Fact]
    public void PowiBuiltinsIsSquareAndMultiply()
    {
        const double x = 1.1;
        Assert.Equal(1.0, RustMath.PowiBuiltins(x, 0));
        Assert.Equal(x, RustMath.PowiBuiltins(x, 1));
        Assert.Equal(x * x, RustMath.PowiBuiltins(x, 2));
        Assert.Equal(x * (x * x), RustMath.PowiBuiltins(x, 3));
        Assert.Equal((x * x) * (x * x), RustMath.PowiBuiltins(x, 4));
        Assert.Equal(x * ((x * x) * (x * x)), RustMath.PowiBuiltins(x, 5));
        Assert.Equal((x * x) * ((x * x) * (x * x)), RustMath.PowiBuiltins(x, 6));
        Assert.Equal(1.0 / (x * x), RustMath.PowiBuiltins(x, -2));
    }

    [Fact]
    public void PowiFollowsTheHostRustTarget()
    {
        for (int n = 0; n <= 6; n++)
        {
            double want = OperatingSystem.IsWindows() ? Math.Pow(0.731, n) : RustMath.PowiBuiltins(0.731, n);
            Assert.Equal(want, RustMath.Powi(0.731, n));
        }
    }
}
