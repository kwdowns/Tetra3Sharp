// Ported to C# from tetra3 0.14.0 (src/solver/solve.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Plate solving driver and tail (<c>solve.rs</c>): preprocess, hypothesis search, verification,
/// constrained WCS refinement and <see cref="Solution"/> assembly.
/// </summary>
internal static class Solve
{
    /// <summary>Floor on the refined-stage verification σ, in pixels.</summary>
    internal const float RefinedSigmaFloorPx = 0.5f;

    /// <summary>
    /// <c>solve_from_centroids</c>: solve for the camera attitude from image centroids (pixels,
    /// centre origin, +X right, +Y down; <c>mass</c> brighter = higher). Lost-in-space needs at least
    /// 5 finite centroids. All working memory comes from <paramref name="scratch"/>; the returned
    /// solution is <c>scratch.Solution</c>, valid until the next solve with that scratch.
    /// </summary>
    public static SolveResult SolveFromCentroids(SolverDatabase db, ReadOnlySpan<Centroid> centroids, SolveConfig config, SolveScratch scratch)
    {
        SolveClock t0 = SolveClock.Now();
        scratch.LastPatternsChecked = 0;
        scratch.LastCandidatesTested = 0;
        scratch.Search.FovCount = 0;

        // An invalid config fails fast with InvalidConfig instead of burning the full search.
        if (!config.TryValidate(out string? configError))
        {
            if (Log.For(LogLevel.Warning) is { } log) Log.InvalidSolveConfig(log, configError);
            return Failure(SolveStatus.InvalidConfig, t0);
        }
        CameraModel cam = config.CameraModel;

        // Catalog vectors for this solve, aberration-corrected on access when a velocity is set.
        StarVectors starVecs = StarVectors.WithObserverVelocity(db.StarVectors, config.ObserverVelocityKmS);

        int nInput = centroids.Length;
        Centroid[] working = ScratchArray.Ensure(ref scratch.Working, nInput);
        int[] origIndices = ScratchArray.Ensure(ref scratch.OrigIndices, nInput);
        int n = Preprocess.Run(centroids, cam, working, origIndices);
        scratch.ReserveForSolve(db, config, working.AsSpan(0, n));

        // ── Tracking-mode shortcut: with a hint, try direct correspondence first ──
        if (config.AttitudeHint is QuaternionF hint)
        {
            if (Track.SolveWithHint(db, working.AsSpan(0, n), starVecs, config, hint, t0, scratch, out SolveStatus trackStatus))
            {
                Solution tracked = scratch.Solution;
                RemapMatchedIndices(tracked, origIndices);
                if (Log.For(LogLevel.Debug) is { } log) Log.HintedSolveSucceeded(log, tracked.SolveTimeMs, tracked.NumMatches);
                return new SolveResult(tracked, default, tracked.SolveTimeMs);
            }
            // strict_hint: no fall-back to lost-in-space.
            if (config.StrictHint)
            {
                if (Log.For(LogLevel.Debug) is { } strictLog) Log.HintedSolveFailedStrict(strictLog);
                return Failure(trackStatus, t0);
            }
            if (Log.For(LogLevel.Debug) is { } fallbackLog) Log.HintedSolveFallback(fallbackLog);
        }

        // LIS needs at least PATTERN_SIZE + 1 centroids (the 4 pattern stars are excluded from the statistic).
        if (n <= Pattern.PatternSize) return Failure(SolveStatus.TooFew, t0);

        ReadOnlySpan<Centroid> workingSpan = working.AsSpan(0, n);
        Span<int> sorted = ScratchArray.Ensure(ref scratch.Sorted, n).AsSpan(0, n);
        Preprocess.SortIndicesByBrightness(
            workingSpan, sorted, ScratchArray.Ensure(ref scratch.SortKeys, n), ScratchArray.Ensure(ref scratch.SortScratch, n));
        // Trim the verification set to the database's per-FOV star budget.
        int matchCentroidCount = (int)Math.Min((uint)n, db.Props.VerificationStarsPerFov);
        Preprocess.CentroidSigmaPx(workingSpan, sorted, ScratchArray.Ensure(ref scratch.SigmaPx, n));

        LisAcceptor acceptor = scratch.Acceptor;
        acceptor.Reset(db, config, scratch, starVecs, n, matchCentroidCount, t0);
        var search = new PatternSearch(db, workingSpan, sorted, config, starVecs, t0, scratch.Search);
        bool found = search.Run(acceptor, out SolveStatus status);
        scratch.LastPatternsChecked = search.PatternsChecked;
        scratch.LastCandidatesTested = acceptor.CandidatesTested;
        if (!found) return Failure(status, t0);

        Solution solution = scratch.Solution;
        RemapMatchedIndices(solution, origIndices);
        return new SolveResult(solution, default, solution.SolveTimeMs);
    }

