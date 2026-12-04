namespace Tetra3Sharp.Solver;

internal static partial class Solve
{
    /// <summary>
    /// Solves for the camera attitude (see <see cref="SolveFromCentroidsCore"/>) and records the
    /// solve metrics (<see cref="Tetra3Metrics.RecordSolve"/>) from the result and the scratch's
    /// per-solve counters.
    /// </summary>
    public static SolveResult SolveFromCentroids(SolverDatabase db, ReadOnlySpan<Centroid> centroids, SolveConfig config, SolveScratch scratch)
    {
        SolveResult result = SolveFromCentroidsCore(db, centroids, config, scratch);
        Tetra3Metrics.RecordSolve(result, scratch.LastSolveTracking, scratch.LastPatternsChecked, scratch.LastCandidatesTested, scratch.Verify.Verifications);
        return result;
    }
}
