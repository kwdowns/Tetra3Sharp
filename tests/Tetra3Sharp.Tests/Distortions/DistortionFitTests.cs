// Ported to C# from tetra3 0.14.0 (src/distortion/fit.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Distortions;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Distortions;

/// <summary>
/// The <c>fit.rs</c> unit tests. The noisy-point tests draw their Gaussian noise from the ported
/// xorshift64* <see cref="Rng"/> instead of <c>StdRng</c> / <c>rand_distr::Normal</c>, so they gate on
/// the Rust thresholds, not on the exact points.
/// </summary>
public sealed class DistortionFitTests
{
    /// <summary>~200 matched points on a jittered grid, distorted by <c>k1·r²</c>, with Gaussian noise per axis.</summary>
    private static List<MatchedPoint> NoisyPoints(double k1, double sigmaPx, ulong seed)
    {
        var rng = new Rng(seed);
        var trueD = new RadialDistortion(k1, 0.0, 0.0);
        var points = new List<MatchedPoint>();
        uint k = 0;
        for (int ix = -7; ix <= 7; ix++)
        {
            for (int iy = -6; iy <= 6; iy++)
            {
                double xIdeal = (ix * 130.0) + (k % 11);
                double yIdeal = (iy * 130.0) + (k % 7);
                k++;
                (double xd, double yd) = trueD.Distort(xIdeal, yIdeal);
                points.Add(new MatchedPoint(xd + (sigmaPx * rng.Gauss()), yd + (sigmaPx * rng.Gauss()), xIdeal, yIdeal));
            }
        }
        return points;
    }

    private static bool[] All(int n)
    {
        bool[] m = new bool[n];
        Array.Fill(m, true);
        return m;
    }

    [Fact]
    public void PolynomialSigmaClipKeepsGoodPointsUnderNoise()
    {
        List<MatchedPoint> points = NoisyPoints(-7e-9, 0.3, 7);
        int n = points.Count;
        DistortionFit.PolyFitResult fit = DistortionFit.FitPolynomialSigmaClip(points, 3, 1000.0, new DistortionFitConfig());
        int kept = fit.Mask.Count(m => m);
        Assert.True(kept >= 0.95 * n, $"sigma-clip kept only {kept}/{n} good points");
        Assert.True(fit.Iterations <= 5, $"clip loop took {fit.Iterations} passes to converge");
        var model = new PolynomialDistortion(3, 1000.0, fit.ACoeffs, fit.BCoeffs);
        double rms = DistortionFit.ComputeCorrectedRmse(points, All(n), model);
        // 2-D RMS of σ = 0.3 px/axis noise is ≈ 0.42 px.
        Assert.True(rms < 0.5, $"post-fit RMS over all points {rms:F3} px");
    }

    [Fact]
    public void RadialSigmaClipKeepsGoodPointsUnderNoise()
    {
        List<MatchedPoint> points = NoisyPoints(-7e-9, 0.3, 11);
        int n = points.Count;
        DistortionFit.CenteredRadialFitResult fit = DistortionFit.FitRadialCenteredSigmaClip(points, new DistortionFitConfig());
        int kept = fit.Mask.Count(m => m);
        Assert.True(kept >= 0.95 * n, $"sigma-clip kept only {kept}/{n} good points");
        double rms = DistortionFit.MaskedRms(DistortionFit.IntrinsicsResiduals(points, fit.Params), All(n));
        Assert.True(rms < 0.5, $"post-fit RMS over all points {rms:F3} px");
    }

    [Fact]
    public void FitRadialSynthetic()
    {
        const double trueK1 = -7e-9, trueK2 = 2e-15;
        var d = new RadialDistortion(trueK1, trueK2, 0.0);
        var points = new List<MatchedPoint>();
        for (int ix = -5; ix <= 5; ix++)
        {
            for (int iy = -5; iy <= 5; iy++)
            {
                double x = ix * 100.0, y = iy * 100.0;
                (double xo, double yo) = d.Distort(x, y);
                points.Add(new MatchedPoint(xo, yo, x, y));
            }
        }
        (double k1, double k2, double k3) = DistortionFit.FitRadialLs(points, All(points.Count));
        Assert.True(Math.Abs(k1 - trueK1) < 1e-12, $"k1: fitted={k1:E6}, true={trueK1:E6}");
        Assert.True(Math.Abs(k2 - trueK2) < 1e-18, $"k2: fitted={k2:E6}, true={trueK2:E6}");
        Assert.True(Math.Abs(k3) < 1e-18, $"k3: fitted={k3:E3}, expected ~0");
    }

