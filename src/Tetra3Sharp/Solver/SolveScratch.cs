using System.Runtime.CompilerServices;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Every buffer one solver instance needs, reused across solves. One per solving thread.
/// </summary>
/// <remarks>
/// Our own sizing policy (tetra3 allocates per call): buffers are sized from what is known before
/// a search starts, never from how far it gets, so a solve that verifies more hypotheses, times
/// out later or retries never allocates. At construction: everything bounded by the database's
/// verification budget (<see cref="ReserveForDatabase"/>). At the start of each solve: everything
/// bounded by the centroid count, and every catalog-cone buffer to a bound for the widest cone that
/// configuration can query (<see cref="ReserveForSolve"/>). A warm solver therefore allocates only
/// for a frame with more centroids, or a configuration with a wider cone, than any before.
/// </remarks>
internal sealed class SolveScratch
{
    internal SolveScratch()
    {
        // One cone-query buffer for the three stages: tracking reads its query before verifying,
        // verification reads its query before returning, and refinement copies its query out at once.
        ConeQuery = new StarIndexBuffer(1024);
        Verify = new VerifyScratch(ConeQuery);
        Wcs = new WcsScratch(ConeQuery);
        Track = new TrackScratch(ConeQuery);
    }

    internal readonly StarIndexBuffer ConeQuery;
    internal Centroid[] Working = new Centroid[256];
    internal int[] OrigIndices = new int[256];
    internal int[] Sorted = new int[256];
    internal int[] SortScratch = new int[256];
    internal float[] SortKeys = new float[256];
    internal float[] SigmaPx = new float[256];
    internal Float3[] Reverify = new Float3[256];
    internal (double X, double Y)[] CentroidsPx = new (double X, double Y)[256];
    internal float[] Residuals = new float[64];
    internal float[] ResidualSortScratch = new float[64];
    internal readonly ScratchList<MatchPair> CoarseMatches = new(64);
    internal readonly ScratchList<MatchPair> RefinedMatches = new(64);
    internal readonly PatternSearchScratch Search = new();
    internal readonly VerifyScratch Verify;
    internal readonly WcsScratch Wcs;
    internal readonly Solution Solution = new();
    internal readonly LisAcceptor Acceptor = new();
    internal readonly TrackScratch Track;

    /// <summary>Cone radius (radians) the cone buffers are sized for.</summary>
    internal double ConeRadiusReserved;

    /// <summary>Indices every cone buffer holds without growing.</summary>
    internal int ConeCapacity;

    /// <summary>The verification budget reserved at construction (the most centroids any stage matches).</summary>
    internal int MatchBudget;

    /// <summary>Patterns checked by the last lost-in-space search (diagnostics; not part of tetra3's result).</summary>
    internal ulong LastPatternsChecked;

    /// <summary>Candidates verified by the last lost-in-space search (diagnostics).</summary>
    internal ulong LastCandidatesTested;

    /// <summary>Whether the last solve's result came from tracking (the attitude hint) rather than a lost-in-space search.</summary>
    internal bool LastSolveTracking;

    /// <summary>
    /// Sizes every buffer bounded by the verification budget <c>m ≤ verification_stars_per_fov</c>:
    /// verification and refinement match at most <c>m</c> centroids, verification against at most
    /// <c>2m</c> projected stars, and keep at most <c>m</c> matches.
    /// </summary>
    internal void ReserveForDatabase(SolverDatabase db)
    {
        int m = (int)Math.Min(db.Props.VerificationStarsPerFov, (uint)(Array.MaxLength / 2));
        MatchBudget = m;
        ScratchArray.Ensure(ref Residuals, m);
        ScratchArray.Ensure(ref ResidualSortScratch, m);
        CoarseMatches.Reserve(m);
        RefinedMatches.Reserve(m);
        Solution.ReserveMatches(m);
        ScratchArray.Ensure(ref Verify.CentroidXy, m);
        ScratchArray.Ensure(ref Verify.R2Of, m);
        Verify.Projected.Reserve(2 * m);
        Verify.Match.Reserve(m, 2 * m);
        Wcs.Current.Reserve(m);
        Wcs.Keep.Reserve(m);
        Wcs.Residuals.Reserve(m);
        ScratchArray.Ensure(ref Wcs.ResVals, m);
        ScratchArray.Ensure(ref Wcs.SortedA, m);
        ScratchArray.Ensure(ref Wcs.SortedB, m);
        Wcs.Match.Reserve(m, m);
        Track.InitialMatches.Reserve(m);
    }

    /// <summary>
    /// Sizes the buffers of one solve before it starts: those bounded by the
    /// <paramref name="centroids"/> count, and the catalog-cone buffers for the widest cone this
    /// configuration can query (<see cref="Solve.MaxConeRadius"/>).
    /// </summary>
    internal void ReserveForSolve(SolverDatabase db, SolveConfig config, ReadOnlySpan<Centroid> centroids)
    {
        int n = centroids.Length;
        ScratchArray.Ensure(ref Sorted, n);
        ScratchArray.Ensure(ref SortScratch, n);
        ScratchArray.Ensure(ref SortKeys, n);
        ScratchArray.Ensure(ref SigmaPx, n);
        ScratchArray.Ensure(ref Reverify, n);
        ScratchArray.Ensure(ref CentroidsPx, n);
        ScratchArray.Ensure(ref Search.CentroidVectors, n);
        ScratchArray.Ensure(ref Search.Flipped, n);
        ScratchArray.Ensure(ref Search.Rebuilt, n);
        ScratchArray.Ensure(ref Search.Keep, n);
        ScratchArray.Ensure(ref Search.PatternInds, n);
        Search.Combos.Reserve((int)Math.Min((uint)n, config.PatternCheckingStars)); // patterns use the brightest few
        ScratchArray.Ensure(ref Track.CentroidVectors, n);

        double radius = Solve.MaxConeRadius(config, centroids);
        if (radius > ConeRadiusReserved)
        {
            int cap = db.StarCatalog.ConeCapacityBound(radius);
            ConeQuery.EnsureCapacity(cap);
            ScratchArray.Ensure(ref Wcs.Cache, cap);
            Track.Projected.Reserve(cap);
            Wcs.Predicted.Reserve(cap);
            Verify.Match.Reserve(MatchBudget, Math.Max(2 * MatchBudget, cap));
            Wcs.Match.Reserve(MatchBudget, cap);
            ConeRadiusReserved = radius;
            ConeCapacity = Math.Max(ConeCapacity, cap);
        }
    }
}
