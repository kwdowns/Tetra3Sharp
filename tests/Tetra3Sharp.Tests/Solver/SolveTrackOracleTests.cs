using System.Numerics;
using System.Globalization;
using System.Text.Json;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Solver;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>
/// Gate on <c>Oracle/solve_track10hz.json</c> (<c>tools/oracle/solve_track.py</c>):
/// rendered 10 Hz slew sequences (drift, push, 2°/s slew with a one-star dropout, roll, parity flip,
/// 1280×720 with a 3° jump, noisy), the oracle's centroids solved lost-in-space (arm L) and with
/// strict hints (T1: previous L, 1°; T01: the same hint, 0.1°; TC: a tracking-only chain, 0.5°).
/// Each hinted solve is fed the oracle's recorded hint. Gate: status exactly; on success exact
/// matched ids and parity, RA/Dec within 1″ (plus the step 9 roll, FOV and prob tolerances), on
/// both the T3DB import and the memory-mapped T3M.
/// </summary>
[Trait("Category", "Slow")]
public sealed class SolveTrackOracleTests
{
    private static readonly string[] HintedArms = ["T1", "T01", "TC"];

    public static TheoryData<string> DbKinds => new() { "t3db", "t3m" };

    /// <summary>The config a golden frame's hinted arms used (parity sequences pass an explicit camera model).</summary>
    internal static SolveConfig HintedConfig(JsonElement root, JsonElement frame, JsonElement arm)
    {
        uint w = frame.GetProperty("width").GetUInt32();
        uint h = frame.GetProperty("height").GetUInt32();
        SolveConfig c = SolveGolden.OracleConfig(root.GetProperty("solve_kwargs"), w, h);
        if (frame.TryGetProperty("cam_focal_px", out JsonElement f))
        {
            c.CameraModel = new CameraModel(f.GetDouble(), w, h) { ParityFlip = true };
        }
        c.AttitudeHint = QuaternionMath.Create(
            (float)arm.GetProperty("hint_wxyz")[0].GetDouble(), (float)arm.GetProperty("hint_wxyz")[1].GetDouble(),
            (float)arm.GetProperty("hint_wxyz")[2].GetDouble(), (float)arm.GetProperty("hint_wxyz")[3].GetDouble());
        c.HintUncertaintyRad = FloatMath.ToRadians((float)arm.GetProperty("hint_uncertainty_deg").GetDouble());
        c.StrictHint = true;
        return c;
    }

    [Theory]
    [MemberData(nameof(DbKinds))]
    public void Gate_SolveTrack10Hz(string dbKind)
    {
        OraclePlatform.RequireGoldenPlatform();
        SolverDatabase db = OracleDatabases.Get(dbKind);
        using JsonDocument doc = OracleData.Load("solve_track10hz.json");
        JsonElement root = doc.RootElement;
        Assert.Equal((int)db.Props.NumPatterns, root.GetProperty("db_num_patterns").GetInt32());
        var solver = new PlateSolver((db));
        var lis = new SolveGolden.Summary();
        var tracked = new SolveGolden.Summary();
        int chainHintsDiffer = 0, chainHints = 0;
        var chain = new Dictionary<string, Quaternion?>();

        foreach (JsonElement frame in root.GetProperty("frames").EnumerateArray())
        {
            string name = frame.GetProperty("name").GetString()!;
            string seq = frame.GetProperty("sequence").GetString()!;
            Centroid[] centroids = SolveGolden.Centroids(frame.GetProperty("centroids"), withCov: true);
            SolveConfig lisConfig = SolveGolden.OracleConfig(root.GetProperty("solve_kwargs"), frame.GetProperty("width").GetUInt32(), frame.GetProperty("height").GetUInt32());
            SolveResult l = solver.SolveFromCentroids(centroids, lisConfig);
            SolveGolden.Compare($"{name}/L", l, frame.GetProperty("arms").GetProperty("L"), lis, solver.LastPatternsChecked);
            Quaternion? lq = l.IsSuccess ? l.Solution!.Quaternion : null;

            Quaternion? tcOut = null;
            foreach (string armName in HintedArms)
            {
                if (!frame.GetProperty("arms").TryGetProperty(armName, out JsonElement arm)) continue;
                SolveConfig config = HintedConfig(root, frame, arm);
                if (armName == "TC" && chain.TryGetValue(seq, out Quaternion? own) && own is Quaternion ownQ)
                {
                    // Self-chained check (gated below): the hint this library's own chain would have passed.
                    chainHints++;
                    if (ownQ != config.AttitudeHint) chainHintsDiffer++;
                }
                SolveResult r = solver.SolveFromCentroids(centroids, config);
                Assert.Equal(0UL, solver.LastPatternsChecked); // strict: no lost-in-space fall-back ran
                SolveGolden.Compare($"{name}/{armName}", r, arm.GetProperty("result"), tracked, 0);
                if (armName == "TC" && r.IsSuccess) tcOut = r.Solution!.Quaternion;
            }
            chain[seq] = tcOut ?? lq ?? (chain.TryGetValue(seq, out Quaternion? prev) ? prev : null);
        }

        string report = "L: " + lis.Render() + "hinted: " + tracked.Render()
            + string.Create(CultureInfo.InvariantCulture, $"TC self-chain hints differing from the oracle's: {chainHintsDiffer}/{chainHints}\n");
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, $"gate-solve_track10hz-{dbKind}.txt"), report);
        TestContext.Current.TestOutputHelper?.WriteLine(report);
        Assert.True(lis.Failures.Count == 0 && tracked.Failures.Count == 0, string.Join("\n", lis.Failures.Concat(tracked.Failures)) + "\n" + report);
        Assert.Equal(root.GetProperty("frames").GetArrayLength(), lis.Cases);
        Assert.Equal(204, tracked.Cases);
        // The TC chain must be self-consistent: every hint this library's own chain would pass equals the oracle's.
        Assert.Equal(61, chainHints);
        Assert.Equal(0, chainHintsDiffer);
    }
}
