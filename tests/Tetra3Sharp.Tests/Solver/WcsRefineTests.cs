// Ported to C# from tetra3 0.14.0 (src/solver/wcs_refine.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;
using Tetra3Sharp.Solver;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>The <c>wcs_refine.rs</c> unit tests.</summary>
public sealed class WcsRefineTests
{
    [Fact]
    public void TanProjectRoundtrip()
    {
        const double crvalRa = 1.2, crvalDec = 0.3;
        foreach ((double ra, double dec) in new[] { (1.21, 0.31), (1.25, 0.25), (1.15, 0.35), (1.0, 0.0) })
        {
            Assert.True(WcsRefine.TanProject(ra, dec, crvalRa, crvalDec, out double xi, out double eta));
            (double ra2, double dec2) = WcsRefine.InverseTanProject(xi, eta, crvalRa, crvalDec);
            Assert.True(Math.Abs(ra - ra2) < 1e-12 && Math.Abs(dec - dec2) < 1e-12);
        }
    }

    [Fact]
    public void TanProjectAtReference()
    {
        Assert.True(WcsRefine.TanProject(2.0, -0.5, 2.0, -0.5, out double xi, out double eta));
        Assert.True(Math.Abs(xi) < 1e-15 && Math.Abs(eta) < 1e-15);
    }

    [Fact]
    public void TanProjectBehind() => Assert.False(WcsRefine.TanProject(Math.PI, 0.0, 0.0, 0.0, out _, out _));

    [Fact]
    public void InverseTanProjectAtOrigin()
    {
        (double ra, double dec) = WcsRefine.InverseTanProject(0.0, 0.0, 1.5, 0.7);
        Assert.True(Math.Abs(ra - 1.5) < 1e-15);
        Assert.True(Math.Abs(dec - 0.7) < 1e-15);
    }

    [Fact]
    public void Solve3x3Identity()
    {
        double[] x = new double[3];
        Assert.True(WcsRefine.Solve3x3([1, 0, 0, 0, 1, 0, 0, 0, 1], [3.0, 5.0, 7.0], x));
        Assert.True(Math.Abs(x[0] - 3.0) < 1e-12);
        Assert.True(Math.Abs(x[1] - 5.0) < 1e-12);
        Assert.True(Math.Abs(x[2] - 7.0) < 1e-12);
    }

    [Fact]
    public void Solve3x3Known()
    {
        double[] x = new double[3];
        Assert.True(WcsRefine.Solve3x3([2, 3, 1, 1, 1, 1, 1, 2, 3], [11.0, 6.0, 14.0], x));
        Assert.True(Math.Abs(x[0] - 1.0) < 1e-10);
        Assert.True(Math.Abs(x[1] - 2.0) < 1e-10);
        Assert.True(Math.Abs(x[2] - 3.0) < 1e-10);
    }

    [Fact]
    public void Solve3x3Singular() =>
        Assert.False(WcsRefine.Solve3x3([1, 2, 3, 2, 4, 6, 1, 1, 1], [6.0, 12.0, 3.0], new double[3]));

    [Fact]
    public void CovarianceFromNormalScalesTheInverse()
    {
        // Diagonal normal matrix: cov = σ²·diag(1/a).
        double[] ata = [4.0, 0.0, 0.0, 0.0, 2.0, 0.0, 0.0, 0.0, 1.0];
        const int n = 10; // dof = 17
        const double sumR2 = 17.0 * 1e-10; // σ² = 1e-10
        Mat3d cov = WcsRefine.CovarianceFromNormal(ata, sumR2, n);
        Assert.True(Math.Abs(cov[0, 0] - (1e-10 / 4.0)) < 1e-22);
        Assert.True(Math.Abs(cov[1, 1] - (1e-10 / 2.0)) < 1e-22);
        Assert.True(Math.Abs(cov[2, 2] - 1e-10) < 1e-22);
        Assert.Equal(0.0, cov[0, 1]);
        // Unconstrained: too few stars, or a singular normal matrix.
        Assert.True(double.IsInfinity(WcsRefine.CovarianceFromNormal(ata, 1.0, 1)[0, 0]));
        double[] singular = [1.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 1.0];
        Assert.True(double.IsInfinity(WcsRefine.CovarianceFromNormal(singular, 1.0, 10)[1, 1]));
    }

