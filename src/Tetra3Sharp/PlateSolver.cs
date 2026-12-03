using Tetra3Sharp.Format;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>
/// Solves frames against one <see cref="SolverDatabase"/> (tetra3 <c>solve_from_centroids</c>).
/// Owns all working memory: after the first few solves, a solve allocates nothing. Not thread-safe;
/// use one per thread (create them with <see cref="SolverDatabase.CreateSolver"/>). The returned
/// <see cref="Solution"/> is reused by the next solve on this solver.
/// </summary>
public sealed class PlateSolver
{
    private readonly SolveScratch _scratch = new();

    internal PlateSolver(SolverDatabase database)
    {
        Database = database;
        _scratch.ReserveForDatabase(database);
    }

    /// <summary>The database this solver searches.</summary>
    public SolverDatabase Database { get; }

    /// <summary>Image patterns the last lost-in-space search enumerated (summed over its FOV sweep).</summary>
    public ulong LastPatternsChecked => _scratch.LastPatternsChecked;

    /// <summary>Candidate attitudes the last lost-in-space search verified.</summary>
    public ulong LastCandidatesTested => _scratch.LastCandidatesTested;

    /// <summary>Number of FOV values in the last lost-in-space search's sweep.</summary>
    public int LastFovSweepLength => _scratch.Search.FovCount;

    /// <summary>
    /// Solve for the camera attitude from image centroids. Lost-in-space needs at least 5 finite
    /// centroids; with <see cref="SolveConfig.AttitudeHint"/> set, tracking is tried first (at least
    /// 3) and falls back to lost-in-space unless <see cref="SolveConfig.StrictHint"/> is set.
    /// Non-finite centroids are dropped, and <see cref="Solution.MatchedCentroidIndices"/> index
    /// <paramref name="centroids"/>. After warm-up a solve allocates nothing.
    /// </summary>
    public SolveResult SolveFromCentroids(ReadOnlySpan<Centroid> centroids, SolveConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return Solve.SolveFromCentroids(Database, centroids, config, _scratch);
    }
}
