using System.Text.Json;
using Tetra3Sharp.Solver;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>
/// The solve gate on <c>Oracle/solve_synth.json</c>: the oracle's own centroids
/// (<c>extract_synth.json</c> arm <c>local64</c>, so independent of the C# extractor) solved on the
/// oracle database <c>band-g8.0.t3db</c>, arms A (with covariance) and B (Nx3, no covariance), through
/// both the T3DB import and the memory-mapped SLDB; and arm T: a strict hinted solve seeded
/// with arm A's quaternion.
/// </summary>
[Trait("Category", "Slow")]
public sealed class SolveOracleTests
{
    private static readonly Lazy<(JsonDocument Solve, Dictionary<string, JsonElement> Extract)> Goldens = new(() =>
    {
        JsonDocument solve = OracleData.Load("solve_synth.json");
        JsonDocument extract = OracleData.Load("extract_synth.json");
        var byName = new Dictionary<string, JsonElement>();
        foreach (JsonElement f in extract.RootElement.GetProperty("frames").EnumerateArray()) byName[f.GetProperty("name").GetString()!] = f;
        return (solve, byName);
    });

    public static TheoryData<string> DbKinds => new() { "t3db", "sldb" };

    [Theory]
    [MemberData(nameof(DbKinds))]
    public void Gate_SolveSynth_ArmsAandB(string dbKind)
    {
        SolverDatabase db = OracleDatabases.Get(dbKind);
        (JsonDocument solveDoc, Dictionary<string, JsonElement> extract) = Goldens.Value;
        JsonElement root = solveDoc.RootElement;
        Assert.Equal((int)db.Props.NumPatterns, root.GetProperty("db_num_patterns").GetInt32());
        JsonElement kwargs = root.GetProperty("solve_kwargs");
        var solver = new PlateSolver(PlateSolveDatabase.FromSolverDatabase(db));
        var sum = new SolveGolden.Summary();

        foreach (JsonElement frame in root.GetProperty("frames").EnumerateArray())
        {
            string name = frame.GetProperty("name").GetString()!;
            JsonElement ext = extract[name];
            uint w = ext.GetProperty("width").GetUInt32();
            uint h = ext.GetProperty("height").GetUInt32();
            JsonElement rows = ext.GetProperty("arms").GetProperty("local64").GetProperty("centroids");
            Assert.Equal(frame.GetProperty("n_centroids").GetInt32(), rows.GetArrayLength());
            SolveConfig config = SolveGolden.OracleConfig(kwargs, w, h);
            foreach ((string arm, bool cov) in new[] { ("A", true), ("B", false) })
            {
                Centroid[] centroids = SolveGolden.Centroids(rows, cov);
                SolveResult r = solver.SolveFromCentroids(centroids, config);
                SolveGolden.Compare($"{name}/{arm}", r, frame.GetProperty("arms").GetProperty(arm), sum, solver.LastPatternsChecked);
            }
        }

        SolveGolden.WriteReport($"solve_synth-{dbKind}", sum);
        TestContext.Current.TestOutputHelper?.WriteLine(sum.Render());
        Assert.True(sum.Failures.Count == 0, string.Join("\n", sum.Failures) + "\n" + sum.Render());
        Assert.Equal(40, sum.Cases);
    }
    [Theory]
    [MemberData(nameof(DbKinds))]
    public void Gate_SolveSynth_ArmT(string dbKind)
    {
        SolverDatabase db = OracleDatabases.Get(dbKind);
        (JsonDocument solveDoc, Dictionary<string, JsonElement> extract) = Goldens.Value;
        JsonElement root = solveDoc.RootElement;
        JsonElement kwargs = root.GetProperty("solve_kwargs");
        JsonElement trackKw = root.GetProperty("tracking_kwargs");
        var solver = new PlateSolver(PlateSolveDatabase.FromSolverDatabase(db));
        var sum = new SolveGolden.Summary();

        foreach (JsonElement frame in root.GetProperty("frames").EnumerateArray())
        {
            if (!frame.GetProperty("arms").TryGetProperty("T", out JsonElement t)) continue;
            string name = frame.GetProperty("name").GetString()!;
            JsonElement ext = extract[name];
            SolveConfig config = SolveGolden.OracleConfig(kwargs, ext.GetProperty("width").GetUInt32(), ext.GetProperty("height").GetUInt32());
            SolveGolden.ApplyHint(config, t.GetProperty("hint_wxyz"), trackKw);
            Centroid[] centroids = SolveGolden.Centroids(ext.GetProperty("arms").GetProperty("local64").GetProperty("centroids"), withCov: true);
            SolveResult r = solver.SolveFromCentroids(centroids, config);
            SolveGolden.Compare($"{name}/T", r, t.GetProperty("result"), sum, 0);
        }

        SolveGolden.WriteReport($"solve_synth_T-{dbKind}", sum);
        TestContext.Current.TestOutputHelper?.WriteLine(sum.Render());
        Assert.True(sum.Failures.Count == 0, string.Join("\n", sum.Failures) + "\n" + sum.Render());
        Assert.Equal(13, sum.Cases);
    }
}
