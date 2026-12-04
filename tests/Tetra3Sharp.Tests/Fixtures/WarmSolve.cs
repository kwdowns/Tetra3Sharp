using System.Text.Json;
using Tetra3Sharp.Tests.Solver;
using Xunit;

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>
/// A solver on the mapped oracle database with one synthetic frame's centroids and two configs:
/// lost-in-space, and strict tracking from the lost-in-space attitude. Skips without the oracle databases.
/// </summary>
internal static class WarmSolve
{
    public static (PlateSolver Solver, Centroid[] Centroids, SolveConfig Lis, SolveConfig Track) Setup()
    {
        PlateSolver solver = OracleDatabases.T3m.CreateSolver();
        using JsonDocument solveDoc = OracleData.Load("solve_synth.json");
        using JsonDocument extractDoc = OracleData.Load("extract_synth.json");
        JsonElement f = extractDoc.RootElement.GetProperty("frames").EnumerateArray().First(e => e.GetProperty("name").GetString() == "s01_clean_ra10_dec20");
        Centroid[] c = SolveGolden.Centroids(f.GetProperty("arms").GetProperty("local64").GetProperty("centroids"), withCov: true);
        uint w = f.GetProperty("width").GetUInt32(), h = f.GetProperty("height").GetUInt32();
        SolveConfig lis = SolveGolden.OracleConfig(solveDoc.RootElement.GetProperty("solve_kwargs"), w, h);
        SolveResult first = solver.SolveFromCentroids(c, lis);
        Assert.True(first.IsSuccess);
        SolveConfig track = SolveGolden.OracleConfig(solveDoc.RootElement.GetProperty("solve_kwargs"), w, h);
        track.AttitudeHint = first.Quaternion;
        track.StrictHint = true;
        return (solver, c, lis, track);
    }

    /// <summary>Bytes allocated by the calling thread over five warm solves of each config.</summary>
    public static long Allocations(PlateSolver solver, Centroid[] c, params SolveConfig[] configs)
    {
        for (int i = 0; i < 2; i++)
        {
            foreach (SolveConfig k in configs) Assert.True(solver.SolveFromCentroids(c, k).IsSuccess);
        }
        long t0 = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            foreach (SolveConfig k in configs) solver.SolveFromCentroids(c, k);
        }
        return GC.GetAllocatedBytesForCurrentThread() - t0;
    }
}
