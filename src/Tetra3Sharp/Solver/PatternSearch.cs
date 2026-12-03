// Ported to C# from tetra3 0.14.0 (src/solver/pattern_search.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Lost-in-space hypothesis generation: the FOV sweep, cluster-buster thinning, the breadth-first
/// combination enumerator, pattern-key range enumeration and hash probing, the edge-ratio check, the
/// 4-star Wahba SVD, parity detection and the measured-FOV rebuild. Each candidate goes to an
/// <see cref="IHypothesisAcceptor"/>; the first accepted solution ends the search.
/// </summary>
internal ref struct PatternSearch
{
    /// <summary>Clock read interval in combinations (the overshoot past the deadline is ≤ 256 combinations).</summary>
    private const ulong ClockCheckInterval = 256;

    /// <summary>Per-dimension bin-span ceiling of the candidate-key enumeration.</summary>
    private const float MaxKeySpanBins = 16.0f;

    private readonly SolverDatabase _db;
    private readonly SolveConfig _config;
    private readonly ReadOnlySpan<Centroid> _centroids;
    private readonly ReadOnlySpan<int> _sortedIndices;
    private readonly StarVectors _starVectors;
    private readonly SolveClock _t0;
    private readonly PatternSearchScratch _s;

    /// <summary>
    /// Set up a search (<c>PatternSearch::new</c>): builds the FOV sweep. The caller guarantees more
    /// than <see cref="Pattern.PatternSize"/> centroids.
    /// </summary>
    public PatternSearch(
        SolverDatabase db,
        ReadOnlySpan<Centroid> centroids,
        ReadOnlySpan<int> sortedIndices,
        SolveConfig config,
        in StarVectors starVectors,
        SolveClock t0,
        PatternSearchScratch scratch)
    {
        _db = db;
        _config = config;
        _centroids = centroids;
        _sortedIndices = sortedIndices;
        _starVectors = starVectors;
        _t0 = t0;
        _s = scratch;
        BuildFovSweep(config.FovEstimateRad, config.FovMaxErrorRad, db.Props.PatternMaxError, Verify.DiagonalFactor(config), ref scratch.FovValues, out scratch.FovCount);
        ReserveKeys(db, config, scratch);
        PatternsChecked = 0;
    }

    /// <summary>Largest candidate-key list reserved up front (a looser match tolerance can still grow it).</summary>
    internal const int MaxReservedKeys = 1 << 14;

    /// <summary>
    /// Our own addition: sizes the candidate-key list before the search, so how many combinations
    /// a search reaches never changes its memory. Per dimension the key range spans at most
    /// <c>floor(2·err·bins) + 2</c> bins, and the list is at most the product over the five.
    /// </summary>
    private static void ReserveKeys(SolverDatabase db, SolveConfig config, PatternSearchScratch s)
    {
        double span = Math.Floor((2.0 * MatchTolerance(db, config) * db.Props.PatternBins * (1.0 + 1e-4)) + 1e-4) + 2.0;
        int keys = (int)Math.Min(Math.Pow(span, Pattern.NumEdgeRatios), MaxReservedKeys);
        ScratchArray.Ensure(ref s.Keys, keys);
        ScratchArray.Ensure(ref s.KeySortScratch, keys);
    }

    /// <summary>The edge-ratio tolerance of a pass: the configured one, floored at the database's quantization error and capped by the key-span ceiling.</summary>
    private static float MatchTolerance(SolverDatabase db, SolveConfig config)
    {
        float dbErr = db.Props.PatternMaxError;
        float pMaxErr = config.MatchMaxError is float userErr ? (userErr < dbErr ? dbErr : userErr) : dbErr;
        float errCeiling = RustMath.Max(MaxKeySpanBins / (2.0f * (float)db.Props.PatternBins), dbErr);
        return pMaxErr > errCeiling ? errCeiling : pMaxErr;
    }

    /// <summary>Image patterns enumerated so far, summed over the FOV sweep.</summary>
    public ulong PatternsChecked { get; private set; }

    /// <summary>
    /// <c>run</c>: sweep the FOV values, enumerate patterns and hand every ratio-passing candidate to
    /// <paramref name="acceptor"/>. Returns true when a candidate was accepted; otherwise
    /// <paramref name="status"/> is the failure of the exhausted search (<c>Timeout</c> if a budget
    /// tripped first).
    /// </summary>
    public bool Run<TAcceptor>(TAcceptor acceptor, out SolveStatus status)
        where TAcceptor : IHypothesisAcceptor
    {
        if (Log.For(LogLevel.Debug) is { } log)
        {
            ReadOnlySpan<float> fovs = _s.FovValues.AsSpan(0, _s.FovCount);
            float lo = 0.0f, hi = 0.0f;
            if (!fovs.IsEmpty)
            {
                lo = hi = fovs[0];
                for (int i = 1; i < fovs.Length; i++)
                {
                    lo = RustMath.Min(lo, fovs[i]);
                    hi = RustMath.Max(hi, fovs[i]);
                }
            }
            Log.FovSweep(log, fovs.Length, RustMath.ToDegrees(lo), RustMath.ToDegrees(hi));
        }

        SolveStatus lastStatus = SolveStatus.NoMatch;
        for (int i = 0; i < _s.FovCount; i++)
        {
            float fovTry = _s.FovValues[i];
            // Check search budgets (wall-clock and pattern count).
            if (_config.SolveTimeoutMs is ulong t && _t0.ElapsedMs() > (float)t)
            {
                status = SolveStatus.Timeout;
                return false;
            }
            if (_config.MaxPatternsChecked is ulong max && PatternsChecked >= max)
            {
                status = SolveStatus.Timeout;
                return false;
            }
            if (Log.For(LogLevel.Debug) is { } fovLog) Log.TryingFov(fovLog, RustMath.ToDegrees(fovTry));
            if (PassAtFov(fovTry, acceptor, out SolveStatus passStatus))
            {
                status = default;
                return true;
            }
            // TooFew here means thinning left fewer than 4 pattern centroids at this FOV; a different
            // FOV in the sweep may still succeed — keep going.
            lastStatus = passStatus;
        }
        status = lastStatus;
        return false;
    }

    /// <summary><c>pass_at_fov</c>: one pass of the pattern search at a specific FOV value.</summary>
    private bool PassAtFov<TAcceptor>(float fovEstimate, TAcceptor acceptor, out SolveStatus status)
        where TAcceptor : IHypothesisAcceptor
    {
        SolveConfig config = _config;
        ReadOnlySpan<Centroid> centroids = _centroids;
        ReadOnlySpan<int> sortedIndices = _sortedIndices;
        PatternSearchScratch s = _s;

        Profiling.Count(ProfileBucket.FovPass, 1);

        // True pinhole pixel scale from the sweep's FOV value.
        float pixelScale = config.ImageWidth > 0 && fovEstimate > 0.0f
            ? (float)FovMath.PixelScaleFromFov(config.ImageWidth, fovEstimate)
            : 0.0f;

        int numCentroids = sortedIndices.Length;

        // ── Unit vectors in the camera frame (distortion already removed by preprocess) ──
        Span<Vec3f> centroidVectors = ScratchArray.Ensure(ref s.CentroidVectors, numCentroids).AsSpan(0, numCentroids);
        Preprocess.CentroidUnitVectors(centroids, sortedIndices, pixelScale, 1.0f, centroidVectors);

        // Lazily-created x-flipped copy for parity-flipped images, cached for this pass.
        bool flippedBuilt = false;
        Vec3f[] flipped = ScratchArray.Ensure(ref s.Flipped, numCentroids);
        Vec3f[] rebuilt = ScratchArray.Ensure(ref s.Rebuilt, numCentroids);

        // ── Cluster-buster thinning ──
        uint verificationStars = _db.Props.VerificationStarsPerFov;
        float separation = SolverDatabase.SeparationForDensity(fovEstimate, verificationStars);
        float cosSep = MathF.Cos(separation);

        Span<bool> keep = ScratchArray.Ensure(ref s.Keep, numCentroids).AsSpan(0, numCentroids);
        keep.Clear();
        for (int i = 0; i < numCentroids; i++)
        {
            Vec3f vi = centroidVectors[i];
            bool occupied = false;
            for (int j = 0; j < i; j++)
            {
                if (keep[j])
                {
                    Vec3f vj = centroidVectors[j];
                    float dot = (vi.X * vj.X) + (vi.Y * vj.Y) + (vi.Z * vj.Z);
                    if (dot > cosSep)
                    {
                        occupied = true;
                        break;
                    }
                }
            }
            if (!occupied) keep[i] = true;
        }

        int[] patternInds = ScratchArray.Ensure(ref s.PatternInds, numCentroids);
        int numAfterThinning = 0;
        for (int i = 0; i < numCentroids; i++)
        {
            if (keep[i]) patternInds[numAfterThinning++] = i;
        }
        // Only the brightest `pattern_checking_stars` survivors form patterns (ascending rank, so truncation keeps the brightest).
        int numPatternCentroids = (int)Math.Min((uint)numAfterThinning, config.PatternCheckingStars);
        if (Log.For(LogLevel.Debug) is { } log) Log.PatternCentroids(log, numCentroids, numAfterThinning, numPatternCentroids);
        if (numPatternCentroids < Pattern.PatternSize)
        {
            status = SolveStatus.TooFew;
            return false;
        }

        // ── Solver parameters ──
        uint pBins = _db.Props.PatternBins;
        // A tolerance below the database's quantization error cannot work: floored there, and
        // capped so the per-dimension bin span of the key enumeration stays bounded.
        float pMaxErr = MatchTolerance(_db, config);
        if (Log.For(LogLevel.Debug) is { } tolLog) LogMatchTolerance(tolLog, _db, config);
        ulong? timeoutMs = config.SolveTimeoutMs;
        ulong? maxPatterns = config.MaxPatternsChecked;

        // Guard against a corrupt or placeholder database (an empty table would divide by zero below).
        PatternCatalog catalog = _db.PatternCatalog;
        ulong tableLen = (ulong)catalog.Length;
        if (tableLen == 0 || _db.Props.NumPatterns == 0)
        {
            status = SolveStatus.NoMatch;
            return false;
        }

        if (Log.For(LogLevel.Debug) is { } checkLog)
        {
            Log.CheckingPatterns(checkLog, numPatternCentroids, Pattern.PatternSize, NChooseK((ulong)numPatternCentroids, Pattern.PatternSize));
        }

        // ── Main solve loop ──
        status = SolveStatus.NoMatch;
        float binsF = pBins;
        Span<int> combo = stackalloc int[Pattern.PatternSize];
        Span<Vec3f> imageVecs = stackalloc Vec3f[Pattern.PatternSize];
        Span<Vec3f> catVecs = stackalloc Vec3f[Pattern.PatternSize];
        Span<Vec3f> patVecs = stackalloc Vec3f[Pattern.PatternSize];
        Span<int> imgOrder = stackalloc int[Pattern.PatternSize];
        Span<float> edgeAngles = stackalloc float[Pattern.NumEdges];
        Span<float> imageRatios = stackalloc float[Pattern.NumEdgeRatios];
        Span<float> catEdges = stackalloc float[Pattern.NumEdges];
        Span<float> catRatios = stackalloc float[Pattern.NumEdgeRatios];
        Span<float> ratioMin = stackalloc float[Pattern.NumEdgeRatios];
        Span<float> ratioMax = stackalloc float[Pattern.NumEdgeRatios];
        Span<uint> imageKey = stackalloc uint[Pattern.NumEdgeRatios];
        Span<uint> keyMin = stackalloc uint[Pattern.NumEdgeRatios];
        Span<uint> keyMax = stackalloc uint[Pattern.NumEdgeRatios];

        BreadthFirstCombinations combos = s.Combos;
        combos.Reset(patternInds.AsSpan(0, numPatternCentroids));
        while (combos.MoveNext(combo))
        {
            // Check search budgets; the clock is sampled every 256 combinations.
            if (timeoutMs is ulong t && PatternsChecked % ClockCheckInterval == 0 && _t0.ElapsedMs() > (float)t)
            {
                if (Log.For(LogLevel.Debug) is { } timeoutLog) Log.SearchTimeout(timeoutLog, _t0.ElapsedMs(), PatternsChecked);
                status = SolveStatus.Timeout;
                break;
            }
            if (maxPatterns is ulong max && PatternsChecked >= max)
            {
                if (Log.For(LogLevel.Debug) is { } budgetLog) Log.PatternBudgetExhausted(budgetLog, PatternsChecked, _t0.ElapsedMs());
                status = SolveStatus.Timeout;
                break;
            }
            PatternsChecked++;

            for (int k = 0; k < Pattern.PatternSize; k++) imageVecs[k] = centroidVectors[combo[k]];
            Profiling.Count(ProfileBucket.Combos, 1);

            // Edge angles and ratios.
            long edgesT0 = Profiling.Start();
            Pattern.ComputeSortedEdgeAngles(imageVecs, edgeAngles);
            Pattern.ComputeEdgeRatios(edgeAngles, imageRatios);
            Profiling.Stop(ProfileBucket.ImageEdges, edgesT0);
            float imageLargestEdge = edgeAngles[Pattern.NumEdges - 1];

            // Broadened range for the pattern key lookup.
            for (int i = 0; i < Pattern.NumEdgeRatios; i++)
            {
                ratioMin[i] = imageRatios[i] - pMaxErr;
                ratioMax[i] = imageRatios[i] + pMaxErr;
            }
            Pattern.ComputePatternKey(imageRatios, pBins, imageKey);
            for (int i = 0; i < Pattern.NumEdgeRatios; i++)
            {
                keyMin[i] = RustMath.ToU32Sat(RustMath.Max(ratioMin[i] * binsF, 0.0f));
                keyMax[i] = RustMath.ToU32Sat(RustMath.Min(ratioMax[i] * binsF, binsF));
            }

            // Candidate keys, sorted by distance from the image key (stable tie-break).
            long keysT0 = Profiling.Start();
            int nKeys = EnumerateKeyRange(keyMin, keyMax, imageKey, ref s.Keys);
            Span<KeyEntry> keys = s.Keys.AsSpan(0, nKeys);
            StableSort.Sort(keys, ScratchArray.Ensure(ref s.KeySortScratch, nKeys), default(ByDist));
            Profiling.Stop(ProfileBucket.KeyEnum, keysT0);

            // Try each candidate pattern key.
            for (int ki = 0; ki < nKeys; ki++)
            {
                ulong pkeyHash = Pattern.ComputePatternKeyHash(keys[ki].Key, pBins);
                ulong hidx = Pattern.HashToIndex(pkeyHash, tableLen);
                // Pre-filter by the 16-bit key hash (of the un-multiplied hash).
                ushort keyHash16 = (ushort)(pkeyHash & 0xFFFF);

                // Walk the hash chain (quadratic probing); the table_len cap only bounds a corrupt table.
                for (ulong c = 0; c < tableLen; c++)
                {
                    int tidx = (int)(unchecked(hidx + (c * c)) % tableLen);
                    if (!catalog.TryGet(tidx, out PatternEntry entry)) break; // end of chain
                    if (entry.KeyHash != keyHash16) continue;
                    Profiling.Count(ProfileBucket.Candidates, 1);

                    // FOV consistency check against the stored largest edge.
                    if (config.FovMaxErrorRad is float fovErr)
                    {
                        float impliedFov = entry.LargestEdge / imageLargestEdge * fovEstimate;
                        if (MathF.Abs(impliedFov - fovEstimate) > fovErr) continue;
                    }

                    // Full edge-ratio comparison.
                    for (int k = 0; k < Pattern.PatternSize; k++) catVecs[k] = _starVectors.Get((int)entry.StarIndex(k));
                    long catT0 = Profiling.Start();
                    Pattern.ComputeSortedEdgeAngles(catVecs, catEdges);
                    Pattern.ComputeEdgeRatios(catEdges, catRatios);
                    Profiling.Stop(ProfileBucket.CatEdges, catT0);
                    float catLargestEdge = catEdges[Pattern.NumEdges - 1];

                    bool ratiosOk = true;
                    for (int i = 0; i < Pattern.NumEdgeRatios; i++)
                    {
                        if (!(catRatios[i] > ratioMin[i] && catRatios[i] < ratioMax[i]))
                        {
                            ratiosOk = false;
                            break;
                        }
                    }
                    if (!ratiosOk) continue;

                    // ── Estimate rotation via SVD ──
                    float fov = catLargestEdge / imageLargestEdge * fovEstimate;
                    if (!(float.IsFinite(fov) && fov > 0.0f && fov < MathF.PI)) continue;

                    // Rebuild vectors at the measured scale when the sweep value is meaningfully off.
                    float scaleMismatch = MathF.Abs((fov / fovEstimate) - 1.0f);
                    bool rebuild = scaleMismatch > 0.25f * config.MatchRadius;
                    float psMeas;
                    if (rebuild)
                    {
                        psMeas = (float)FovMath.PixelScaleFromFov(config.ImageWidth, fov);
                        for (int k = 0; k < Pattern.PatternSize; k++)
                        {
                            patVecs[k] = Preprocess.UnitVectorFromPixels(centroids[sortedIndices[combo[k]]], psMeas, 1.0f);
                        }
                    }
                    else
                    {
                        imageVecs.CopyTo(patVecs);
                        psMeas = pixelScale;
                    }

                    // Canonical ordering of the image pattern; the catalog pattern is pre-sorted.
                    for (int k = 0; k < Pattern.PatternSize; k++) imgOrder[k] = k;
                    unsafe
                    {
                        fixed (Vec3f* pv = patVecs)
                        {
                            Pattern.SortPatternByCentroidDistance(imgOrder, new SpanVectorSourceI32(pv, patVecs.Length));
                        }
                    }

                    Profiling.Count(ProfileBucket.RatioPass, 1);

                    // SVD rotation (camera_vec ≈ R·icrs_vec); a degenerate cross-covariance skips the candidate.
                    long svdT0 = Profiling.Start();
                    Mat3d h = Mat3d.Zero;
                    for (int k = 0; k < Pattern.PatternSize; k++)
                    {
                        h = Wahba.Accumulate(h, patVecs[imgOrder[k]], catVecs[k]);
                    }
                    bool svdOk = Wahba.TryRotation(h, out Mat3f rotation);
                    Profiling.Stop(ProfileBucket.Svd, svdT0);
                    if (!svdOk) continue;

                    // Parity from the determinant: negate row 0 instead of a second SVD (R' = D·R).
                    bool parityFlip = false;
                    if (rotation.Det() < 0.0f)
                    {
                        rotation = new Mat3f(
                            -rotation.M00, -rotation.M01, -rotation.M02,
                            rotation.M10, rotation.M11, rotation.M12,
                            rotation.M20, rotation.M21, rotation.M22);
                        parityFlip = true;
                    }

                    ReadOnlySpan<Vec3f> working;
                    if (rebuild)
                    {
                        float sign = parityFlip ? -1.0f : 1.0f;
                        Span<Vec3f> rb = rebuilt.AsSpan(0, numCentroids);
                        Preprocess.CentroidUnitVectors(centroids, sortedIndices, psMeas, sign, rb);
                        working = rb;
                    }
                    else if (parityFlip)
                    {
                        if (!flippedBuilt)
                        {
                            for (int i = 0; i < numCentroids; i++)
                            {
                                Vec3f v = centroidVectors[i];
                                flipped[i] = new Vec3f(-v.X, v.Y, v.Z);
                            }
                            flippedBuilt = true;
                        }
                        working = flipped.AsSpan(0, numCentroids);
                    }
                    else
                    {
                        working = centroidVectors;
                    }

                    // ── Hand the hypothesis to the acceptance stage ──
                    var hypothesis = new Hypothesis
                    {
                        Rotation = rotation,
                        Fov = fov,
                        Vectors = new CentroidVectors(psMeas, parityFlip, working),
                        Pattern = combo,
                    };
                    if (acceptor.TryAccept(in hypothesis))
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    /// <summary>The two <c>match_max_error</c> debug messages of <c>pass_at_fov</c> (the floor, then the ceiling).</summary>
    private static void LogMatchTolerance(ILogger log, SolverDatabase db, SolveConfig config)
    {
        float dbErr = db.Props.PatternMaxError;
        if (config.MatchMaxError is float userErr && userErr < dbErr) Log.MatchMaxErrorBelowDatabase(log, userErr, dbErr);
        float pMaxErr = config.MatchMaxError is float u ? (u < dbErr ? dbErr : u) : dbErr;
        uint pBins = db.Props.PatternBins;
        float errCeiling = RustMath.Max(MaxKeySpanBins / (2.0f * (float)pBins), dbErr);
        if (pMaxErr > errCeiling) Log.MatchMaxErrorClamped(log, pMaxErr, errCeiling, pBins);
    }

    /// <summary><c>n_choose_k</c>: C(n, k), saturating (it only feeds a debug message).</summary>
    internal static ulong NChooseK(ulong n, ulong k)
    {
        if (k > n) return 0;
        ulong result = 1;
        for (ulong i = 0; i < k; i++)
        {
            ulong prod = Math.BigMul(result, n - i, out ulong low) == 0 ? low : ulong.MaxValue;
            result = prod / (i + 1);
        }
        return result;
    }

    /// <summary>
    /// <c>build_fov_sweep</c>: FOV values to try — the estimate first, then spiralling outward with
    /// a step sized so the second-order ratio drift at the midpoint stays within the database's
    /// quantization tolerance. NaN or non-positive errors give the estimate alone.
    /// </summary>
    internal static void BuildFovSweep(float fovEstimate, float? fovMaxError, float patternMaxError, float diagFactor, ref float[] values, out int count)
    {
        count = 0;
        Push(ref values, ref count, fovEstimate);
        if (fovMaxError is float maxErrorIn && maxErrorIn > 0.0f)
        {
            // FOV values at or beyond π are meaningless: clamp an infinite/huge error.
            float maxError = RustMath.Min(maxErrorIn, MathF.PI);
            // Half-diagonal angle at the estimated FOV (fov is width-referenced).
            double thetaHd = Math.Atan(Math.Tan((double)fovEstimate / 2.0) * (double)diagFactor);
            double curvature = RustMath.Max(thetaHd * thetaHd / 3.0, 1e-12);
            double stepRel = (double)patternMaxError / curvature;
            float step = RustMath.Max((float)(stepRel * (double)fovEstimate), RustMath.ToRadians(0.001f));
            float offset = step;
            while (offset <= maxError && fovEstimate + offset < MathF.PI)
            {
                Push(ref values, ref count, fovEstimate + offset);
                if (fovEstimate - offset > 0.0f) Push(ref values, ref count, fovEstimate - offset);
                float next = offset + step;
                if (next <= offset) break; // f32 saturation: adding `step` no longer changes `offset`
                offset = next;
            }
        }

        static void Push(ref float[] v, ref int n, float x)
        {
            ScratchArray.EnsureKeep(ref v, n + 1, n);
            v[n++] = x;
        }
    }

    /// <summary>
    /// <c>enumerate_key_range</c>: the monotone non-decreasing tuples of the Cartesian product
    /// <c>[key_min, key_max]⁵</c>, in lexicographic order, each tagged with its distance² from
    /// <paramref name="center"/> (i32 squares summed as u32). Grows <paramref name="output"/> as needed
    /// and returns the count.
    /// </summary>
    internal static int EnumerateKeyRange(ReadOnlySpan<uint> keyMin, ReadOnlySpan<uint> keyMax, ReadOnlySpan<uint> center, ref KeyEntry[] output)
    {
        Key5 current = default;
        int count = 0;
        Recurse(keyMin, keyMax, center, 0, ref current, ref output, ref count);
        return count;
    }

    private static void Recurse(
        ReadOnlySpan<uint> keyMin,
        ReadOnlySpan<uint> keyMax,
        ReadOnlySpan<uint> center,
        int dim,
        ref Key5 current,
        ref KeyEntry[] output,
        ref int count)
    {
        if (dim == Pattern.NumEdgeRatios)
        {
            uint distSq = 0;
            for (int i = 0; i < Pattern.NumEdgeRatios; i++)
            {
                int d = (int)current[i] - (int)center[i];
                distSq = unchecked(distSq + (uint)(d * d));
            }
            ScratchArray.EnsureKeep(ref output, count + 1, count);
            output[count].Dist = distSq;
            output[count].Key = current;
            count++;
            return;
        }
        // Monotone pruning: this dimension can never be below the previous one in a stored key.
        uint lo = dim > 0 ? Math.Max(keyMin[dim], current[dim - 1]) : keyMin[dim];
        for (ulong v = lo; v <= keyMax[dim]; v++)
        {
            current[dim] = (uint)v;
            Recurse(keyMin, keyMax, center, dim + 1, ref current, ref output, ref count);
        }
    }

    /// <summary>The key-list order: dist² only (stable, so ties keep the lexicographic emission order).</summary>
    private readonly struct ByDist : IComparer<KeyEntry>
    {
        public int Compare(KeyEntry x, KeyEntry y) => x.Dist.CompareTo(y.Dist);
    }
}