    /// <summary>
    /// Our own addition: an upper bound on the radius of any catalog cone this configuration can
    /// query, for sizing the cone buffers before the search. Tracking queries around the hint
    /// (half the diagonal FOV plus the hint uncertainty and two pixels), verification half the
    /// diagonal of the candidate FOV, and refinement 1.5 times the farthest centroid at the locked
    /// pixel scale plus two match radii. A lost-in-space candidate FOV lies within twice the
    /// configured FOV error of the estimate (the sweep plus the per-pattern check; 5% margin for
    /// the measured-scale rebuild), or anywhere below π when no error is configured. Centroids
    /// count at least as far out as the image corners.
    /// </summary>
    internal static double MaxConeRadius(SolveConfig config, ReadOnlySpan<Centroid> centroids)
    {
        double diag = Verify.DiagonalFactor(config);
        double fovEst = config.FovEstimateRad;
        double w = config.ImageWidth;
        double h = config.ImageHeight;
        double maxDist = 0.5 * Math.Sqrt((w * w) + (h * h));
        foreach (ref readonly Centroid c in centroids) maxDist = Math.Max(maxDist, Math.Sqrt(((double)c.X * c.X) + ((double)c.Y * c.Y)));

        double radius = 0.0;
        if (config.AttitudeHint is not null)
        {
            double ps = config.PixelScale();
            radius = Math.Max(radius, (fovEst * diag / 2.0) + config.HintUncertaintyRad + (2.0 * ps));
            radius = Math.Max(radius, WcsQueryRadius(ps, maxDist, config.MatchRadius * fovEst));
        }
        if (config.AttitudeHint is null || !config.StrictHint)
        {
            double fovHi = config.FovMaxErrorRad is float e ? fovEst + (2.0 * e) : Math.PI;
            fovHi = Math.Min(fovHi * 1.05, Math.PI);
            radius = Math.Max(radius, fovHi * diag / 2.0);
            radius = Math.Max(radius, WcsQueryRadius(FovMath.PixelScaleFromFov(config.ImageWidth, fovHi), maxDist, config.MatchRadius * fovHi));
        }
        return (radius * 1.01) + 1e-4;
    }

    /// <summary>The refinement's query radius: <c>max(ps · max_dist · 1.5, 2r) + 2r</c> for match radius <c>r</c>.</summary>
    private static double WcsQueryRadius(double pixelScale, double maxDistPx, double matchRadiusRad) =>
        Math.Max(pixelScale * maxDistPx * 1.5, matchRadiusRad * 2.0) + (matchRadiusRad * 2.0);

    /// <summary>
    /// <c>refine_and_finalize</c>: run the WCS refinement on a verified match set and assemble the
    /// solution into <c>scratch.Solution</c>. False when refinement keeps fewer than
    /// <paramref name="minMatches"/> stars.
    /// </summary>
    internal static bool RefineAndFinalize(
        SolverDatabase db,
        in Mat3f rotation,
        ReadOnlySpan<MatchPair> verifyMatches,
        ReadOnlySpan<Centroid> centroids,
        ReadOnlySpan<int> sortedIndices,
        in StarVectors starVectors,
        SolveConfig config,
        bool parityFlip,
        float fov,
        double pixelScale,
        int matchCentroidCount,
        int minMatches,
        double prob,
        SolveClock t0,
        SolveScratch s)
    {
        // Pixel coordinates (already CRPIX-subtracted and undistorted) with the detected parity.
        double paritySign = parityFlip ? -1.0 : 1.0;
        int n = sortedIndices.Length;
        Span<(double X, double Y)> centroidsPx = ScratchArray.Ensure(ref s.CentroidsPx, n).AsSpan(0, n);
        for (int k = 0; k < n; k++)
        {
            ref readonly Centroid c = ref centroids[sortedIndices[k]];
            centroidsPx[k] = (paritySign * (double)c.X, (double)c.Y);
        }

        float matchRadiusRad = config.MatchRadius * fov;
        // tetra3 counts the refinement and then times it: two operations per call.
        Profiling.Count(ProfileBucket.WcsRefine, 1);
        long wcsT0 = Profiling.Start();
        WcsRefineResult wcs = WcsRefine.Refine(
            rotation, verifyMatches, centroidsPx, starVectors, db.StarCatalog, pixelScale, parityFlip,
            matchRadiusRad, matchCentroidCount, 10, s.Wcs);
        Profiling.Stop(ProfileBucket.WcsRefine, wcsT0);

        if (wcs.Matches.Length < minMatches) return false;
        FinalizeSolveResult(db, wcs, starVectors, sortedIndices, centroidsPx, config, parityFlip, prob, t0, s);
        return true;
    }

