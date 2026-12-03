// Ported to C# from tetra3 0.14.0 (src/distortion/radial.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Xunit;

namespace Tetra3Sharp.Tests.Distortions;

/// <summary>The <c>radial.rs</c> unit tests.</summary>
public sealed class RadialDistortionTests
{
    [Fact]
    public void RoundtripOffCenter()
    {
        // Mosaic-style: distortion centred near a detector corner.
        var d = new RadialDistortion(-5e-9, 1e-15, 0.0, 1e-7, -2e-7, -1100.0, -1080.0);
        foreach ((double x, double y) in new[] { (0.0, 0.0), (-900.0, -1000.0), (1024.0, 1024.0) })
        {
            (double xd, double yd) = d.Distort(x, y);
            (double xu, double yu) = d.Undistort(xd, yd);
            Assert.True(Math.Abs(xu - x) < 1e-6 && Math.Abs(yu - y) < 1e-6, $"roundtrip failed at ({x}, {y}): got ({xu}, {yu})");
        }
        // Distortion must vanish at the model's own centre.
        (double cx, double cy) = d.Distort(-1100.0, -1080.0);
        Assert.True(Math.Abs(cx + 1100.0) < 1e-9 && Math.Abs(cy + 1080.0) < 1e-9);
    }

    [Fact]
    public void RoundtripRadialOnly()
    {
        var d = new RadialDistortion(-7e-9, 2e-15, 0.0);
        foreach ((double x, double y) in new[] { (100.0, 200.0), (500.0, 300.0), (0.0, 1000.0), (1024.0, 512.0) })
        {
            (double xd, double yd) = d.Distort(x, y);
            (double xu, double yu) = d.Undistort(xd, yd);
            Assert.True(Math.Abs(xu - x) < 1e-6 && Math.Abs(yu - y) < 1e-6, $"Roundtrip failed for ({x}, {y}): got ({xu}, {yu})");
        }
    }

    [Fact]
    public void RoundtripFullBrownConrady()
    {
        var d = new RadialDistortion(-7e-9, 2e-15, 0.0, 5e-7, -3e-7);
        foreach ((double x, double y) in new[] { (100.0, 200.0), (500.0, 300.0), (0.0, 1000.0), (1024.0, 512.0), (-800.0, -700.0) })
        {
            (double xd, double yd) = d.Distort(x, y);
            (double xu, double yu) = d.Undistort(xd, yd);
            Assert.True(Math.Abs(xu - x) < 1e-6 && Math.Abs(yu - y) < 1e-6, $"Roundtrip failed for ({x}, {y}): got ({xu}, {yu})");
        }
    }

    [Fact]
    public void ZeroDistortion()
    {
        var d = new RadialDistortion(0.0, 0.0, 0.0);
        (double xu, double yu) = d.Undistort(100.0, 200.0);
        Assert.True(Math.Abs(xu - 100.0) < 1e-12);
        Assert.True(Math.Abs(yu - 200.0) < 1e-12);
    }

    [Fact]
    public void Origin()
    {
        var d = new RadialDistortion(-1e-6, 1e-12, 0.0);
        (double xu, double yu) = d.Undistort(0.0, 0.0);
        Assert.True(Math.Abs(xu) < 1e-12);
        Assert.True(Math.Abs(yu) < 1e-12);
    }

    // ── C#-only ──

    [Fact]
    public void ValidateRejectsNonFinite()
    {
        new RadialDistortion(-1e-8, 0, 0).Validate();
        Assert.Throws<Tetra3Exception>(() => new RadialDistortion(double.NaN, 0, 0).Validate());
        Assert.Throws<Tetra3Exception>(() => new RadialDistortion(0, 0, 0, 0, 0, double.PositiveInfinity, 0).Validate());
    }

    [Fact]
    public void CentroidHelpersRoundTrip()
    {
        var d = new RadialDistortion(-7e-9, 2e-15, 0.0, 5e-7, -3e-7);
        var c = new Centroid(400.0f, -300.0f, 12.5f, 1.0f, 0.1f, 2.0f);
        Centroid distorted = c.Distort(d);
        (double xd, double yd) = d.Distort(400.0, -300.0);
        Assert.Equal((float)xd, distorted.X);
        Assert.Equal((float)yd, distorted.Y);
        Assert.Equal(c.Mass, distorted.Mass);
        Assert.Equal(c.Cov, distorted.Cov);
        Centroid back = distorted.Undistort(d);
        Assert.True(Math.Abs(back.X - c.X) < 1e-3f && Math.Abs(back.Y - c.Y) < 1e-3f);
    }
}
