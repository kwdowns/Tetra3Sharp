using System.Numerics;
using System.Text;
using System.Text.Json;
using Tetra3Sharp.Tests.Fixtures;
using Tetra3Sharp.Tests.Solver;
using Xunit;

namespace Tetra3Sharp.Tests.Distortions;

/// <summary>
/// Gate against <c>Oracle/calibrate.json</c> (tools/oracle/calibrate.py, tetra3rs 0.14.1):
/// <c>calibrate_camera</c> on synthetic distorted frames, single- and multi-image, both models, with
/// failed solves and a minority-parity image in the lists. The band-g8.0 database is the oracle file
/// or the twin generated here (<see cref="OracleDatabases"/>); each frame is solved from the golden's
/// centroids and must reproduce the recorded solve before it is calibrated.
/// </summary>
/// <remarks>
/// On the kind of OS the golden was made on (Windows), every case must match bit for bit except
/// <c>multi_radial_R</c>, which differs in the last bits through the hypotenuse (tetra3rs calls the C runtime's
/// <c>_hypot</c>, this library <see cref="double.Hypot"/>). On the other kind, the integer power
/// differs too (<see cref="FloatMath.PowInt"/>), so polynomial cases may also fall back. A
/// fall-back must agree to 1e-3 px over the image and 1e-6 px RMSE.
/// </remarks>
public sealed class CalibrateOracleTests
{
    [Fact]
    public void CalibrateCamera_MatchesOracle()
    {
        OraclePlatform.RequireGoldenPlatform();
        SolverDatabase db = OracleDatabases.T3db;
        using JsonDocument doc = OracleData.Load("calibrate.json");
        JsonElement root = doc.RootElement;
        uint w = root.GetProperty("image")[0].GetUInt32();
        uint h = root.GetProperty("image")[1].GetUInt32();
        JsonElement solveKw = root.GetProperty("solve_kwargs");

        var results = new Dictionary<string, SolveResult>();
        var cents = new Dictionary<string, Centroid[]>();
        foreach (JsonElement f in root.GetProperty("frames").EnumerateArray())
        {
            string name = f.GetProperty("name").GetString()!;
            Centroid[] c = SolveGolden.Centroids(f.GetProperty("centroids"), withCov: false);
            SolveResult r = db.SolveFromCentroids(c, SolveGolden.OracleConfig(solveKw, w, h));
            JsonElement want = f.GetProperty("solve");
            Assert.Equal(want.GetProperty("status").GetString(), SolveGolden.StatusName(r));
            if (r.IsSuccess)
            {
                Solution s = r.Solution!;
                Quaternion q = s.Quaternion;
                uint[] qBits = [BitConverter.SingleToUInt32Bits(q.W), BitConverter.SingleToUInt32Bits(q.X), BitConverter.SingleToUInt32Bits(q.Y), BitConverter.SingleToUInt32Bits(q.Z)];
                Assert.Equal(want.GetProperty("quaternion_wxyz").EnumerateArray().Select(e => OracleData.F32Bits(e.GetString()!)).ToArray(), qBits);
                Assert.Equal(want.GetProperty("parity_flip").GetBoolean(), s.ParityFlip);
                Assert.Equal(want.GetProperty("matched_centroids").EnumerateArray().Select(e => e.GetInt32()).ToArray(), s.MatchedCentroidIndices.ToArray());
                Assert.Equal(want.GetProperty("matched_catalog_ids").EnumerateArray().Select(e => e.GetInt64()).ToArray(), s.MatchedCatalogIds.ToArray());
            }
            results[name] = r;
            cents[name] = c;
        }

        bool sameRustTarget = root.GetProperty("provenance").GetProperty("os").GetString()!.StartsWith("Windows", StringComparison.Ordinal) == OperatingSystem.IsWindows();
        string[] hypotSensitive = ["multi_radial_R"];
        var report = new StringBuilder();
        int bitExact = 0, cases = 0;
        foreach (JsonElement cal in root.GetProperty("calibrations").EnumerateArray())
        {
            string name = cal.GetProperty("name").GetString()!;
            string[] frames = cal.GetProperty("frames").EnumerateArray().Select(e => e.GetString()!).ToArray();
            JsonElement kw = cal.GetProperty("kwargs");
            var config = new CalibrateConfig
            {
                Model = kw.GetProperty("model").GetString() == "radial" ? DistortionModelType.Radial : DistortionModelType.Polynomial(kw.GetProperty("order").GetUInt32()),
                MaxIterations = kw.GetProperty("max_iterations").GetUInt32(),
                SigmaClip = kw.GetProperty("sigma_clip").GetDouble(),
                ConvergenceThresholdPx = kw.GetProperty("convergence_threshold_px").GetDouble(),
            };
            List<SolveResult> srs = frames.Select(f => results[f]).ToList();
            List<Centroid[]> cs = frames.Select(f => cents[f]).ToList();
            cases++;

            if (cal.TryGetProperty("error", out JsonElement err))
            {
                var e = Assert.Throws<Tetra3Exception>(() => db.CalibrateCamera(srs, cs, w, h, config));
                Assert.Equal(err.GetString(), $"ValueError: {e.Detail}");
                bitExact++;
                report.AppendLine($"{name}: error matches");
                continue;
            }

            CalibrateResult got = db.CalibrateCamera(srs, cs, w, h, config);
            JsonElement want = cal.GetProperty("result");
            byte[] wantBytes = Convert.FromHexString(want.GetProperty("camera_model_hex").GetString()!);
            double wantBefore = OracleData.F64(want.GetProperty("rmse_before_px").GetString()!);
            double wantAfter = OracleData.F64(want.GetProperty("rmse_after_px").GetString()!);
            bool exact = wantBytes.AsSpan().SequenceEqual(got.CameraModel.ToBytes())
                && BitConverter.DoubleToInt64Bits(wantBefore) == BitConverter.DoubleToInt64Bits(got.RmseBeforePx)
                && BitConverter.DoubleToInt64Bits(wantAfter) == BitConverter.DoubleToInt64Bits(got.RmseAfterPx)
                && want.GetProperty("n_inliers").GetInt32() == got.NInliers
                && want.GetProperty("n_outliers").GetInt32() == got.NOutliers
                && want.GetProperty("iterations").GetUInt32() == got.Iterations;
            if (exact)
            {
                bitExact++;
                report.AppendLine($"{name}: bit-exact");
                continue;
            }

            Assert.False(sameRustTarget && !hypotSensitive.Contains(name), $"{name}: not bit-exact on the golden's OS kind");

            // Not bit-identical: the fitted model must agree where it matters — its pixel mapping.
            CameraModel wantCam = CameraModel.FromBytes(wantBytes);
            double worstPx = WorstPixelDifference(wantCam, got.CameraModel, w, h);
            report.AppendLine(FormattableString.Invariant(
                $"{name}: within tolerance: worst mapping diff {worstPx:E2} px, rmse after {wantAfter:R} vs {got.RmseAfterPx:R}, inliers {want.GetProperty("n_inliers").GetInt32()} vs {got.NInliers}, iterations {want.GetProperty("iterations").GetUInt32()} vs {got.Iterations}"));
            Assert.True(worstPx < 1e-3, $"{name}: fitted models differ by {worstPx} px");
            Assert.True(Math.Abs(wantAfter - got.RmseAfterPx) < 1e-6, $"{name}: rmse after {wantAfter} vs {got.RmseAfterPx}");
            Assert.True(Math.Abs(wantBefore - got.RmseBeforePx) < 1e-6, $"{name}: rmse before {wantBefore} vs {got.RmseBeforePx}");
            Assert.True(Math.Abs(want.GetProperty("n_inliers").GetInt32() - got.NInliers) <= 1, $"{name}: inliers");
        }
        report.Insert(0, $"calibrate_camera oracle: {bitExact}/{cases} bit-exact\n");
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "gate-calibrate.txt"), report.ToString());
        Assert.Equal(11, cases);
    }

    /// <summary>Largest distance between the two models' <c>tanplane_to_pixel</c> over a grid of the image.</summary>
    private static double WorstPixelDifference(CameraModel a, CameraModel b, uint w, uint h)
    {
        double worst = 0.0;
        for (int i = 0; i <= 8; i++)
        {
            for (int j = 0; j <= 8; j++)
            {
                double x = ((i / 8.0) - 0.5) * w;
                double y = ((j / 8.0) - 0.5) * h;
                (double xi, double eta) = a.PixelToTanplane(x, y);
                (double bx, double by) = b.TanplaneToPixel(xi, eta);
                worst = Math.Max(worst, Math.Sqrt(((bx - x) * (bx - x)) + ((by - y) * (by - y))));
            }
        }
        return worst;
    }
}
