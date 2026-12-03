using System.Text;
using System.Text.Json;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Solver;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>
/// A warm <see cref="PlateSolver"/> allocates nothing per solve (CLAUDE.md hot-path rule), through
/// the internal and the public (<see cref="Centroid"/>) entry points, on every path: success,
/// no-match exhaustion, too-few, the pattern-budget and wall-clock timeouts, and tracking with and
/// without the lost-in-space fall-back. The measured solves run repeatedly, idle and under
/// synthetic CPU contention (<see cref="Contention"/>), so a wall-clock limit trips at different
/// points of the search each time; and the measured set also searches deeper than the warm-up
/// did (a pattern budget of 50 warm, a 50 ms clock measured), so memory that grew with search
/// progress would show.
/// </summary>
[Trait("Category", "Slow")]
[Collection(GlobalStateTests.Name)]
public sealed class SolveAllocationTests
{
    private const int IdleRounds = 3;
    private const int ContendedRounds = 4;

    private static readonly string[] Frames =
    [
        "s01_clean_ra10_dec20", "s15_parity_flip", "s13_fov_minus0p3", "s08_clean_ngp_sparse", "u02_random_dots", "u03_three_stars",
    ];

    /// <summary>One solve: the centroids in both entry-point forms, the config, and the expected status (null: timing-dependent).</summary>
    private sealed record Case(string Name, Centroid[] Internal, Centroid[] Public, SolveConfig Config, string? Status);

    [Fact]
    public void WarmSolver_AllocatesNothingPerSolve()
    {
        using JsonDocument solveDoc = OracleData.Load("solve_synth.json");
        using JsonDocument extractDoc = OracleData.Load("extract_synth.json");
        JsonElement kwargs = solveDoc.RootElement.GetProperty("solve_kwargs");
        var warm = new List<Case>();
        var measured = new List<Case>();
        foreach (JsonElement f in extractDoc.RootElement.GetProperty("frames").EnumerateArray())
        {
            string name = f.GetProperty("name").GetString()!;
            if (!Frames.Contains(name)) continue;
            Centroid[] c = SolveGolden.Centroids(f.GetProperty("arms").GetProperty("local64").GetProperty("centroids"), withCov: true);
            Centroid[] pub = Public(c);
            uint w = f.GetProperty("width").GetUInt32(), h = f.GetProperty("height").GetUInt32();
            JsonElement golden = solveDoc.RootElement.GetProperty("frames").EnumerateArray().First(g => g.GetProperty("name").GetString() == name);
            string status = golden.GetProperty("arms").GetProperty("A").GetProperty("status").GetString()!;
            var oracle = new Case(name, c, pub, SolveGolden.OracleConfig(kwargs, w, h), status);
            warm.Add(oracle);
            measured.Add(oracle);

            // With lens distortion in the camera model (preprocessing undistorts every centroid).
            SolveConfig distorted = SolveGolden.OracleConfig(kwargs, w, h);
            distorted.CameraModel = distorted.CameraModel with { Distortion = new RadialDistortion(-1e-9, 0.0, 0.0, 1e-8, 0.0, 3.0, -2.0) };
            warm.Add(new Case(name + " radial", c, pub, distorted, null));
            measured.Add(new Case(name + " radial", c, pub, distorted, null));

            // Search depth varies: a 50-pattern budget warm, a 50 ms clock (unbounded patterns) measured.
            SolveConfig shallow = SolveGolden.OracleConfig(kwargs, w, h, maxPatternsOverride: 50, fovMaxErrorDegOverride: 3.0);
            warm.Add(new Case(name + " budget 50", c, pub, shallow, null));
            measured.Add(new Case(name + " 50 ms", c, pub, Deep(kwargs, w, h, 50), null));
            // Forced timeout: a 1 ms clock trips wherever the search happens to be.
            warm.Add(new Case(name + " 1 ms", c, pub, Deep(kwargs, w, h, 1), null));
            measured.Add(new Case(name + " 1 ms", c, pub, Deep(kwargs, w, h, 1), null));
        }
        Assert.Equal(4 * Frames.Length, measured.Count);

        PlateSolver solver = (OracleDatabases.T3m).CreateSolver();
        AssertWarmSolvesAllocateNothing(solver, warm, measured);
    }