    [Fact]
    public void CdInverseRoundtrip()
    {
        var cd = new Matrix2D(1.2e-5, -3.0e-6, 2.5e-6, 1.1e-5);
        Assert.True(WcsRefine.CdInverse(cd, out Matrix2D inv));
        double i00 = (cd.A00 * inv.A00) + (cd.A01 * inv.A10);
        double i01 = (cd.A00 * inv.A01) + (cd.A01 * inv.A11);
        double i10 = (cd.A10 * inv.A00) + (cd.A11 * inv.A10);
        double i11 = (cd.A10 * inv.A01) + (cd.A11 * inv.A11);
        Assert.True(Math.Abs(i00 - 1.0) < 1e-12);
        Assert.True(Math.Abs(i01) < 1e-12);
        Assert.True(Math.Abs(i10) < 1e-12);
        Assert.True(Math.Abs(i11 - 1.0) < 1e-12);
    }

    [Fact]
    public void CdFromThetaNoParity()
    {
        const double theta = 0.3, ps = 1.7e-5;
        Matrix2D cd = WcsRefine.CdFromTheta(theta, ps, false);
        Assert.True((cd.A00 * cd.A11) - (cd.A01 * cd.A10) > 0.0);
        (double c, double s) = (Math.Cos(theta), Math.Sin(theta));
        AssertCd(cd, new Matrix2D(ps * c, -ps * s, ps * s, ps * c));
    }

    [Fact]
    public void CdFromThetaWithParity()
    {
        const double theta = -0.5, ps = 2.0e-5;
        Matrix2D cd = WcsRefine.CdFromTheta(theta, ps, true);
        Assert.True((cd.A00 * cd.A11) - (cd.A01 * cd.A10) < 0.0);
        (double c, double s) = (Math.Cos(theta), Math.Sin(theta));
        AssertCd(cd, new Matrix2D(-ps * c, -ps * s, -ps * s, ps * c));
    }

    [Fact]
    public void PredictTanplaneRoundtrip()
    {
        double cosT = Math.Cos(0.3), sinT = Math.Sin(0.3);
        const double ps = 1.5e-5;
        (double xi, double eta) = WcsRefine.PredictTanplane(100.0, -200.0, cosT, sinT, ps);
        (double px2, double py2) = WcsRefine.PredictPixel(xi, eta, cosT, sinT, 1.0 / ps);
        Assert.True(Math.Abs(100.0 - px2) < 1e-10);
        Assert.True(Math.Abs(-200.0 - py2) < 1e-10);
    }

    [Fact]
    public void WcsToRotationSimple()
    {
        const double crvalRa = Math.PI / 2.0, crvalDec = 0.0;
        const uint width = 1000;
        double f = (width / 2.0) / Math.Tan(RustMath.ToRadians(10.0) / 2.0);
        double ps = 1.0 / f;
        (Mat3f rot, float fov, bool parity) = WcsRefine.WcsToRotation(new Matrix2D(ps, 0.0, 0.0, ps), crvalRa, crvalDec, width);
        Assert.False(parity);
        Assert.True(MathF.Abs(RustMath.ToDegrees(fov) - 10.0f) < 0.01f, $"FOV: {RustMath.ToDegrees(fov)}");
        Vec3f boreCam = rot * new Vec3f(0.0f, 1.0f, 0.0f);
        Assert.True(boreCam.Z > 0.99f, $"boresight z = {boreCam.Z}");
    }

