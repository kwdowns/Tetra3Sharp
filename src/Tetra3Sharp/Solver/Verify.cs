// Ported to C# from tetra3 0.14.0 (src/solver/verify.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Attitude verification: project nearby catalog stars through a candidate rotation, match them to
/// image centroids, and score the field with a per-star likelihood ratio against a measured-density
/// coincidence model (tetra3's module docs give the statistic: <c>1/Λ</c> is a valid p-value).
/// </summary>
internal static class Verify
{
    /// <summary>Coarse-stage σ as a fraction of the search radius.</summary>
    private const float CoarseSigmaDivisor = 2.5f;

    /// <summary>Matching cutoff in units of σ for the refined stage.</summary>
    private const float SigmaCutoff = 5.0f;

    /// <summary>Bounds on the estimated catalog-star fractions.</summary>
    private const double QMin = 0.05;
    private const double QMax = 0.95;

    /// <summary><c>f64::MIN_POSITIVE</c> (not <see cref="double.Epsilon"/>).</summary>
    private const double F64MinPositive = 2.2250738585072014e-308;

    /// <summary>
    /// <c>log_add_exp</c>: <c>ln(exp(a) + exp(b))</c> without overflow; the smaller term is dropped
    /// when the gap exceeds 37.
    /// </summary>
    internal static double LogAddExp(double a, double b)
    {
        (double hi, double lo) = a >= b ? (a, b) : (b, a);
        if (hi - lo > 37.0) return hi;
        return hi + LnOnePlus(Math.Exp(lo - hi));
    }

    /// <summary>
    /// <c>f64::ln_1p</c>. .NET's <see cref="double.LogP1"/> is <c>Log(x + 1)</c>; this is the
    /// classic accurate form <c>log(u)·x/(u − 1)</c> with <c>u = 1 + x</c> (a few ulps, not the libm
    /// bits; the argument here lies in (e⁻³⁷, 1], so the difference in Λ is ≲ 1e-16 absolute).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static double LnOnePlus(double x)
    {
        double u = 1.0 + x;
        return u == 1.0 ? x : Math.Log(u) * x / (u - 1.0);
    }

    /// <summary>
    /// <c>diagonal_factor</c>: ratio of the image diagonal to its width, floored at 1.42 (f32).
    /// </summary>
    public static float DiagonalFactor(SolveConfig config)
    {
        float aspect = (float)config.ImageHeight / (float)Math.Max(config.ImageWidth, 1u);
        return RustMath.Max(MathF.Sqrt(1.0f + (aspect * aspect)), 1.42f);
    }

