using System.Numerics;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Solver;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>
/// tetra3's integration tests that need only the pinned Gaia file and synthetic centroids.
/// </summary>
/// <remarks>
/// Differences: the databases come from the C# generator (byte-identical to tetra3's); the
/// statistical tests draw attitudes and noise from the ported xorshift64* <see cref="Rng"/> instead
/// of <c>StdRng</c>/<c>rand_distr::Normal</c>, so they gate on the Rust thresholds, not on counts.
/// The tracking test is re-seeded on <see cref="Rng"/>(7) (Rust: <c>StdRng::seed_from_u64(7)</c>).
/// Not ported here: the calibration tests (in CalibrationIntegrationTests),
/// <c>test_save_and_load_database</c> (ported in step 5) and the ignored multiscale test.
/// </remarks>
[Trait("Category", "Slow")]
public sealed class IntegrationTests
{
    private static readonly float Orion83Ra = FloatMath.ToRadians(83.0f);
    private static readonly float OrionDecM1 = FloatMath.ToRadians(-1.0f);

    private static PlateSolver Solver(SolverDatabase db) => new((db));

    private static SolveConfig Wide(float fovRad, uint w, uint h)
    {
        SolveConfig c = SolveConfig.Create(fovRad, w, h);
        c.FovMaxErrorRad = FloatMath.ToRadians(5.0f); // generous tolerance
        c.MatchRadius = 0.01f;
        c.MatchThreshold = 1e-5;
        c.SolveTimeoutMs = 30_000;
        c.MatchMaxError = null;
        return c;
    }

    /// <summary>The inline Orion rotation of <c>test_generate_and_solve</c> (no pole fallback, no roll).</summary>
    private static Float3x3 OrionRotation(out Float3 boresight)
    {
        boresight = new Float3(MathF.Cos(OrionDecM1) * MathF.Cos(Orion83Ra), MathF.Cos(OrionDecM1) * MathF.Sin(Orion83Ra), MathF.Sin(OrionDecM1));
        Float3 camZ = boresight.Normalize();
        Float3 camX = new Float3(0.0f, 0.0f, 1.0f).Cross(camZ).Normalize();
        Float3 camY = camZ.Cross(camX);
        return Float3x3.FromRows(camX, camY, camZ);
    }

    /// <summary>
    /// <c>generate_centroids_with_noise</c>: project the catalog stars near the boresight
    /// (<c>query_indices_from_uvec(boresight, 1.2·half_fov)</c>) through <paramref name="rot"/> and keep
    /// those inside the square half-FOV, with mass <c>10 − mag</c>; <paramref name="sourceIds"/> gets each
    /// centroid's catalog id.
    /// </summary>
    internal static List<Centroid> GenerateCentroids(
        SolverDatabase db,
        in Float3x3 rot,
        Float3 boresight,
        float halfFov,
        float pixelScale,
        float noiseSigmaPx = 0.0f,
        Rng? rng = null,
        List<long>? sourceIds = null)
    {
        var nearby = new StarIndexBuffer();
        db.StarCatalog.QueryIndicesFromUvec(boresight, halfFov * 1.2f, nearby);
        var centroids = new List<Centroid>();
        foreach (int idx in nearby.AsSpan())
        {
            Float3 camV = rot * db.StarVectors[idx];
            if (camV.Z > 0.01f)
            {
                float cx = camV.X / camV.Z;
                float cy = camV.Y / camV.Z;
                if (MathF.Abs(cx) < halfFov && MathF.Abs(cy) < halfFov)
                {
                    float nx = noiseSigmaPx > 0.0f ? noiseSigmaPx * rng!.Gauss() : 0.0f;
                    float ny = noiseSigmaPx > 0.0f ? noiseSigmaPx * rng!.Gauss() : 0.0f;
                    centroids.Add(new Centroid((cx / pixelScale) + nx, (cy / pixelScale) + ny, 10.0f - db.StarCatalog.GetStar(idx).Mag));
                    sourceIds?.Add(db.StarCatalogIds[idx]);
                }
            }
        }
        return centroids;
    }

    /// <summary>Numerically stable angular separation: <c>atan2(|a × b|, a·b)</c>.</summary>
    internal static float AngularSeparation(in Float3 a, in Float3 b) => MathF.Atan2(a.Cross(b).Norm(), a.Dot(b));