    [Fact]
    public void FitRadialRecoversFocalScale()
    {
        const double trueGamma = 1.009;
        var points = new List<MatchedPoint>();
        for (int ix = -5; ix <= 5; ix++)
        {
            for (int iy = -5; iy <= 5; iy++)
            {
                double x = ix * 100.0, y = iy * 100.0;
                points.Add(new MatchedPoint(x * trueGamma, y * trueGamma, x, y));
            }
        }
        DistortionFit.CenteredRadialFitResult fit = DistortionFit.FitRadialCenteredSigmaClip(points, new DistortionFitConfig());
        Assert.True(Math.Abs(fit.Gamma - trueGamma) < 1e-6, $"gamma: fitted={fit.Gamma:F8}, true={trueGamma:F8}");
        (double xd, double yd) = fit.RescaledModel().Distort(500.0, 500.0);
        Assert.True(Math.Abs(xd - 500.0) < 1e-3 && Math.Abs(yd - 500.0) < 1e-3, $"rescaled model not ~identity: distort(500, 500) = ({xd}, {yd})");
    }

    [Fact]
    public void FitRadialScaleAndDistortionJointly()
    {
        const double trueGamma = 0.995, trueK1 = -7e-9;
        var d = new RadialDistortion(trueK1, 0.0, 0.0);
        var points = new List<MatchedPoint>();
        for (int ix = -7; ix <= 7; ix++)
        {
            for (int iy = -7; iy <= 7; iy++)
            {
                double x = ix * 100.0, y = iy * 100.0;
                (double xd, double yd) = d.Distort(x, y);
                points.Add(new MatchedPoint(xd * trueGamma, yd * trueGamma, x, y));
            }
        }
        DistortionFit.CenteredRadialFitResult fit = DistortionFit.FitRadialCenteredSigmaClip(points, new DistortionFitConfig());
        Assert.True(Math.Abs(fit.Gamma - trueGamma) < 1e-5, $"gamma: fitted={fit.Gamma:F8}, true={trueGamma:F8}");
        Assert.True(Math.Abs(fit.K1 - trueK1) < 1e-11, $"k1: fitted={fit.K1:E6}, true={trueK1:E6}");
    }

    [Fact]
    public void FitRadialMosaicCornerCenter()
    {
        const double trueGamma = 1.009;
        const double trueCx = -1100.0, trueCy = -1080.0;
        var d = new RadialDistortion(-5e-9, 1e-15, -1e-21, 1e-7, -2e-7);
        var points = new List<MatchedPoint>();
        uint k = 0;
        for (int ix = -31; ix <= 31; ix++)
        {
            for (int iy = -31; iy <= 31; iy++)
            {
                double x = (ix * 33.0) + (k % 17); // break grid symmetry
                double y = (iy * 33.0) + (k % 13);
                k++;
                (double dx, double dy) = d.Distort(x - trueCx, y - trueCy);
                points.Add(new MatchedPoint(trueCx + (trueGamma * dx), trueCy + (trueGamma * dy), x, y));
            }
        }
        DistortionFit.CenteredRadialFitResult fit = DistortionFit.FitRadialCenteredSigmaClip(points, new DistortionFitConfig());
        double rms = DistortionFit.MaskedRms(DistortionFit.IntrinsicsResiduals(points, fit.Params), fit.Mask);
        Assert.True(rms < 0.01, $"rms {rms:F4} px on noiseless synthetic data");
        Assert.True(Math.Abs(fit.Gamma - trueGamma) < 1e-4, $"gamma: fitted={fit.Gamma:F8}, true={trueGamma:F8}");
        Assert.True(Math.Abs(fit.Cx - trueCx) < 20.0 && Math.Abs(fit.Cy - trueCy) < 20.0, $"center: fitted=({fit.Cx:F1}, {fit.Cy:F1})");
    }
}
