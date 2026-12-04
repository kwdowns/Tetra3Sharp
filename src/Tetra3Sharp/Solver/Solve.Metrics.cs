namespace Tetra3Sharp.Solver;

internal static partial class Solve
{
    /// <summary>
    /// <c>solve_from_centroids</c>: solve for the camera attitude from image centroids (pixels,
    /// centre origin, +X right, +Y down; <c>mass</c> brighter = higher). Lost-in-space needs at least
    /// 5 finite centroids. All working memory comes from <paramref name="scratch"/>; the returned
    /// solution is <c>scratch.Solution</c>, valid until the next solve with that scratch. Records the
    /// solve metrics (<see cref="Tetra3Metrics.RecordSolve"/>).
    /// </summary>
    public static SolveResult SolveFromCentroids(SolverDatabase db, ReadOnlySpan<Centroid> centroids, SolveConfig config, SolveScratch scratch)
    {
        SolveResult result = SolveFromCentroidsCore(db, centroids, config, scratch);
        Tetra3Metrics.RecordSolve(result, scratch.LastSolveTracking, scratch.LastPatternsChecked, scratch.LastCandidatesTested);
        return result;
    }
}
