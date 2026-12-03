// Ported to C# from tetra3 0.14.0 (src/solver/profiling.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

namespace Tetra3Sharp.Solver;

/// <summary>
/// The profiling buckets (tetra3 <c>profiling::buckets</c>). The public names are in
/// <see cref="SolverProfiling.BucketName"/>; the order here is the order of
/// <see cref="SolverProfiling.Snapshot"/>.
/// </summary>
internal enum ProfileBucket
{
    // ── solver hot loop (pattern_search) ──

    /// <summary>Image-side sorted edge angles + ratios (timed).</summary>
    ImageEdges,

    /// <summary>Catalog-side sorted edge angles + ratios per surviving candidate (timed).</summary>
    CatEdges,

    /// <summary>Candidate pattern-key range enumeration + sort, per combination (timed).</summary>
    KeyEnum,

    /// <summary>Wahba SVD rotation estimate (timed).</summary>
    Svd,

    /// <summary>Verification cone query (timed).</summary>
    VerifyQuery,

    /// <summary>Verification centroid↔catalog greedy matching (timed).</summary>
    VerifyMatch,

    /// <summary>Full <c>wcs_refine</c> call (counted, then timed: two operations per call).</summary>
    WcsRefine,

    // ── counts (no time) ──

    /// <summary>FOV values tried.</summary>
    FovPass,

    /// <summary>Image 4-star combinations enumerated.</summary>
    Combos,

    /// <summary>Hash-table entries whose 16-bit key hash matched.</summary>
    Candidates,

    /// <summary>Candidates that passed the edge-ratio check.</summary>
    RatioPass,

    /// <summary>Catalog stars returned by the verification cone queries.</summary>
    VerifyQueryStars,

    // ── wcs_refine internals ──

    /// <summary>Outer refinement iterations.</summary>
    WcsOuter,

    /// <summary>Inner least-squares iterations.</summary>
    WcsInner,

    /// <summary>Phase-D re-association: catalog cone query (timed).</summary>
    WcsReassocQuery,

    /// <summary>Phase-D re-association: project nearby catalog stars to pixels (timed).</summary>
    WcsReassocProject,

    /// <summary>Phase-D re-association: pixel-space greedy matching (timed).</summary>
    WcsReassocMatch,

    /// <summary>Phase-D re-association invocations (count).</summary>
    WcsReassocCall,

    /// <summary>Phase-D nearby catalog stars projected (count).</summary>
    WcsReassocStars,
}
