// Ported to C# from tetra3 0.14.0 (src/camera_model.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;
using Xunit;

namespace Tetra3Sharp.Tests;

/// <summary>
/// The <c>camera_model.rs</c> unit tests. Not ported: <c>test_save_load_roundtrip</c> and the file
/// half of <c>test_validate_and_load_reject_degenerate_models</c> (the postcard camera-model file is
/// not ported) and the polynomial-distortion case (distortion is out of scope).
/// </summary>
public sealed class CameraModelTests
{
    [Fact]
    public void FromFovAndRecovery()
    {
        double fovRad = RustMath.ToRadians(10.0);
        const uint width = 2048;
        CameraModel cam = CameraModel.FromFov(fovRad, width, 1536);

        Assert.True(Math.Abs(cam.FovRad() - fovRad) < 1e-12);
        // Pixel scale should be approximately fov / width for small angles.
        double ps = cam.PixelScale();
        double expectedPs = fovRad / width;
        Assert.True(Math.Abs(ps - expectedPs) / expectedPs < 0.01);
    }

    [Fact]
    public void RoundtripNoDistortion()
    {
        CameraModel cam = CameraModel.FromFov(RustMath.ToRadians(10.0), 1024, 768);
        foreach ((double px, double py) in new[] { (0.0, 0.0), (100.0, 200.0), (-300.0, 150.0), (512.0, -400.0) })
        {
            (double xi, double eta) = cam.PixelToTanplane(px, py);
            (double px2, double py2) = cam.TanplaneToPixel(xi, eta);
            Assert.True(Math.Abs(px - px2) < 1e-10 && Math.Abs(py - py2) < 1e-10);
        }
    }

    [Fact]
    public void RoundtripWithCrpix()
    {
        var cam = new CameraModel(5000.0, 1024, 768) { CrpixX = 10.0, CrpixY = -5.0 };
        foreach ((double px, double py) in new[] { (0.0, 0.0), (100.0, 200.0), (-50.0, 75.0) })
        {
            (double xi, double eta) = cam.PixelToTanplane(px, py);
            (double px2, double py2) = cam.TanplaneToPixel(xi, eta);
            Assert.True(Math.Abs(px - px2) < 1e-10 && Math.Abs(py - py2) < 1e-10);
        }
        // The optical centre maps to the tangent-plane origin.
        (double xi0, double eta0) = cam.PixelToTanplane(10.0, -5.0);
        Assert.True(Math.Abs(xi0) < 1e-12 && Math.Abs(eta0) < 1e-12);
    }

    [Fact]
    public void ParityFlip()
    {
        var normal = new CameraModel(5000.0, 1024, 768);
        CameraModel flipped = normal with { ParityFlip = true };
        (double xiN, double etaN) = normal.PixelToTanplane(100.0, 200.0);
        (double xiF, double etaF) = flipped.PixelToTanplane(100.0, 200.0);
        Assert.True(Math.Abs(xiN + xiF) < 1e-12, "parity should negate xi");
        Assert.True(Math.Abs(etaN - etaF) < 1e-12, "parity should preserve eta");
        (double px, double py) = flipped.TanplaneToPixel(xiF, etaF);
        Assert.True(Math.Abs(px - 100.0) < 1e-10 && Math.Abs(py - 200.0) < 1e-10);
    }

    [Fact]
    public void CenterPixelMapsToOrigin()
    {
        CameraModel cam = CameraModel.FromFov(RustMath.ToRadians(15.0), 2048, 1536);
        (double xi, double eta) = cam.PixelToTanplane(0.0, 0.0);
        Assert.True(Math.Abs(xi) < 1e-15 && Math.Abs(eta) < 1e-15);
    }

    [Fact]
    public void PixelToTanplaneKnownValues()
    {
        // 10° FOV, 1000 px wide: the right edge (500, 0) maps to xi ≈ tan(5°).
        CameraModel cam = CameraModel.FromFov(RustMath.ToRadians(10.0), 1000, 750);
        (double xi, _) = cam.PixelToTanplane(500.0, 0.0);
        Assert.True(Math.Abs(xi - Math.Tan(RustMath.ToRadians(5.0))) < 1e-10);
    }

    [Fact]
    public void FromFovRejectsZeroFov()
    {
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => CameraModel.FromFov(0.0, 1024, 768));
        Assert.Contains("fov_rad must be in (0, π)", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateRejectsDegenerateModels()
    {
        CameraModel cam = CameraModel.FromFov(RustMath.ToRadians(10.0), 1024, 768);
        cam.Validate();
        Assert.Throws<PlateSolveException>(() => (cam with { FocalLengthPx = 0.0 }).Validate());
        Assert.Throws<PlateSolveException>(() => (cam with { FocalLengthPx = 5000.0, CrpixX = double.NaN }).Validate());
        Assert.Throws<PlateSolveException>(() => (cam with { ImageHeight = 0 }).Validate());
    }
}