    [Fact]
    public void RotationFromThetaCrvalAlwaysProper()
    {
        foreach (double theta in new[] { 0.0, 0.3, -0.5, 1.2, 3.0 })
        {
            Mat3f rot = WcsRefine.RotationFromThetaCrval(theta, 1.1, 0.4);
            Assert.True(MathF.Abs(rot.Det() - 1.0f) < 1e-5f, $"det = {rot.Det()} for theta = {theta}");
        }
    }

    [Fact]
    public void ParityConventionsConsistent()
    {
        // The fit model (predict_tanplane on x-negated pixels), the final rotation, the exported CD
        // matrix (with parity) and wcs_to_rotation must all agree for a mirrored image.
        const double crvalRa = 1.1, crvalDec = 0.4, theta = 0.3;
        double ps = RustMath.ToRadians(10.0) / 1000.0;
        Mat3f rot = WcsRefine.RotationFromThetaCrval(theta, crvalRa, crvalDec);
        double cosT = Math.Cos(theta), sinT = Math.Sin(theta);

        foreach ((double px, double py) in new[] { (300.0, -200.0), (-450.0, 100.0), (50.0, 425.0) })
        {
            double norm = Math.Sqrt((px * px * ps * ps) + (py * py * ps * ps) + 1.0);
            var vPix = new Vec3f((float)(px * ps / norm), (float)(py * ps / norm), (float)(1.0 / norm));
            Vec3f vIcrs = rot.Transpose() * vPix;
            double ra = Math.Atan2(vIcrs.Y, vIcrs.X);
            double dec = Math.Asin(vIcrs.Z);

            Assert.True(WcsRefine.TanProject(ra, dec, crvalRa, crvalDec, out double xiCat, out double etaCat));
            (double xiFit, double etaFit) = WcsRefine.PredictTanplane(px, py, cosT, sinT, ps);
            Assert.True(Math.Abs(xiCat - xiFit) < 1e-6 && Math.Abs(etaCat - etaFit) < 1e-6, $"rotation/fit mismatch at ({px}, {py})");

            // The CD matrix applies to observed pixels (x mirrored back).
            (double xObs, double yObs) = (-px, py);
            Matrix2D cd = WcsRefine.CdFromTheta(theta, ps, true);
            double xiCd = (cd.A00 * xObs) + (cd.A01 * yObs);
            double etaCd = (cd.A10 * xObs) + (cd.A11 * yObs);
            Assert.True(Math.Abs(xiCd - xiFit) < 1e-12 && Math.Abs(etaCd - etaFit) < 1e-12, $"CD/fit mismatch at ({px}, {py})");
        }

        (Mat3f rotBack, _, bool parity) = WcsRefine.WcsToRotation(WcsRefine.CdFromTheta(theta, ps, true), crvalRa, crvalDec, 1000);
        Assert.True(parity, "det(CD) < 0 must report parity_flip");
        Assert.True(MathF.Abs(rotBack.Det() - 1.0f) < 1e-5f);
        double ang = RotationAngleBetween(rot, rotBack);
        Assert.True(ang < 1e-6, $"wcs_to_rotation disagrees with rotation_from_theta_crval by {ang:E2} rad");
    }

    /// <summary>Angle of the relative rotation between two rotation matrices, radians.</summary>
    private static double RotationAngleBetween(in Mat3f a, in Mat3f b)
    {
        Mat3f rel = a * b.Transpose();
        double trace = rel.M00 + rel.M11 + rel.M22;
        return Math.Acos(Math.Clamp((trace - 1.0) / 2.0, -1.0, 1.0));
    }

    private static void AssertCd(in Matrix2D got, in Matrix2D want)
    {
        Assert.True(Math.Abs(got.A00 - want.A00) < 1e-18);
        Assert.True(Math.Abs(got.A01 - want.A01) < 1e-18);
        Assert.True(Math.Abs(got.A10 - want.A10) < 1e-18);
        Assert.True(Math.Abs(got.A11 - want.A11) < 1e-18);
    }
}
