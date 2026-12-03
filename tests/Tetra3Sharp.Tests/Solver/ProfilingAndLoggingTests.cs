using System.Text.Json;
using Microsoft.Extensions.Logging;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>
/// The solver's profiling switch and log sites: off (the default) a warm solve still allocates
/// nothing, likewise with a logger whose Debug level is disabled and with profiling on once the
/// thread's accumulators exist; on, the buckets count what the solver did.
/// </summary>
[Collection(GlobalStateTests.Name)]
public sealed class ProfilingAndLoggingTests
{
    private static (PlateSolver Solver, Centroid[] Centroids, SolveConfig Lis, SolveConfig Track) Setup()
    {
        PlateSolver solver = OracleDatabases.T3m.CreateSolver();
        using JsonDocument solveDoc = OracleData.Load("solve_synth.json");
        using JsonDocument extractDoc = OracleData.Load("extract_synth.json");
        JsonElement f = extractDoc.RootElement.GetProperty("frames").EnumerateArray().First(e => e.GetProperty("name").GetString() == "s01_clean_ra10_dec20");
        Centroid[] c = SolveGolden.Centroids(f.GetProperty("arms").GetProperty("local64").GetProperty("centroids"), withCov: true);
        SolveConfig lis = SolveGolden.OracleConfig(solveDoc.RootElement.GetProperty("solve_kwargs"), f.GetProperty("width").GetUInt32(), f.GetProperty("height").GetUInt32());
        SolveResult first = solver.SolveFromCentroids(c, lis);
        Assert.True(first.IsSuccess);
        SolveConfig track = SolveGolden.OracleConfig(solveDoc.RootElement.GetProperty("solve_kwargs"), f.GetProperty("width").GetUInt32(), f.GetProperty("height").GetUInt32());
        track.AttitudeHint = first.Quaternion;
        track.StrictHint = true;
        return (solver, c, lis, track);
    }

    /// <summary>Bytes allocated by the calling thread over five warm solves of each config.</summary>
    private static long WarmAllocations(PlateSolver solver, Centroid[] c, params SolveConfig[] configs)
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

    [Fact]
    public void ProfilingOffAndNoLogger_WarmSolveAllocatesNothing()
    {
        Assert.False(SolverProfiling.Enabled);
        Assert.Null(Tetra3Logging.Logger);
        (PlateSolver solver, Centroid[] c, SolveConfig lis, SolveConfig track) = Setup();
        Assert.Equal(0, WarmAllocations(solver, c, lis, track));
    }

    [Fact]
    public void LoggerWithDebugDisabled_WarmSolveAllocatesNothing()
    {
        (PlateSolver solver, Centroid[] c, SolveConfig lis, SolveConfig track) = Setup();
        var logger = new BindingMiscOracleTests.CapturingLogger(LogLevel.Information);
        Tetra3Logging.Logger = logger;
        try
        {
            Assert.Equal(0, WarmAllocations(solver, c, lis, track));
            Assert.Empty(logger.Take());
        }
        finally
        {
            Tetra3Logging.Logger = null;
        }
    }