    /// <summary><c>finalize_solve_result</c>: assemble the solution from a completed WCS refinement.</summary>
    private static void FinalizeSolveResult(
        SolverDatabase db,
        in WcsRefineResult wcs,
        in StarVectors starVectors,
        ReadOnlySpan<int> sortedIndices,
        ReadOnlySpan<(double X, double Y)> centroidsPx,
        SolveConfig config,
        bool parityFlip,
        double prob,
        SolveClock t0,
        SolveScratch s)
    {
        // The rotation comes straight from the constrained-fit parameters (θ, CRVAL); it is proper
        // regardless of parity, and the residuals below use the parity-applied pixels.
        Mat3f refinedRotation = WcsRefine.RotationFromThetaCrval(wcs.ThetaRad, wcs.CrvalRa, wcs.CrvalDec);
        Mat3f rt = refinedRotation.Transpose();
        float ps = (float)wcs.PixelScale;
        float refinedFov = (float)(2.0 * Math.Atan((wcs.PixelScale * (double)config.ImageWidth) / 2.0));

        Solution sol = s.Solution;
        ReadOnlySpan<MatchPair> matches = wcs.Matches;
        int m = matches.Length;
        sol.ResetMatches(m, out Span<long> ids, out Span<int> centIdx);
        Span<float> residuals = ScratchArray.Ensure(ref s.Residuals, m).AsSpan(0, m);
        ReadOnlySpan<long> catalogIds = db.StarCatalogIds;
        for (int k = 0; k < m; k++)
        {
            (int centLocal, int catStar) = (matches[k].Point, matches[k].Cat);
            ids[k] = catalogIds[catStar];
            centIdx[k] = sortedIndices[centLocal];
            // Angular residual through the refined rotation.
            (double px, double py) = centroidsPx[centLocal];
            float ix = (float)px * ps;
            float iy = (float)py * ps;
            const float iz = 1.0f;
            float norm = MathF.Sqrt((ix * ix) + (iy * iy) + (iz * iz));
            Vec3f imgV = rt * new Vec3f(ix / norm, iy / norm, iz / norm);
            Vec3f catV = starVectors.Get(catStar);
            Vec3f cross = imgV.Cross(catV);
            residuals[k] = MathF.Atan2(cross.Norm(), imgV.Dot(catV));
        }
        StableSort.Sort(residuals, ScratchArray.Ensure(ref s.ResidualSortScratch, m), default(PartialOrderF32));
        float rmse = 0.0f;
        if (m > 0)
        {
            float sum = 0.0f;
            foreach (float r in residuals) sum += r * r;
            rmse = MathF.Sqrt(sum / (float)m);
        }
        float p90e = m == 0 ? 0.0f : residuals[(int)RustMath.ToU32Sat(0.9f * (float)(m - 1))];
        float maxErr = m == 0 ? 0.0f : residuals[m - 1];

        sol.Quaternion = QuaternionF.From(Quatf.FromRotationMatrix(refinedRotation));
        sol.FovRad = refinedFov;
        sol.NumMatches = (uint)m;
        sol.RmseRad = rmse;
        sol.P90eRad = p90e;
        sol.MaxErrRad = maxErr;
        sol.Prob = prob;
        sol.SolveTimeMs = t0.ElapsedMs();
        sol.AttitudeCov = wcs.Covariance;
        sol.ParityFlip = parityFlip;
        sol.ObserverVelocityKmS = config.ObserverVelocityKmS;
        sol.CdMatrix = wcs.CdMatrix;
        sol.CrvalRaRad = wcs.CrvalRa;
        sol.CrvalDecRad = wcs.CrvalDec;
        // The input model (image size, CRPIX) with the refinement's locked focal length and the detected parity.
        sol.CameraModel = config.CameraModel with { FocalLengthPx = 1.0 / wcs.PixelScale, ParityFlip = parityFlip };
        sol.ThetaRad = wcs.ThetaRad;
    }

    /// <summary><c>remap_matched_indices</c>: working-centroid indices → the caller's input indices.</summary>
    private static void RemapMatchedIndices(Solution solution, ReadOnlySpan<int> origIndices)
    {
        Span<int> idx = solution.CentroidIndicesMutable;
        for (int i = 0; i < idx.Length; i++) idx[i] = origIndices[idx[i]];
    }

    /// <summary><c>failure</c>: a failed result with the elapsed time since <paramref name="t0"/>.</summary>
    private static SolveResult Failure(SolveStatus status, SolveClock t0) => new(null, status, t0.ElapsedMs());
}
