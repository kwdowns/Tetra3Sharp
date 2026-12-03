// Ported to C# from tetra3 0.14.0 (src/solver/profiling.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>
/// Lightweight solver profiling (tetra3 <c>solver::profiling</c>): per-bucket time and operation
/// counts for the lost-in-space search and its WCS refinement. Off by default.
/// </summary>
/// <remarks>
/// <para>
/// Accumulators are per thread, as in tetra3: <see cref="Snapshot"/> and <see cref="Reset"/> see
/// only the calling thread, so profile solves on one thread and read the snapshot there. Typical use:
/// <c>SolverProfiling.Enabled = true; SolverProfiling.Reset(); (solves); SolverProfiling.Snapshot()</c>.
/// </para>
/// <para>
/// Instrumented paths (as tetra3): the pattern search, verification (also reached from tracking)
/// and the WCS refinement. Counting inside the hottest leaves adds a few nanoseconds per call, so
/// absolute times of the enclosing spans are slightly inflated; counts are exact.
/// <see cref="WcsRefine"/> is counted once and then timed, so it shows two operations per refinement.
/// </para>
/// <para>
/// C# differences: tetra3 compiles profiling in with the <c>profile</c> cargo feature; here it is a
/// run-time switch. Off, each site costs a static read and a branch and nothing is allocated; on,
/// the first record on a thread allocates that thread's accumulators. Rust's snapshot order is
/// hash-map order; here it is the order of the bucket constants below.
/// </para>
/// </remarks>
public static class SolverProfiling
{
    /// <summary>Image-side sorted edge angles + ratios (timed).</summary>
    public const string ImageEdges = "image_edges";

    /// <summary>Catalog-side sorted edge angles + ratios per surviving candidate (timed).</summary>
    public const string CatEdges = "cat_edges";

    /// <summary>Candidate pattern-key range enumeration + sort, per combination (timed).</summary>
    public const string KeyEnum = "key_enum";

    /// <summary>Wahba SVD rotation estimate (timed).</summary>
    public const string Svd = "svd";

    /// <summary>Verification cone query (timed).</summary>
    public const string VerifyQuery = "verify_query";

    /// <summary>Verification centroid↔catalog greedy matching (timed).</summary>
    public const string VerifyMatch = "verify_match";

    /// <summary>Full WCS refinement (counted, then timed).</summary>
    public const string WcsRefine = "wcs_refine";

    /// <summary>FOV values tried (count).</summary>
    public const string FovPass = "fov_pass";

    /// <summary>Image 4-star combinations enumerated (count).</summary>
    public const string Combos = "combos";

    /// <summary>Pattern-table entries whose 16-bit key hash matched (count).</summary>
    public const string Candidates = "candidates";

    /// <summary>Candidates that passed the edge-ratio check (count).</summary>
    public const string RatioPass = "ratio_pass";

    /// <summary>Catalog stars returned by the verification cone queries (count).</summary>
    public const string VerifyQueryStars = "verify_query_stars";

    /// <summary>WCS refinement outer iterations (count).</summary>
    public const string WcsOuter = "wcs_outer";

    /// <summary>WCS refinement inner least-squares iterations (count).</summary>
    public const string WcsInner = "wcs_inner";

    /// <summary>Re-association catalog cone query (timed).</summary>
    public const string WcsReassocQuery = "wcs_reassoc_query";

    /// <summary>Re-association projection of nearby catalog stars to pixels (timed).</summary>
    public const string WcsReassocProject = "wcs_reassoc_project";

    /// <summary>Re-association pixel-space greedy matching (timed).</summary>
    public const string WcsReassocMatch = "wcs_reassoc_match";

    /// <summary>Re-association cone queries (count).</summary>
    public const string WcsReassocCall = "wcs_reassoc_call";

    /// <summary>Catalog stars returned by the re-association queries (count).</summary>
    public const string WcsReassocStars = "wcs_reassoc_stars";

    /// <summary>Whether solves record profiling data. Process-wide; default false.</summary>
    public static bool Enabled
    {
        get => Profiling.Enabled;
        set => Profiling.Enabled = value;
    }

    /// <summary><c>snapshot</c>: the buckets recorded on the calling thread since its last <see cref="Reset"/>.</summary>
    public static SolverProfilingBucket[] Snapshot() => Profiling.Snapshot();

    /// <summary><c>reset</c>: clear the calling thread's accumulators.</summary>
    public static void Reset() => Profiling.Reset();

    internal static string BucketName(ProfileBucket bucket) => bucket switch
    {
        ProfileBucket.ImageEdges => ImageEdges,
        ProfileBucket.CatEdges => CatEdges,
        ProfileBucket.KeyEnum => KeyEnum,
        ProfileBucket.Svd => Svd,
        ProfileBucket.VerifyQuery => VerifyQuery,
        ProfileBucket.VerifyMatch => VerifyMatch,
        ProfileBucket.WcsRefine => WcsRefine,
        ProfileBucket.FovPass => FovPass,
        ProfileBucket.Combos => Combos,
        ProfileBucket.Candidates => Candidates,
        ProfileBucket.RatioPass => RatioPass,
        ProfileBucket.VerifyQueryStars => VerifyQueryStars,
        ProfileBucket.WcsOuter => WcsOuter,
        ProfileBucket.WcsInner => WcsInner,
        ProfileBucket.WcsReassocQuery => WcsReassocQuery,
        ProfileBucket.WcsReassocProject => WcsReassocProject,
        ProfileBucket.WcsReassocMatch => WcsReassocMatch,
        ProfileBucket.WcsReassocCall => WcsReassocCall,
        ProfileBucket.WcsReassocStars => WcsReassocStars,
        _ => throw new ArgumentOutOfRangeException(nameof(bucket)),
    };
}
