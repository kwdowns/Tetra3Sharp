// Ported to C# from tetra3 0.14.0 (tests/integration_test.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>
/// tetra3's calibration integration tests (<c>test_calibrate_tolerates_nan_centroid</c>,
/// <c>test_calibration_corrects_aberration_per_image</c>), on the C#-generated 20° database.
/// </summary>
[Trait("Category", "Slow")]
public sealed class CalibrationIntegrationTests
{
    private static SolveConfig Config(float fovRad, uint w, uint h, float fovMaxErrorDeg, Vector3D? velocity = null)
    {
        SolveConfig c = SolveConfig.Create(fovRad, w, h);
        c.FovMaxErrorRad = RustMath.ToRadians(fovMaxErrorDeg);
        c.SolveTimeoutMs = 30_000;
        c.ObserverVelocityKmS = velocity;
        return c;
    }

    private static Centroid[] OrionSyntheticCentroids(SolverDatabase db, float fovRad, uint imageWidth)
    {
        float ra = RustMath.ToRadians(83.0f);
        float dec = RustMath.ToRadians(-1.0f);
        var boresight = new Vec3f(MathF.Cos(dec) * MathF.Cos(ra), MathF.Cos(dec) * MathF.Sin(ra), MathF.Sin(dec));
        Vec3f camZ = boresight.Normalize();
        Vec3f camX = new Vec3f(0.0f, 0.0f, 1.0f).Cross(camZ).Normalize();
        Vec3f camY = camZ.Cross(camX);
        Mat3f rot = Mat3f.FromRows(camX, camY, camZ);
        float pixelScale = 1.0f / ((imageWidth / 2.0f) / MathF.Tan(fovRad / 2.0f));
        return IntegrationTests.GenerateCentroids(db, rot, boresight, fovRad / 2.0f, pixelScale).ToArray();
    }

