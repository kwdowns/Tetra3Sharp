// Ported to C# from tetra3 0.14.0 (src/camera_model.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;
using Xunit;

namespace Tetra3Sharp.Tests;

/// <summary>The <c>camera_model.rs</c> unit tests, plus C#-only checks of the postcard codec.</summary>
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
        Assert.Throws<Tetra3Exception>(() => (cam with { FocalLengthPx = 0.0 }).Validate());
        Assert.Throws<Tetra3Exception>(() => (cam with { FocalLengthPx = 5000.0, CrpixX = double.NaN }).Validate());
        Assert.Throws<Tetra3Exception>(() => (cam with { ImageHeight = 0 }).Validate());

        // load_from_file used to hand back whatever decoded, deferring the failure to first use.
        string tmp = Path.Combine(Path.GetTempPath(), $"test_camera_model_invalid_{Guid.NewGuid():N}.bin");
        try
        {
            File.WriteAllBytes(tmp, (cam with { FocalLengthPx = 0.0 }).ToBytes());
            var e = Assert.Throws<Tetra3Exception>(() => CameraModel.LoadFromFile(tmp));
            Assert.Equal(Tetra3ErrorKind.InvalidInput, e.Kind);
        }
        finally
        {
            File.Delete(tmp);
        }

        // Distortion invariants are checked through the same path: a truncated coefficient vector
        // must fail validation, not throw later.
        PolynomialDistortion zero = PolynomialDistortion.Zero(4, 512.0);
        var truncated = new PolynomialDistortion(4, 512.0, zero.ACoeffs[..2].ToArray(), zero.BCoeffs.ToArray(), zero.ApCoeffs.ToArray(), zero.BpCoeffs.ToArray());
        Assert.Throws<Tetra3Exception>(() => (cam with { Distortion = truncated }).Validate());
    }

    [Fact]
    public void SaveLoadRoundtrip()
    {
        var cam = new CameraModel(5000.0, 2048, 1536)
        {
            CrpixX = 1.5,
            CrpixY = -2.3,
            ParityFlip = true,
            Distortion = new RadialDistortion(-0.1, 0.05, 0.0),
        };
        string tmp = Path.Combine(Path.GetTempPath(), $"test_camera_model_{Guid.NewGuid():N}.bin");
        try
        {
            cam.SaveToFile(tmp);
            CameraModel loaded = CameraModel.LoadFromFile(tmp);
            Assert.Equal(cam.FocalLengthPx, loaded.FocalLengthPx);
            Assert.Equal(cam.ImageWidth, loaded.ImageWidth);
            Assert.Equal(cam.ImageHeight, loaded.ImageHeight);
            Assert.Equal(cam.CrpixX, loaded.CrpixX);
            Assert.Equal(cam.CrpixY, loaded.CrpixY);
            Assert.Equal(cam.ParityFlip, loaded.ParityFlip);
            (double xi1, double eta1) = cam.PixelToTanplane(100.0, 200.0);
            (double xi2, double eta2) = loaded.PixelToTanplane(100.0, 200.0);
            Assert.True(Math.Abs(xi1 - xi2) < 1e-15);
            Assert.True(Math.Abs(eta1 - eta2) < 1e-15);
            Assert.Equal(cam, loaded);
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    // ── C#-only ──

    [Fact]
    public void EqualityComparesTheDistortionByValue()
    {
        var a = new CameraModel(5000.0, 1024, 768) { Distortion = new RadialDistortion(-1e-8, 0, 0, 1e-7, 0, 3, 4) };
        var b = new CameraModel(5000.0, 1024, 768) { Distortion = new RadialDistortion(-1e-8, 0, 0, 1e-7, 0, 3, 4) };
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, b with { Distortion = new RadialDistortion(-1e-8, 0, 0) });
        Assert.NotEqual(a, b with { Distortion = null });
        double[] coeffs = [0.0, 1e-3, 0.0, 2e-4, 0.0, 0.0];
        var p = a with { Distortion = new PolynomialDistortion(2, 512.0, coeffs, coeffs) };
        var q = a with { Distortion = new PolynomialDistortion(2, 512.0, coeffs, coeffs) };
        Assert.Equal(p, q);
        Assert.NotEqual(p, q with { Distortion = PolynomialDistortion.Zero(2, 512.0) });
    }

    [Fact]
    public void FromFovDegMatchesFromFov()
    {
        Assert.Equal(CameraModel.FromFov(RustMath.ToRadians(10.0), 1280, 720), CameraModel.FromFovDeg(10.0, 1280, 720));
        Assert.Throws<ArgumentOutOfRangeException>(() => CameraModel.FromFovDeg(180.0, 1280, 720));
        Assert.Throws<ArgumentOutOfRangeException>(() => CameraModel.FromFovDeg(double.NaN, 1280, 720));
        Assert.Throws<ArgumentOutOfRangeException>(() => CameraModel.FromFovDeg(10.0, 1280, 0));
    }

    [Fact]
    public void PostcardLayout()
    {
        var cam = new CameraModel(1.0, 300, 2) { CrpixX = 2.0, ParityFlip = true };
        byte[] bytes = cam.ToBytes();
        Assert.Equal(
            "000000000000F03F" + "AC02" + "02" + "0000000000000040" + "0000000000000000" + "01" + "00",
            Convert.ToHexString(bytes));
        // Trailing bytes are ignored, as postcard's from_bytes does.
        Assert.Equal(cam, CameraModel.FromBytes([.. bytes, 0xFF]));
    }

    [Fact]
    public void PostcardDecodeErrors()
    {
        var cam = new CameraModel(5000.0, 1024, 768) { Distortion = new RadialDistortion(-1e-8, 1e-15, 0.0, 1e-7, -2e-7, 3.0, 4.0) };
        byte[] bytes = cam.ToBytes();
        // Short input: every field is required (serde(default) has no effect under postcard).
        var e = Assert.Throws<Tetra3Exception>(() => CameraModel.FromBytes(bytes.AsSpan(0, bytes.Length - 8)));
        Assert.Equal(Tetra3ErrorKind.Postcard, e.Kind);
        Assert.Equal("Hit the end of buffer, expected more data", e.Detail);

        byte[] badBool = cam.ToBytes();
        badBool[8 + 2 + 2 + 16] = 2;
        e = Assert.Throws<Tetra3Exception>(() => CameraModel.FromBytes(badBool));
        Assert.Equal("Found a bool that wasn't 0 or 1", e.Detail);

        byte[] badVariant = cam.ToBytes();
        badVariant[8 + 2 + 2 + 16 + 1] = 3;
        e = Assert.Throws<Tetra3Exception>(() => CameraModel.FromBytes(badVariant));
        Assert.Equal(Tetra3ErrorKind.Postcard, e.Kind);
        Assert.Equal("Serde Deserialization Error", e.Detail);

        // A polynomial whose coefficient vector claims more elements than the input holds.
        var poly = cam with { Distortion = PolynomialDistortion.Zero(2, 512.0) };
        byte[] p = poly.ToBytes();
        int lenAt = 8 + 2 + 2 + 16 + 1 + 1 + 1 + 8;
        Assert.Equal(6, p[lenAt]);
        p[lenAt] = 0x7F;
        e = Assert.Throws<Tetra3Exception>(() => CameraModel.FromBytes(p));
        Assert.Equal("Hit the end of buffer, expected more data", e.Detail);
    }
}