    /// <summary>
    /// Tracking (step 10): strict successes (plain, parity model, 1280×720), strict failures (hint
    /// step beyond 0.1°, stale hint after a jump), a too-few dropout, and a non-strict failure that
    /// falls back to lost-in-space; plus that fall-back with a 1 ms clock (forced timeout) and,
    /// measured only, with a 50 ms clock (deeper than its warm-up budget of 50 patterns).
    /// </summary>
    [Fact]
    public void WarmSolver_AllocatesNothingPerTrackingSolve()
    {
        (string Frame, string Arm, bool Strict, string Status)[] cases =
        [
            ("b_push0p5_03", "T1", true, "match_found"),
            ("e_parity_04", "TC", true, "match_found"),
            ("f_720p_jump_02", "T01", true, "match_found"),
            ("c_slew2_03", "T01", true, "no_match"),
            ("f_720p_jump_05", "T1", true, "no_match"),
            ("c_slew2_06", "T1", true, "too_few"),
            ("f_720p_jump_05", "T1", false, "match_found"),
        ];
        using JsonDocument doc = OracleData.Load("solve_track10hz.json");
        JsonElement root = doc.RootElement;
        var warm = new List<Case>();
        var measured = new List<Case>();
        foreach ((string name, string armName, bool strict, string status) in cases)
        {
            JsonElement frame = root.GetProperty("frames").EnumerateArray().First(f => f.GetProperty("name").GetString() == name);
            JsonElement arm = frame.GetProperty("arms").GetProperty(armName);
            if (strict) Assert.Equal(status, arm.GetProperty("result").GetProperty("status").GetString());
            Centroid[] c = SolveGolden.Centroids(frame.GetProperty("centroids"), withCov: true);
            Centroid[] pub = Public(c);
            SolveConfig Hinted(ulong? budget, ulong? timeoutMs)
            {
                SolveConfig config = SolveTrackOracleTests.HintedConfig(root, frame, arm);
                config.StrictHint = strict;
                config.MaxPatternsChecked = budget;
                config.SolveTimeoutMs = timeoutMs;
                return config;
            }
            string label = $"{name} {armName} strict={strict}";
            var oracle = new Case(label, c, pub, Hinted(SolveTrackOracleTests.HintedConfig(root, frame, arm).MaxPatternsChecked, null), status);
            warm.Add(oracle);
            measured.Add(oracle);
            if (!strict)
            {
                warm.Add(new Case(label + " budget 50", c, pub, Hinted(50, null), null));
                measured.Add(new Case(label + " 50 ms", c, pub, Hinted(null, 50), null));
                warm.Add(new Case(label + " 1 ms", c, pub, Hinted(null, 1), null));
                measured.Add(new Case(label + " 1 ms", c, pub, Hinted(null, 1), null));
            }
        }

        PlateSolver solver = (OracleDatabases.T3m).CreateSolver();
        AssertWarmSolvesAllocateNothing(solver, warm, measured);
    }

    /// <summary>The oracle config with an unbounded pattern count, a 3° FOV error and a <paramref name="timeoutMs"/> clock.</summary>
    private static SolveConfig Deep(JsonElement kwargs, uint w, uint h, ulong timeoutMs)
    {
        SolveConfig c = SolveGolden.OracleConfig(kwargs, w, h, fovMaxErrorDegOverride: 3.0);
        c.MaxPatternsChecked = null;
        c.SolveTimeoutMs = timeoutMs;
        return c;
    }

    private static Centroid[] Public(Centroid[] c)
    {
        var pub = new Centroid[c.Length];
        for (int i = 0; i < c.Length; i++)
        {
            pub[i] = c[i].Cov is { } cov
                ? new Centroid(c[i].X, c[i].Y, c[i].Mass, cov.M00, cov.M01, cov.M11)
                : new Centroid(c[i].X, c[i].Y, c[i].Mass);
        }
        return pub;
    }

    /// <summary>
    /// Two warm-up rounds over <paramref name="warm"/> (statuses checked), then
    /// <paramref name="measured"/> repeatedly, idle and under contention, recording every call's
    /// allocation in a preallocated table (assertions and messages allocate); then the statuses
    /// of every measured round and a report naming each call that allocated.
    /// </summary>
    private static void AssertWarmSolvesAllocateNothing(PlateSolver solver, List<Case> warm, List<Case> measured)
    {
        for (int round = 0; round < 2; round++)
        {
            foreach (Case k in warm)
            {
                SolveResult a = solver.SolveFromCentroids(k.Internal, k.Config);
                if (k.Status is not null) Assert.Equal(k.Status, SolveGolden.StatusName(a));
                SolveResult b = solver.SolveFromCentroids(k.Public, k.Config);
                if (k.Status is not null) Assert.Equal(k.Status, SolveGolden.StatusName(b));
            }
        }

        const int rounds = IdleRounds + ContendedRounds;
        var bytes = new long[rounds, measured.Count, 2];
        var status = new SolveStatus[rounds, measured.Count, 2];
        var success = new bool[rounds, measured.Count, 2];
        void Round(int round)
        {
            for (int i = 0; i < measured.Count; i++)
            {
                Case k = measured[i];
                long t0 = GC.GetAllocatedBytesForCurrentThread();
                SolveResult a = solver.SolveFromCentroids(k.Internal, k.Config);
                long t1 = GC.GetAllocatedBytesForCurrentThread();
                SolveResult b = solver.SolveFromCentroids(k.Public, k.Config);
                long t2 = GC.GetAllocatedBytesForCurrentThread();
                bytes[round, i, 0] = t1 - t0;
                bytes[round, i, 1] = t2 - t1;
                (status[round, i, 0], success[round, i, 0]) = (a.Status, a.IsSuccess);
                (status[round, i, 1], success[round, i, 1]) = (b.Status, b.IsSuccess);
            }
        }
        for (int round = 0; round < IdleRounds; round++) Round(round);
        using (new Contention())
        {
            for (int round = IdleRounds; round < rounds; round++) Round(round);
        }

        var report = new StringBuilder();
        for (int round = 0; round < rounds; round++)
        {
            for (int i = 0; i < measured.Count; i++)
            {
                for (int entry = 0; entry < 2; entry++)
                {
                    string where = $"round {round} ({(round < IdleRounds ? "idle" : "contended")}), {measured[i].Name}, {(entry == 0 ? "internal" : "public")} entry";
                    if (bytes[round, i, entry] != 0) report.AppendLine($"{where}: allocated {bytes[round, i, entry]} B");
                    string got = success[round, i, entry] ? "match_found" : SolveGolden.StatusName(new SolveResult(null, status[round, i, entry], 0));
                    if (measured[i].Status is string want && got != want) report.AppendLine($"{where}: {got}, want {want}");
                }
            }
        }
        Assert.True(report.Length == 0, report.ToString());
    }
}