    /// <summary>The boresight (camera +Z) in ICRS: the last row of the ICRS→camera matrix.</summary>
    internal static Float3 Boresight(in Quaternion q)
    {
        Float3x3 r = QuaternionMath.ToRotationMatrix(q);
        return new Float3(r.M20, r.M21, r.M22);
    }

    [Fact]
    public void GenerateAndSolve()
    {
        SolverDatabase db = GeneratedDatabases.Small20;
        Assert.True(db.Props.NumPatterns > 0, "Should have generated patterns");

        Float3x3 rot = OrionRotation(out Float3 boresight);
        Quaternion trueQuat = QuaternionMath.FromRotationMatrix(rot);
        float fovRad = FloatMath.ToRadians(15.0f);
        float pixelScale = 1.0f / ((1024u / 2.0f) / MathF.Tan(fovRad / 2.0f));
        List<Centroid> centroids = GenerateCentroids(db, rot, boresight, fovRad / 2.0f, pixelScale);
        Assert.True(centroids.Count >= 4, $"Need at least 4 centroids for solving, got {centroids.Count}");

        SolveResult r = Solver(db).SolveFromCentroids(centroids.ToArray(), Wide(fovRad, 1024, 1024));
        Assert.True(r.IsSuccess, $"Solver should find a match: {r}");
        Solution s = r.Solution!;

        // Attitude covariance: finite, symmetric, positive diagonal; the boresight σ sits between
        // rmse/(10·√n) and rmse.
        for (int i = 0; i < 3; i++)
        {
            double cii = s.AttitudeCovariance(i, i);
            Assert.True(double.IsFinite(cii) && cii > 0.0, $"cov diag {i}: {cii}");
            for (int j = 0; j < 3; j++)
            {
                double tol = 1e-12 * Math.Max(Math.Abs(cii), Math.Abs(s.AttitudeCovariance(j, j)));
                Assert.True(Math.Abs(s.AttitudeCovariance(i, j) - s.AttitudeCovariance(j, i)) <= tol);
            }
        }
        double pointing = double.Hypot(s.AttitudeSigmaRad(1), s.AttitudeSigmaRad(2));
        double rmse = s.RmseRad;
        double n = s.NumMatches;
        Assert.True(pointing < rmse, $"pointing σ {pointing:E3} vs rmse {rmse:E3}");
        Assert.True(pointing > rmse / (10.0 * Math.Sqrt(n)), $"pointing σ {pointing:E3} implausibly small");

        float err = AngularSeparation(Boresight(s.Quaternion), Boresight(trueQuat));
        Assert.True(err < FloatMath.ToRadians(0.5f), $"Boresight error {FloatMath.ToDegrees(err):F3}° exceeds 0.5°");
    }

    [Fact]
    public void MatchedIndicesSurviveDroppedCentroid()
    {
        SolverDatabase db = GeneratedDatabases.Small20;
        Float3x3 rot = OrionRotation(out Float3 boresight);
        float fovRad = FloatMath.ToRadians(15.0f);
        float pixelScale = 1.0f / ((1024u / 2.0f) / MathF.Tan(fovRad / 2.0f));
        var sourceIds = new List<long>();
        List<Centroid> centroids = GenerateCentroids(db, rot, boresight, fovRad / 2.0f, pixelScale, sourceIds: sourceIds);
        Assert.True(centroids.Count >= 5, $"need >= 5 centroids, got {centroids.Count}");

        // A NaN centroid among the bright ones shifts every later centroid in the working frame.
        const int insertAt = 2;
        centroids.Insert(insertAt, new Centroid(float.NaN, 12.0f, 100.0f));
        sourceIds.Insert(insertAt, long.MinValue); // sentinel: must never be matched

        SolveResult r = Solver(db).SolveFromCentroids(centroids.ToArray(), Wide(fovRad, 1024, 1024));
        Assert.True(r.IsSuccess, "solve should succeed despite the dropped NaN centroid");
        Solution s = r.Solution!;
        Assert.Equal(s.MatchedCentroidIndices.Length, s.MatchedCatalogIds.Length);
        Assert.False(s.MatchedCentroidIndices.IsEmpty, "expected matches");
        for (int k = 0; k < s.MatchedCentroidIndices.Length; k++)
        {
            int ci = s.MatchedCentroidIndices[k];
            Assert.True(ci < centroids.Count, $"index {ci} out of caller range");
            Assert.True(float.IsFinite(centroids[ci].X) && float.IsFinite(centroids[ci].Y), $"matched index {ci} points at the dropped centroid");
            Assert.Equal(sourceIds[ci], s.MatchedCatalogIds[k]);
        }
    }