    [Fact]
    public void ProfilingOn_CountsTheSearch_AndStaysAllocationFreeOnceWarm()
    {
        (PlateSolver solver, Centroid[] c, SolveConfig lis, SolveConfig track) = Setup();
        SolverProfiling.Enabled = true;
        try
        {
            SolverProfiling.Reset();
            Assert.True(solver.SolveFromCentroids(c, lis).IsSuccess);
            Dictionary<string, SolverProfilingBucket> b = SolverProfiling.Snapshot().ToDictionary(x => x.Bucket);
            Assert.Equal((ulong)solver.LastFovSweepLength, b[SolverProfiling.FovPass].Count);
            Assert.Equal(solver.LastPatternsChecked, b[SolverProfiling.Combos].Count);
            Assert.Equal(solver.LastPatternsChecked, b[SolverProfiling.ImageEdges].Count);
            Assert.Equal(solver.LastPatternsChecked, b[SolverProfiling.KeyEnum].Count);
            Assert.Equal(b[SolverProfiling.RatioPass].Count, b[SolverProfiling.Svd].Count);
            Assert.True(b[SolverProfiling.Candidates].Count >= b[SolverProfiling.RatioPass].Count);
            Assert.True(b[SolverProfiling.CatEdges].Count <= b[SolverProfiling.Candidates].Count);
            Assert.True(b[SolverProfiling.RatioPass].Count <= b[SolverProfiling.CatEdges].Count);
            // Counted, then timed: two operations per refinement.
            Assert.True(b[SolverProfiling.WcsRefine].Count >= 2 && b[SolverProfiling.WcsRefine].Count % 2 == 0);
            Assert.True(b[SolverProfiling.WcsRefine].TotalNanoseconds > 0);
            Assert.True(b[SolverProfiling.WcsOuter].Count >= 1);
            Assert.True(b[SolverProfiling.WcsInner].Count >= 1);
            Assert.Equal(b[SolverProfiling.WcsReassocCall].Count, b[SolverProfiling.WcsReassocQuery].Count);
            Assert.True(b[SolverProfiling.VerifyQueryStars].Count > 0);
            Assert.Equal(b[SolverProfiling.VerifyQuery].Count, b[SolverProfiling.VerifyMatch].Count);
            Assert.Equal(0UL, b[SolverProfiling.Combos].TotalNanoseconds);

            // Tracking reaches only verification and refinement.
            SolverProfiling.Reset();
            Assert.True(solver.SolveFromCentroids(c, track).IsSuccess);
            Dictionary<string, SolverProfilingBucket> t = SolverProfiling.Snapshot().ToDictionary(x => x.Bucket);
            Assert.False(t.ContainsKey(SolverProfiling.Combos));
            Assert.Equal(1UL, t[SolverProfiling.VerifyQuery].Count);
            Assert.Equal(2UL, t[SolverProfiling.WcsRefine].Count);

            SolverProfiling.Reset();
            Assert.Empty(SolverProfiling.Snapshot());

            // The accumulators exist now: profiling itself allocates nothing per solve.
            Assert.Equal(0, WarmAllocations(solver, c, lis, track));
        }
        finally
        {
            SolverProfiling.Enabled = false;
            SolverProfiling.Reset();
        }

        // Off again: nothing more is recorded.
        Assert.True(solver.SolveFromCentroids(c, lis).IsSuccess);
        Assert.Empty(SolverProfiling.Snapshot());
    }

    [Fact]
    public void ProfilingSnapshot_IsPerThread()
    {
        (PlateSolver solver, Centroid[] c, SolveConfig lis, _) = Setup();
        SolverProfiling.Enabled = true;
        try
        {
            SolverProfiling.Reset();
            SolverProfilingBucket[] other = [];
            var thread = new Thread(() =>
            {
                PlateSolver s2 = solver.Database.CreateSolver();
                s2.SolveFromCentroids(c, lis);
                other = SolverProfiling.Snapshot();
            });
            thread.Start();
            thread.Join();
            Assert.NotEmpty(other);
            Assert.Empty(SolverProfiling.Snapshot());
        }
        finally
        {
            SolverProfiling.Enabled = false;
        }
    }

    [Fact]
    public void DebugLogging_TracesASolve()
    {
        (PlateSolver solver, Centroid[] c, SolveConfig lis, SolveConfig track) = Setup();
        var logger = new BindingMiscOracleTests.CapturingLogger(LogLevel.Debug);
        Tetra3Logging.Logger = logger;
        try
        {
            solver.SolveFromCentroids(c, track);
            List<(LogLevel Level, string Text)> t = logger.Take();
            Assert.Contains(t, e => e.Text.StartsWith("Tracking: hint cone ", StringComparison.Ordinal));
            Assert.Contains(t, e => e.Text.StartsWith("Tracking: VERIFIED — ", StringComparison.Ordinal));
            Assert.Contains(t, e => e.Text.StartsWith("Hinted solve succeeded in ", StringComparison.Ordinal));

            // A threshold nothing meets, so the one-pattern budget runs out.
            lis.MaxPatternsChecked = 1;
            lis.MatchMaxError = 1e-6f;
            lis.MatchThreshold = 1e-300;
            Assert.Equal(SolveStatus.Timeout, solver.SolveFromCentroids(c, lis).Status);
            List<(LogLevel Level, string Text)> l = logger.Take();
            Assert.Contains(l, e => e.Text.StartsWith("match_max_error 1.00e-6 below database pattern_max_error 1.00e-3; using the latter", StringComparison.Ordinal));
            Assert.Contains(l, e => e.Text.StartsWith("Pattern budget exhausted: 1 patterns checked in ", StringComparison.Ordinal));
        }
        finally
        {
            Tetra3Logging.Logger = null;
        }
    }
}