    /// <summary>
    /// <c>verify_attitude</c>: project the catalog stars in the diagonal-FOV cone through
    /// <paramref name="rotation"/>, greedily match them to the brightest
    /// <paramref name="matchCentroidCount"/> vectors, and return the false-positive bound <c>1/Λ</c>.
    /// The matches <c>(centroid_local_idx, catalog_star_idx)</c> are written to
    /// <paramref name="matchesOut"/>. <paramref name="exclude"/> holds the local (brightness-rank)
    /// indices of the hypothesis-forming centroids, which are left out of the statistic.
    /// </summary>
    public static double VerifyAttitude(
        SolverDatabase db,
        in Mat3f rotation,
        in CentroidVectors vectors,
        int matchCentroidCount,
        float fov,
        SolveConfig config,
        in StarVectors starVectors,
        ReadOnlySpan<int> exclude,
        ReadOnlySpan<float> sigmaPx,
        VerifyStage stage,
        VerifyScratch s,
        ScratchList<MatchPair> matchesOut)
    {
        float fovDiagonal = fov * DiagonalFactor(config);
        float searchRadius = config.MatchRadius * fov;
        float sigmaRad, matchRadiusRad;
        if (stage.IsRefined)
        {
            sigmaRad = stage.SigmaRad;
            matchRadiusRad = RustMath.Min(SigmaCutoff * stage.SigmaRad, searchRadius);
        }
        else
        {
            sigmaRad = searchRadius / CoarseSigmaDivisor;
            matchRadiusRad = searchRadius;
        }

        // Find catalog stars within the diagonal FOV (raw vectors: the candidate set is unchanged by aberration).
        Vec3f imageCenterIcrs = rotation.Transpose() * new Vec3f(0.0f, 0.0f, 1.0f);
        long queryT0 = Profiling.Start();
        db.StarCatalog.QueryIndicesFromUvecCached(imageCenterIcrs, fovDiagonal / 2.0f, db.StarVectors, s.Nearby);
        Profiling.Stop(ProfileBucket.VerifyQuery, queryT0);
        Profiling.Count(ProfileBucket.VerifyQueryStars, (ulong)s.Nearby.Count);

        // Project catalog stars to the camera frame; keep stars in front (z > 0), at most 2x the
        // number of image centroids (like tetra3, which truncates afterwards: the same first ones).
        ScratchList<Predicted<float>> projected = s.Projected;
        projected.Clear();
        int maxProjected = 2 * matchCentroidCount;
        foreach (int catIdx in s.Nearby.AsSpan())
        {
            if (projected.Count >= maxProjected) break;
            Vec3f camV = rotation * starVectors.Get(catIdx);
            if (camV.Z > 0.0f) projected.Add(new Predicted<float>(catIdx, camV.X / camV.Z, camV.Y / camV.Z));
        }

        // Match image centroids to projected catalog stars.
        int nTested = Math.Min(matchCentroidCount, vectors.Data.Length);
        long matchT0 = Profiling.Start();
        FindCentroidMatches(vectors.Data[..nTested], projected.Span, matchRadiusRad, s, matchesOut);
        Profiling.Stop(ProfileBucket.VerifyMatch, matchT0);

        // ── Coincidence model (measured prediction density) ──
        double halfX = Math.Tan((double)fov / 2.0);
        double halfY = halfX * ((double)config.ImageHeight / (double)Math.Max(config.ImageWidth, 1u));
        double margin = matchRadiusRad;
        int nIn = 0;
        foreach (ref readonly Predicted<float> p in projected.Span)
        {
            if (Math.Abs((double)p.X) <= halfX + margin && Math.Abs((double)p.Y) <= halfY + margin) nIn++;
        }
        double regionArea = (2.0 * (halfX + margin)) * (2.0 * (halfY + margin));
        if (nIn == 0 || nTested == 0)
        {
            return 1.0; // nothing to test against: no evidence either way
        }

        // ── Per-star likelihood ratio ──
        // Squared match distance per tested centroid; NaN = unmatched.
        Span<float> r2Of = ScratchArray.Ensure(ref s.R2Of, nTested).AsSpan(0, nTested);
        r2Of.Fill(float.NaN);
        ReadOnlySpan<MatchPair> matches = matchesOut.Span;
        ReadOnlySpan<float> d2 = s.Match.MatchedD2;
        for (int k = 0; k < matches.Length; k++)
        {
            int pt = matches[k].Point;
            if (pt < nTested) r2Of[pt] = d2[k];
        }
        double ps = FovMath.PixelScaleFromFov(config.ImageWidth, fov);
        double sigma2Stage = (double)sigmaRad * (double)sigmaRad;
        double lnSigma2Stage = Math.Log(sigma2Stage);
        // ln(A / (n · 2π)); per-star ln G = this − ln σᵢ².
        double lnAOverN2Pi = Math.Log(regionArea / ((double)nIn * 2.0 * Math.PI));

        // Brightness classes: rank < n_in ("bright") and the faint remainder.
        int n0 = 0, n1 = 0, m0 = 0, m1 = 0;
        for (int i = 0; i < nTested; i++)
        {
            if (exclude.Contains(i)) continue;
            bool faint = i >= nIn;
            if (faint) n1++;
            else n0++;
            if (float.IsFinite(r2Of[i]))
            {
                if (faint) m1++;
                else m0++;
            }
        }
        double q0 = n0 == 0 ? 0.0 : Math.Clamp((double)m0 / (double)n0, QMin, QMax);
        double q1 = n1 == 0 ? 0.0 : Math.Clamp((double)m1 / (double)n1, QMin, QMax);
        double lnQ0 = Math.Log(q0), lnQ1 = Math.Log(q1);
        double ln1mQ0 = Math.Log(1.0 - q0), ln1mQ1 = Math.Log(1.0 - q1);

        double logLambda = 0.0;
        for (int i = 0; i < nTested; i++)
        {
            if (exclude.Contains(i)) continue;
            bool faint = i >= nIn;
            double lnUnmatched = faint ? ln1mQ1 : ln1mQ0;
            float r2 = r2Of[i];
            if (float.IsFinite(r2))
            {
                double sPx = i < sigmaPx.Length ? sigmaPx[i] : 0.0;
                double sigma2, lnSigma2;
                if (sPx > 0.0)
                {
                    sigma2 = sigma2Stage + ((sPx * ps) * (sPx * ps));
                    lnSigma2 = Math.Log(sigma2);
                }
                else
                {
                    sigma2 = sigma2Stage;
                    lnSigma2 = lnSigma2Stage;
                }
                double lnMatched = (faint ? lnQ1 : lnQ0) + lnAOverN2Pi - lnSigma2 - (0.5 * (double)r2 / sigma2);
                logLambda += LogAddExp(lnMatched, lnUnmatched);
            }
            else
            {
                logLambda += lnUnmatched;
            }
        }
        // BIC penalty for the fitted catalog fractions.
        double nUsed = Math.Max(n0 + n1, 1);
        double nFitted = (n0 > 0 ? 1 : 0) + (n1 > 0 ? 1 : 0);
        logLambda -= 0.5 * Math.Log(nUsed) * nFitted;

        return logLambda <= 0.0 ? 1.0 : RustMath.Max(Math.Exp(-logLambda), F64MinPositive);
    }

    /// <summary>
    /// <c>find_centroid_matches</c>: project each centroid vector to camera-plane angles
    /// (<c>(v0/v2, v1/v2)</c>, or <c>f32::MAX</c> twice behind the camera) and greedily match them to
    /// <paramref name="catalogPositions"/> within <paramref name="matchRadius"/>.
    /// </summary>
    internal static void FindCentroidMatches(
        ReadOnlySpan<Vec3f> centroidVectors,
        ReadOnlySpan<Predicted<float>> catalogPositions,
        float matchRadius,
        VerifyScratch s,
        ScratchList<MatchPair> matchesOut)
    {
        int n = centroidVectors.Length;
        Span<(float X, float Y)> xy = ScratchArray.Ensure(ref s.CentroidXy, n).AsSpan(0, n);
        for (int i = 0; i < n; i++)
        {
            Vec3f v = centroidVectors[i];
            xy[i] = v.Z > 0.0f ? (v.X / v.Z, v.Y / v.Z) : (float.MaxValue, float.MaxValue);
        }
        ReadOnlySpan<MatchPair> m = Matching.GreedyUniqueMatches<float>(xy, n, catalogPositions, matchRadius * matchRadius, s.Match);
        matchesOut.CopyFrom(m);
    }
}