    /// <summary>C# only: results that share one reused <see cref="Solution"/> are rejected, not silently fitted.</summary>
    [Fact]
    public void MultiImageRejectsAliasedSolutions()
    {
        SolverDatabase db = DatabaseTests.TinyDb();
        var shared = new Solution();
        var a = new SolveResult(shared, SolveStatus.MatchFound, 1f);
        Tetra3Exception e = Assert.Throws<Tetra3Exception>(() => db.CalibrateCamera([a, a], [[], []], 100, 100));
        Assert.Equal(Tetra3ErrorKind.InvalidInput, e.Kind);
        Assert.Contains("share one Solution", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CalibrateToleratesNanCentroid()
    {
        SolverDatabase db = GeneratedDatabases.Small20;
        float fovRad = RustMath.ToRadians(15.0f);
        const uint w = 1024, h = 1024;
        Centroid[] centroids = OrionSyntheticCentroids(db, fovRad, w);
        SolveResult sr = db.SolveFromCentroids(centroids, Config(fovRad, w, h, 5.0f));
        Assert.True(sr.IsSuccess, "solve should succeed");
        Assert.True(sr.Solution!.MatchedCentroidIndices.Length >= 6);

        var cal = new CalibrateConfig { Model = DistortionModelType.Polynomial(2) };
        CalibrateResult clean = db.CalibrateCamera(sr, centroids, w, h, cal);

        Centroid[] poisoned = (Centroid[])centroids.Clone();
        int i0 = sr.Solution.MatchedCentroidIndices[0];
        poisoned[i0] = new Centroid(float.NaN, poisoned[i0].Y, poisoned[i0].Mass, poisoned[i0].Cov);
        CalibrateResult dirty = db.CalibrateCamera(sr, poisoned, w, h, cal);

        dirty.CameraModel.Validate();
        Assert.True(double.IsFinite(dirty.RmseAfterPx));
        Assert.True(dirty.NInliers > 0);
        // Exactly the poisoned match is lost; the fit itself is unchanged.
        Assert.True(dirty.NInliers + 1 >= clean.NInliers, $"{dirty.NInliers} vs {clean.NInliers}");
        Assert.True(Math.Abs(dirty.RmseAfterPx - clean.RmseAfterPx) < 0.05, $"rmse {dirty.RmseAfterPx} vs {clean.RmseAfterPx}");
        Assert.True(Math.Abs(dirty.CameraModel.FocalLengthPx - clean.CameraModel.FocalLengthPx) < 1e-6);
    }

    [Fact]
    public void CalibrationCorrectsAberrationPerImage()
    {
        SolverDatabase db = GeneratedDatabases.Small20;
        float fovRad = RustMath.ToRadians(15.0f);
        const uint w = 2048, h = 2048;
        float halfFov = fovRad / 2.0f;
        float pixelScale = 1.0f / ((w / 2.0f) / MathF.Tan(halfFov));
        var velocity = new Vector3D(0.0, 30.0, 0.0);
        const double cKmS = 299_792.458;
        double[] beta = [velocity.X / cKmS, velocity.Y / cKmS, velocity.Z / cKmS];

        (float Ra, float Dec, float Roll)[] pointings = [(0.0f, RustMath.ToRadians(5.0f), 0.3f), (0.2f, RustMath.ToRadians(-8.0f), 1.1f)];
        var with = new List<SolveResult>();
        var without = new List<SolveResult>();
        var sets = new List<Centroid[]>();
        foreach ((float ra, float dec, float roll) in pointings)
        {
            Mat3f rot = SyntheticSky.RotationFromRaDecRoll(ra, dec, roll);
            var centroids = new List<Centroid>();
            for (int i = 0; i < db.StarVectors.Length; i++)
            {
                Vec3f sv = db.StarVectors[i];
                double ax = sv.X + beta[0], ay = sv.Y + beta[1], az = sv.Z + beta[2];
                double n = Math.Sqrt((ax * ax) + (ay * ay) + (az * az));
                Vec3f v = rot * new Vec3f((float)(ax / n), (float)(ay / n), (float)(az / n));
                if (v.Z > 0.01f)
                {
                    float cx = v.X / v.Z, cy = v.Y / v.Z;
                    if (MathF.Abs(cx) < halfFov && MathF.Abs(cy) < halfFov)
                    {
                        centroids.Add(new Centroid(cx / pixelScale, cy / pixelScale, 10.0f - db.StarCatalog.GetStar(i).Mag));
                    }
                }
            }
            Centroid[] cents = centroids.ToArray();
            SolveConfig config = Config(fovRad, w, h, 2.0f, velocity);
            SolveResult a = db.SolveFromCentroids(cents, config);
            Assert.True(a.IsSuccess, "aberrated field should solve");
            Assert.Equal(velocity, a.Solution!.ObserverVelocityKmS);
            // The same solve again (fresh solver, deterministic), with the velocity stripped.
            SolveResult b = db.SolveFromCentroids(cents, config);
            b.Solution!.ObserverVelocityKmS = null;
            with.Add(a);
            without.Add(b);
            sets.Add(cents);
        }

        var cal = new CalibrateConfig { Model = DistortionModelType.Polynomial(3) };
        foreach (int nImages in new[] { 1, 2 })
        {
            CalibrateResult corrected = db.CalibrateCamera(with.Take(nImages).ToList(), sets.Take(nImages).ToList(), w, h, cal);
            CalibrateResult uncorrected = db.CalibrateCamera(without.Take(nImages).ToList(), sets.Take(nImages).ToList(), w, h, cal);
            double ModelBias(CameraModel cam)
            {
                double f = cam.FocalLengthPx;
                double hw = w / 2.0, hh = h / 2.0;
                double worst = 0.0;
                foreach ((double x, double y) in new[] { (0.0, 0.0), (hw, hh), (-hw, hh), (hw, -hh), (-hw, -hh) })
                {
                    (double px, double py) = cam.TanplaneToPixel(x / f, y / f);
                    worst = RustMath.Max(worst, Math.Sqrt(((px - x) * (px - x)) + ((py - y) * (py - y))));
                }
                return worst;
            }
            double biasWith = ModelBias(corrected.CameraModel);
            double biasWithout = ModelBias(uncorrected.CameraModel);
            Assert.True(biasWith < 0.03, $"corrected model bias {biasWith} px");
            double minBias = nImages == 1 ? 0.3 : 0.02;
            Assert.True(biasWithout > minBias && biasWithout > 20.0 * biasWith, $"stripping the velocity should bias the model: {biasWithout} px vs {biasWith} px");
        }
    }
}
