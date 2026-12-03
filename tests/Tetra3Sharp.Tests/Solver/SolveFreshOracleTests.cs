using System.Globalization;
using System.Text;
using System.Text.Json;
using Tetra3Sharp.Solver;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>
/// Gate on <c>Oracle/solve_fresh30.json</c> (<c>tools/oracle/solve_fresh.py</c>):
/// 30 freshly rendered frames — 18 sky frames at seeded random attitudes with varied FOV, parity,
/// noise, PSF and 1280×720 crops, and 12 unsolvable ones (noise, hot pixels, random dots, fewer than
/// five stars, overexposed) — solved from the oracle's embedded centroids in arms A, B and arm A at
/// pattern budgets 1, 50, 1000 and 20000, through T3DB and T3M. Also records the give-up times of
/// the unsolvable frames.
/// </summary>
[Trait("Category", "Slow")]
public sealed class SolveFreshOracleTests
{
    private static readonly Lazy<JsonDocument> Golden = new(() => OracleData.Load("solve_fresh30.json"));

    public static TheoryData<string> DbKinds => new() { "t3db", "t3m" };

    [Theory]
    [MemberData(nameof(DbKinds))]
    public void Gate_SolveFresh30_AllArmsAndBudgets(string dbKind)
    {
        OraclePlatform.RequireGoldenPlatform();
        SolverDatabase db = OracleDatabases.Get(dbKind);
        JsonElement root = Golden.Value.RootElement;
        Assert.Equal((int)db.Props.NumPatterns, root.GetProperty("db_num_patterns").GetInt32());
        JsonElement kwargs = root.GetProperty("solve_kwargs");
        ulong[] budgets = [.. root.GetProperty("budgets").EnumerateArray().Select(b => b.GetUInt64())];
        PlateSolver solver = (db).CreateSolver();
        var sum = new SolveGolden.Summary();
        var timing = new StringBuilder();
        int frames = 0, statuses = 0, maxSweep = 0;

        foreach (JsonElement frame in root.GetProperty("frames").EnumerateArray())
        {
            frames++;
            string name = frame.GetProperty("name").GetString()!;
            uint w = frame.GetProperty("width").GetUInt32();
            uint h = frame.GetProperty("height").GetUInt32();
            JsonElement rows = frame.GetProperty("centroids");
            JsonElement arms = frame.GetProperty("arms");
            Centroid[] withCov = SolveGolden.Centroids(rows, withCov: true);
            Centroid[] nx3 = SolveGolden.Centroids(rows, withCov: false);

            var cases = new List<(string Arm, Centroid[] Input, ulong? Budget, double? FovErrDeg)> { ("A", withCov, null, null), ("B", nx3, null, null) };
            foreach (ulong k in budgets) cases.Add(($"A_budget_{k}", withCov, k, null));
            foreach (JsonProperty wide in root.GetProperty("wide_arms").EnumerateObject())
            {
                cases.Add((wide.Name, withCov, wide.Value.GetProperty("max_patterns_checked").GetUInt64(), wide.Value.GetProperty("fov_max_error_deg").GetDouble()));
            }
            foreach ((string arm, Centroid[] input, ulong? budget, double? fovErrDeg) in cases)
            {
                SolveConfig config = SolveGolden.OracleConfig(kwargs, w, h, budget, fovErrDeg);
                SolveResult r = solver.SolveFromCentroids(input, config);
                SolveGolden.Compare($"{name}/{arm}", r, arms.GetProperty(arm), sum, solver.LastPatternsChecked);
                if (fovErrDeg is not null) maxSweep = Math.Max(maxSweep, solver.LastFovSweepLength);
                statuses++;
            }

            // Give-up time of the unsolvable frames at the gate budget, median of 5 warm runs.
            if (!frame.GetProperty("solvable_by_construction").GetBoolean())
            {
                SolveConfig config = SolveGolden.OracleConfig(kwargs, w, h);
                float[] t = new float[5];
                SolveResult last = default;
                for (int i = 0; i < t.Length; i++)
                {
                    last = solver.SolveFromCentroids(withCov, config);
                    t[i] = last.SolveTimeMs;
                }
                Array.Sort(t);
                timing.Append(CultureInfo.InvariantCulture, $"{name} n={withCov.Length} {SolveGolden.StatusName(last)} patterns={solver.LastPatternsChecked} median={t[2]:F2} ms max={t[4]:F2} ms\n");
            }
        }

        SolveGolden.WriteReport($"solve_fresh30-{dbKind}", sum);
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, $"giveup-fresh30-{dbKind}.txt"), timing.ToString());
        TestContext.Current.TestOutputHelper?.WriteLine(sum.Render() + timing);
        Assert.True(sum.Failures.Count == 0, string.Join("\n", sum.Failures) + "\n" + sum.Render());
        Assert.Equal(30, frames);
        Assert.Equal(30 * (2 + budgets.Length + 2), statuses);
        // The wide arms really sweep several FOV values (the default band step is ~2.2°).
        Assert.True(maxSweep >= 5, $"wide arms swept only {maxSweep} FOV values");
    }
}
