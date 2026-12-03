using System.Text.Json;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>
/// The public, tetra3-shaped surface: open by <see cref="PlateSolveDatabase.LoadT3db"/> and
/// <see cref="PlateSolveDatabase.OpenSldb"/>, solve <see cref="ImageCentroid"/>s and read the
/// binding-style RA/Dec/roll; the wall-clock timeout; tracking (strict, and the fall-back).
/// </summary>
[Trait("Category", "Slow")]
public sealed class PublicApiTests
{
    private static (ImageCentroid[] Centroids, SolveConfig Config, JsonElement Golden, JsonDocument Doc) Frame(string name, string arm = "A")
    {
        JsonDocument doc = OracleData.Load("solve_fresh30.json");
        JsonElement frame = doc.RootElement.GetProperty("frames").EnumerateArray().First(f => f.GetProperty("name").GetString() == name);
        var list = new List<ImageCentroid>();
        foreach (JsonElement r in frame.GetProperty("centroids").EnumerateArray())
        {
            float x = OracleData.F32(r[0].GetString()!), y = OracleData.F32(r[1].GetString()!), b = OracleData.F32(r[2].GetString()!);
            list.Add(new ImageCentroid(x, y, b, OracleData.F32(r[3].GetString()!), OracleData.F32(r[4].GetString()!), OracleData.F32(r[5].GetString()!)));
        }
        SolveConfig config = SolveGolden.OracleConfig(doc.RootElement.GetProperty("solve_kwargs"), frame.GetProperty("width").GetUInt32(), frame.GetProperty("height").GetUInt32());
        return ([.. list], config, frame.GetProperty("arms").GetProperty(arm), doc);
    }

    public static TheoryData<string> Opens => new() { "LoadT3db", "OpenSldb" };

    [Theory]
    [MemberData(nameof(Opens))]
    public void PublicOpenAndSolve_MatchesTheOracle(string open)
    {
        using PlateSolveDatabase db = open == "LoadT3db"
            ? PlateSolveDatabase.FromSolverDatabase(OracleDatabases.T3db)
            : PlateSolveDatabase.OpenSldb(OracleDatabases.SldbPath);
        (ImageCentroid[] centroids, SolveConfig config, JsonElement golden, JsonDocument doc) = Frame("f08_sky");
        using (doc)
        {
            Assert.Equal(doc.RootElement.GetProperty("db_num_stars").GetInt32(), db.NumStars);
            Assert.Equal(doc.RootElement.GetProperty("db_num_patterns").GetUInt32(), db.NumPatterns);
            SolveResult r = db.CreateSolver().SolveFromCentroids(centroids, config);
            Assert.True(r.IsSuccess, r.ToString());
            Solution s = r.Solution!;
            Assert.Equal(golden.GetProperty("ra_deg").GetDouble(), s.RaDeg, 1e-9);
            Assert.Equal(golden.GetProperty("dec_deg").GetDouble(), s.DecDeg, 1e-9);
            Assert.Equal(golden.GetProperty("roll_deg").GetDouble(), s.RollDeg, 1e-9);
            Assert.Equal(golden.GetProperty("fov_deg").GetDouble(), s.FovDeg, 1e-9);
            Assert.Equal(golden.GetProperty("parity_flip").GetBoolean(), s.ParityFlip);
            Assert.Equal(golden.GetProperty("num_matches").GetUInt32(), s.NumMatches);
            long[] ids = [.. golden.GetProperty("matched_catalog_ids").EnumerateArray().Select(e => e.GetInt64())];
            Assert.Equal(ids, s.MatchedCatalogIds.ToArray());
            int[] idx = [.. golden.GetProperty("matched_centroids").EnumerateArray().Select(e => e.GetInt32())];
            Assert.Equal(idx, s.MatchedCentroidIndices.ToArray());
            float[] q = [.. golden.GetProperty("quaternion_wxyz").EnumerateArray().Select(e => (float)e.GetDouble())];
            Assert.Equal(new QuaternionF(q[0], q[1], q[2], q[3]), s.Quaternion);
            // pixel_to_world / world_to_pixel round-trip on a matched centroid.
            ImageCentroid c = centroids[s.MatchedCentroidIndices[0]];
            (double ra, double dec) = s.PixelToWorld(c.X, c.Y);
            Assert.True(s.WorldToPixel(ra, dec, out double x, out double y));
            Assert.Equal(c.X, x, 1e-6);
            Assert.Equal(c.Y, y, 1e-6);
        }
    }

    [Fact]
    public void WallClockTimeout_StopsAtAClockSample()
    {
        (ImageCentroid[] centroids, SolveConfig config, _, JsonDocument doc) = Frame("g06_dots60");
        using (doc)
        {
            PlateSolver solver = PlateSolveDatabase.FromSolverDatabase(OracleDatabases.Sldb).CreateSolver();
            config.SolveTimeoutMs = 1;
            config.MaxPatternsChecked = null;
            SolveResult r = solver.SolveFromCentroids(centroids, config);
            Assert.False(r.IsSuccess);
            Assert.Equal(SolveStatus.Timeout, r.Status);
            // The clock is read every 256 combinations, before the increment.
            Assert.Equal(0UL, solver.LastPatternsChecked % 256);
            Assert.True(solver.LastPatternsChecked < 10_626, $"{solver.LastPatternsChecked} patterns: the search was exhausted, not timed out");
            Assert.True(r.SolveTimeMs > 1.0f);
        }
    }

    [Fact]
    public void AttitudeHint_TracksStrictlyAndFallsBack()
    {
        (ImageCentroid[] centroids, SolveConfig config, JsonElement golden, JsonDocument doc) = Frame("f01_sky");
        using (doc)
        {
            PlateSolver solver = PlateSolveDatabase.FromSolverDatabase(OracleDatabases.Sldb).CreateSolver();
            float[] q = [.. golden.GetProperty("quaternion_wxyz").EnumerateArray().Select(e => (float)e.GetDouble())];
            var lisQuat = new QuaternionF(q[0], q[1], q[2], q[3]);
            double lisRa = golden.GetProperty("ra_deg").GetDouble(), lisDec = golden.GetProperty("dec_deg").GetDouble();

            // A good hint tracks (strict: no lost-in-space search runs).
            config.AttitudeHint = lisQuat;
            config.StrictHint = true;
            SolveResult t = solver.SolveFromCentroids(centroids, config);
            Assert.True(t.IsSuccess, t.ToString());
            Assert.Equal(0UL, solver.LastPatternsChecked);
            Assert.True(Math.Abs(t.Solution!.DecDeg - lisDec) * 3600.0 < 1.0);
            Assert.True(Math.Abs(t.Solution.RaDeg - lisRa) * Math.Cos(lisDec * Math.PI / 180.0) * 3600.0 < 1.0);
            Assert.All(t.Solution.MatchedCentroidIndices.ToArray(), i => Assert.InRange(i, 0, centroids.Length - 1));

            // A wrong hint fails under strict_hint ...
            config.AttitudeHint = new QuaternionF(1f, 0f, 0f, 0f);
            SolveResult strict = solver.SolveFromCentroids(centroids, config);
            Assert.False(strict.IsSuccess);
            Assert.Equal(SolveStatus.NoMatch, strict.Status);

            // ... and falls back to lost-in-space without it.
            config.StrictHint = false;
            SolveResult fallback = solver.SolveFromCentroids(centroids, config);
            Assert.True(fallback.IsSuccess, fallback.ToString());
            Assert.True(solver.LastPatternsChecked > 0);
            Assert.Equal(lisQuat, fallback.Solution!.Quaternion);
        }
    }
}