    [Fact]
    public void NanMassTreatedAsUnknown()
    {
        SolverDatabase db = GeneratedDatabases.Small20;
        Float3x3 rot = OrionRotation(out Float3 boresight);
        float fovRad = FloatMath.ToRadians(15.0f);
        float pixelScale = 1.0f / ((1024u / 2.0f) / MathF.Tan(fovRad / 2.0f));
        List<Centroid> centroids = GenerateCentroids(db, rot, boresight, fovRad / 2.0f, pixelScale);
        Centroid[] withNone = new Centroid[centroids.Count];
        Centroid[] withNan = new Centroid[centroids.Count];
        for (int i = 0; i < centroids.Count; i++)
        {
            Centroid c = centroids[i];
            withNone[i] = new Centroid(c.X, c.Y, i % 3 == 0 ? null : c.Mass, c.Cov);
            withNan[i] = new Centroid(c.X, c.Y, i % 3 == 0 ? float.NaN : c.Mass, c.Cov);
        }
        SolveConfig config = SolveConfig.Create(fovRad, 1024, 1024);
        config.FovMaxErrorRad = FloatMath.ToRadians(5.0f);
        config.SolveTimeoutMs = 30_000;

        SolveResult ra = Solver(db).SolveFromCentroids(withNone, config);
        SolveResult rb = Solver(db).SolveFromCentroids(withNan, config);
        Assert.True(ra.IsSuccess, "solve with None masses");
        Assert.True(rb.IsSuccess, "solve with NaN masses");
        Solution a = ra.Solution!, b = rb.Solution!;
        Assert.Equal(a.MatchedCentroidIndices.ToArray(), b.MatchedCentroidIndices.ToArray());
        Assert.Equal(a.MatchedCatalogIds.ToArray(), b.MatchedCatalogIds.ToArray());
        Matrix3F qa = a.RotationMatrixIcrsToCamera, qb = b.RotationMatrixIcrsToCamera;
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++) Assert.True(MathF.Abs(qa[i, j] - qb[i, j]) < 1e-6f);
        }
    }

    [Fact]
    public void ParityFlippedSolve()
    {
        SolverDatabase db = GeneratedDatabases.Small20;
        float ra = FloatMath.ToRadians(83.0f), dec = FloatMath.ToRadians(-1.0f), roll = FloatMath.ToRadians(40.0f);
        Float3x3 rot = SyntheticSky.RotationFromRaDecRoll(ra, dec, roll);
        var boresight = new Float3(MathF.Cos(dec) * MathF.Cos(ra), MathF.Cos(dec) * MathF.Sin(ra), MathF.Sin(dec));
        float fovRad = FloatMath.ToRadians(15.0f);
        float pixelScale = 1.0f / ((1024u / 2.0f) / MathF.Tan(fovRad / 2.0f));

        // A proper field with the x-axis mirrored (a FITS image with det(CD) < 0).
        List<Centroid> proper = GenerateCentroids(db, rot, boresight, fovRad / 2.0f, pixelScale);
        Assert.True(proper.Count >= 4, "need ≥4 centroids");
        Centroid[] centroids = new Centroid[proper.Count];
        for (int i = 0; i < proper.Count; i++) centroids[i] = new Centroid(-proper[i].X, proper[i].Y, proper[i].Mass, proper[i].Cov);

        SolveResult r = Solver(db).SolveFromCentroids(centroids, Wide(fovRad, 1024, 1024));
        Assert.True(r.IsSuccess, "mirrored field should solve");
        Solution s = r.Solution!;
        Assert.True(s.ParityFlip, "mirrored field must be detected as parity-flipped");

        // qicrs2cam must be the rotation of the original (pre-mirror) camera frame.
        Float3x3 rel = QuaternionMath.ToRotationMatrix(s.Quaternion) * rot.Transpose();
        float trace = rel.M00 + rel.M11 + rel.M22;
        double attitudeErr = Math.Acos(Math.Clamp((trace - 1.0f) / 2.0f, -1.0f, 1.0f));
        Assert.True(attitudeErr < FloatMath.ToRadians(120.0 / 3600.0), $"attitude error {FloatMath.ToDegrees(attitudeErr) * 3600.0:F1}\" exceeds 120\"");
        Assert.True(FloatMath.ToDegrees(s.RmseRad) * 3600.0f < 60.0f, $"rmse {FloatMath.ToDegrees(s.RmseRad) * 3600.0f:F1}\" exceeds 60\"");

        // pixel_to_world takes observed (mirrored) pixels; every matched star round-trips.
        for (int k = 0; k < s.MatchedCentroidIndices.Length; k++)
        {
            long catId = s.MatchedCatalogIds[k];
            int starIdx = Array.IndexOf(db.StarCatalogIds, catId);
            Assert.True(starIdx >= 0, "matched catalog id present");
            Centroid c = centroids[s.MatchedCentroidIndices[k]];
            (double raDeg, double decDeg) = s.PixelToWorld(c.X, c.Y);
            float raR = (float)FloatMath.ToRadians(raDeg), decR = (float)FloatMath.ToRadians(decDeg);
            var pred = new Float3(MathF.Cos(decR) * MathF.Cos(raR), MathF.Cos(decR) * MathF.Sin(raR), MathF.Sin(decR));
            float sep = AngularSeparation(pred, db.StarVectors[starIdx]);
            Assert.True(FloatMath.ToDegrees(sep) * 3600.0f < 60.0f, $"pixel_to_world off by {FloatMath.ToDegrees(sep) * 3600.0f:F1}\" for {catId}");
        }
    }

    [Fact]
    public void PatternBudgetReportsTimeout()
    {
        SolverDatabase db = GeneratedDatabases.Small20;
        var rng = new Rng(42);
        const uint w = 1024;
        Centroid[] centroids = new Centroid[16];
        for (int i = 0; i < 16; i++)
        {
            float x = (rng.Unit() - 0.5f) * w;
            float y = (rng.Unit() - 0.5f) * w;
            centroids[i] = new Centroid(x, y);
        }

        SolveConfig Base()
        {
            SolveConfig c = SolveConfig.Create(FloatMath.ToRadians(15.0f), w, w);
            c.SolveTimeoutMs = 60_000; // generous wall clock so the pattern budget is what trips
            c.FovMaxErrorRad = FloatMath.ToRadians(2.0f);
            return c;
        }

        PlateSolver solver = Solver(db);
        SolveConfig budgeted = Base();
        budgeted.MaxPatternsChecked = 3;
        SolveResult r = solver.SolveFromCentroids(centroids, budgeted);
        Assert.False(r.IsSuccess, "random centroids must not solve");
        Assert.Equal(SolveStatus.Timeout, r.Status);
        Assert.True(r.SolveTimeMs < 1000.0f, $"3-pattern budget should end the search almost immediately, took {r.SolveTimeMs} ms");
        Assert.Equal(3UL, solver.LastPatternsChecked);

        SolveConfig unbounded = Base();
        unbounded.MaxPatternsChecked = null;
        r = solver.SolveFromCentroids(centroids, unbounded);
        Assert.False(r.IsSuccess, "random centroids must not solve");
        Assert.Equal(SolveStatus.NoMatch, r.Status);

        SolveConfig zero = Base();
        zero.MaxPatternsChecked = 0;
        r = solver.SolveFromCentroids(centroids, zero);
        Assert.Equal(SolveStatus.InvalidConfig, r.Status);
    }

    [Fact]
    public void Statistical1000RandomOrientations()
    {
        (int correct, int wrong, int attempted, string report) = RunStatistical(GeneratedDatabases.Stat12, seed: 42, noiseArcsec: 0.0f);
        Assert.True((double)correct / attempted > 0.95, $"Correct solve rate below 95%: {report}");
        Assert.True((double)wrong / attempted < 0.01, $"Wrong identification rate over 1%: {report}");
    }

    [Fact]
    public void Statistical1000NoisyCentroids()
    {
        (int correct, int wrong, int attempted, string report) = RunStatistical(GeneratedDatabases.Noisy12, seed: 123, noiseArcsec: 4.0f);
        Assert.True((double)correct / attempted > 0.90, $"Correct solve rate below 90% with 4\" noise: {report}");
        Assert.True((double)wrong / attempted < 0.02, $"Wrong identification rate over 2% with 4\" noise: {report}");
    }

    [Fact]
    public void TrackingWithAttitudeHint()
    {
        SolverDatabase db = GeneratedDatabases.Small20;
        float fovRad = FloatMath.ToRadians(15.0f);
        float halfFov = fovRad / 2.0f;
        const uint imageWidth = 1024, imageHeight = 1024;
        float pixelScale = fovRad / (float)imageWidth;
        PlateSolver solver = Solver(db);
        var rng = new Rng(7);

        const int nTrials = 20;
        int nLisOk = 0, nTrackOk = 0, nTrackAgrees = 0;
        var log = new System.Text.StringBuilder();
        const float perturbArcmin = 30.0f; // hint within 0.5° of truth
        float perturbRad = perturbArcmin / 60.0f * MathF.PI / 180.0f;

        for (int trial = 0; trial < nTrials; trial++)
        {
            float ra = rng.Unit() * 2.0f * MathF.PI;
            float dec = MathF.Asin((rng.Unit() * 2.0f) - 1.0f);
            float roll = rng.Unit() * 2.0f * MathF.PI;
            Float3x3 rot = SyntheticSky.RotationFromRaDecRoll(ra, dec, roll);
            var boresight = new Float3(MathF.Cos(dec) * MathF.Cos(ra), MathF.Cos(dec) * MathF.Sin(ra), MathF.Sin(dec));
            Centroid[] centroids = [.. GenerateCentroids(db, rot, boresight, halfFov, pixelScale)];
            if (centroids.Length < 4) continue;

            // ── Step 1: LIS solve (no hint) ──
            SolveConfig lisConfig = SolveConfig.Create(fovRad, imageWidth, imageHeight);
            lisConfig.FovMaxErrorRad = FloatMath.ToRadians(2.0f);
            lisConfig.SolveTimeoutMs = 10_000;
            SolveResult lis = solver.SolveFromCentroids(centroids, lisConfig);
            if (!lis.IsSuccess) continue;
            nLisOk++;
            Quaternion lisQuat = lis.Solution!.Quaternion;
            CameraModel lisCamera = lis.Solution.CameraModel;

            // ── Step 2: perturb the attitude by perturb_rad around a random axis ──
            float axisX = rng.Unit() - 0.5f;
            float axisY = rng.Unit() - 0.5f;
            float axisZ = rng.Unit() - 0.5f;
            Float3 axis = new Float3(axisX, axisY, axisZ).Normalize();
            float half = perturbRad / 2.0f;
            float sh = MathF.Sin(half);
            Quaternion perturbation = QuaternionMath.Create(MathF.Cos(half), sh * axis.X, sh * axis.Y, sh * axis.Z);
            Quaternion hinted = perturbation * lisQuat;

            // ── Step 3: re-solve with the perturbed attitude as a strict hint, on the LIS camera model ──
            SolveConfig trackConfig = SolveConfig.WithCameraModel(lisCamera);
            trackConfig.AttitudeHint = hinted;
            trackConfig.HintUncertaintyRad = FloatMath.ToRadians(1.0f);
            trackConfig.StrictHint = true;
            trackConfig.SolveTimeoutMs = 2_000;
            SolveResult track = solver.SolveFromCentroids(centroids, trackConfig);
            if (track.IsSuccess)
            {
                nTrackOk++;
                float agreement = AngularSeparation(Boresight(lisQuat), Boresight(track.Solution!.Quaternion));
                if (agreement < FloatMath.ToRadians(1.0f / 3600.0f)) nTrackAgrees++;
                else log.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"  Trial {trial}: tracked but disagrees with LIS by {FloatMath.ToDegrees(agreement) * 3600.0f:F2}\"");
            }
            else
            {
                log.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"  Trial {trial}: tracking FAILED (status={track.Status})");
            }
        }

        string report = $"LIS {nLisOk}/{nTrials}, tracking {nTrackOk}/{nLisOk}, agrees {nTrackAgrees}/{nTrackOk}\n{log}";
        TestContext.Current.TestOutputHelper?.WriteLine(report);
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "tracking-hint.txt"), report);
        Assert.True(nLisOk >= 15, $"LIS only solved {nLisOk}/{nTrials}: {report}");
        Assert.True((double)nTrackOk / nLisOk > 0.90, $"Tracking only succeeded for {nTrackOk}/{nLisOk}: {report}");
        Assert.True((double)nTrackAgrees / Math.Max(nTrackOk, 1) > 0.95, $"Tracking disagreed with LIS in {nTrackOk - nTrackAgrees}/{nTrackOk}: {report}");
    }

    /// <summary>
    /// The trial loop of the two statistical tests: 1000 uniform attitudes (ra = u·2π, dec =
    /// asin(2u − 1), roll = u·2π) at 10° FOV on 1024², solved lost-in-space; a solve within 3′ is
    /// correct, beyond 1° wrong.
    /// </summary>
    private static (int Correct, int Wrong, int Attempted, string Report) RunStatistical(SolverDatabase db, ulong seed, float noiseArcsec)
    {
        float fovRad = FloatMath.ToRadians(10.0f);
        float halfFov = fovRad / 2.0f;
        const uint w = 1024;
        float pixelScale = 1.0f / ((w / 2.0f) / MathF.Tan(fovRad / 2.0f));
        float noisePx = FloatMath.ToRadians(noiseArcsec / 3600.0f) / pixelScale;
        SolveConfig config = SolveConfig.Create(fovRad, w, w);
        config.FovMaxErrorRad = FloatMath.ToRadians(2.0f);
        config.MatchRadius = 0.01f;
        config.MatchThreshold = 1e-5;
        config.SolveTimeoutMs = 10_000;
        PlateSolver solver = Solver(db);

        var rng = new Rng(seed);
        int correct = 0, imprecise = 0, wrong = 0, tooFew = 0, noMatch = 0, timeout = 0;
        for (int trial = 0; trial < 1000; trial++)
        {
            float ra = rng.Unit() * 2.0f * MathF.PI;
            float dec = MathF.Asin((rng.Unit() * 2.0f) - 1.0f);
            float roll = rng.Unit() * 2.0f * MathF.PI;
            Float3x3 rot = SyntheticSky.RotationFromRaDecRoll(ra, dec, roll);
            var boresight = new Float3(MathF.Cos(dec) * MathF.Cos(ra), MathF.Cos(dec) * MathF.Sin(ra), MathF.Sin(dec));
            List<Centroid> centroids = GenerateCentroids(db, rot, boresight, halfFov, pixelScale, noisePx, rng);
            if (centroids.Count < 4)
            {
                tooFew++;
                continue;
            }
            SolveResult r = solver.SolveFromCentroids(centroids.ToArray(), config);
            if (r.IsSuccess)
            {
                float err = AngularSeparation(Boresight(r.Solution!.Quaternion), Boresight(QuaternionMath.FromRotationMatrix(rot)));
                float errArcsec = FloatMath.ToDegrees(err) * 3600.0f;
                if (errArcsec < 180.0f) correct++;
                else if (errArcsec < 3600.0f) imprecise++;
                else wrong++;
            }
            else
            {
                switch (r.Status)
                {
                    case SolveStatus.NoMatch: noMatch++; break;
                    case SolveStatus.Timeout: timeout++; break;
                    case SolveStatus.TooFew: tooFew++; break;
                    default: throw new InvalidOperationException("statistical trials use a valid config; got InvalidConfig");
                }
            }
        }
        int attempted = 1000 - tooFew;
        string report = $"correct {correct}, imprecise {imprecise}, wrong {wrong}, no match {noMatch}, timeout {timeout}, too few {tooFew} (attempted {attempted})";
        TestContext.Current.TestOutputHelper?.WriteLine(report);
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, $"statistical-{seed}.txt"), report);
        return (correct, wrong, attempted, report);
    }
}
