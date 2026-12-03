using Tetra3Sharp.Format;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>
/// Solves frames against one <see cref="PlateSolveDatabase"/> (tetra3 <c>solve_from_centroids</c>).
/// Owns all working memory: after the first few solves, a solve allocates nothing. Not thread-safe;
/// use one per thread. The returned <see cref="Solution"/> is reused by the next solve.
/// </summary>
public sealed class PlateSolver
{
    private readonly SolveScratch _scratch = new();
    private Centroid[] _input = new Centroid[256];

    internal PlateSolver(PlateSolveDatabase database)
    {
        Database = database;
        _scratch.ReserveForDatabase(database.Inner);
    }

    /// <summary>The database this solver searches.</summary>
    public PlateSolveDatabase Database { get; }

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
    /// <paramref name="centroids"/>.
    /// </summary>
    public SolveResult SolveFromCentroids(ReadOnlySpan<ImageCentroid> centroids, SolveConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        Centroid[] input = ScratchArray.Ensure(ref _input, centroids.Length);
        for (int i = 0; i < centroids.Length; i++) input[i] = centroids[i].ToCentroid();
        return Solve.SolveFromCentroids(Database.Inner, input.AsSpan(0, centroids.Length), config, _scratch);
    }

    /// <summary>The internal entry point (tests): solve from tetra3-shaped centroids.</summary>
    internal SolveResult SolveFromCentroids(ReadOnlySpan<Centroid> centroids, SolveConfig config) =>
        Solve.SolveFromCentroids(Database.Inner, centroids, config, _scratch);
}
