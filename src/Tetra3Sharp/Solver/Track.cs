// Ported to C# from tetra3 0.14.0 (src/solver/track.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Microsoft.Extensions.Logging;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Tracking-mode plate solving: solve using an attitude hint instead of the lost-in-space pattern
/// hash. Query catalog stars in a cone around the hinted boresight, project them through the hint
/// rotation, match each centroid to its nearest predicted star (radius set by the hint
/// uncertainty), fit a Wahba rotation to the matches, then verify and refine on the same path as
/// lost-in-space. Succeeds with as few as 3 matched stars.
/// </summary>
internal static class Track
{
    /// <summary>Minimum unique correspondences required to attempt the SVD step.</summary>
    internal const int MinHintMatches = 3;

    /// <summary>
    /// <c>solve_with_hint</c>: tracking solve on the preprocessed <paramref name="preprocessed"/>
    /// centroids. <paramref name="starVectors"/> is the (possibly aberration-corrected) catalog view
    /// the lost-in-space path also uses. On success the solution is in <c>s.Solution</c> (centroid
    /// indices still local to <paramref name="preprocessed"/>); on failure the status is
    /// <see cref="SolveStatus.TooFew"/> (fewer than 3 centroids) or <see cref="SolveStatus.NoMatch"/>.
    /// The hint is used as given (not normalised).
    /// </summary>
    public static bool SolveWithHint(
        SolverDatabase db,
        ReadOnlySpan<Centroid> preprocessed,
        in StarVectors starVectors,
        SolveConfig config,
        in QuaternionF hint,
        SolveClock t0,
        SolveScratch s,
        out SolveStatus status)
    {
        status = SolveStatus.NoMatch;
        TrackScratch ts = s.Track;
        bool parityFlip = config.CameraModel.ParityFlip;
        float paritySign = parityFlip ? -1.0f : 1.0f;

        // True pinhole pixel scale (1/f) from the camera model; zero means the unconfigured placeholder.
        float pixelScale = config.PixelScale();
        if (pixelScale <= 0.0f) return false;
        float fovRad = config.FovEstimateRad;

        int n = preprocessed.Length;
        if (n < MinHintMatches)
        {
            status = SolveStatus.TooFew;
            return false;
        }

        // ── Hint geometry ── boresight in ICRS = Rᵀ·[0,0,1] = third row of R.
        Mat3f rHint = hint.ToQuatf().ToRotationMatrix();
        var boresightIcrs = new Vec3f(rHint.M20, rHint.M21, rHint.M22);

        // Cone radius: half the diagonal FOV + hint uncertainty + a small margin.
        float fovDiagonal = fovRad * Verify.DiagonalFactor(config);
        float coneRadius = (fovDiagonal / 2.0f) + config.HintUncertaintyRad + (2.0f * pixelScale);
        db.StarCatalog.QueryIndicesFromUvecCached(boresightIcrs, coneRadius, db.StarVectors, ts.Nearby);
        ReadOnlySpan<int> nearby = ts.Nearby.AsSpan();
        if (Log.For(LogLevel.Debug) is { } log) Log.TrackingHintCone(log, RustMath.ToDegrees(coneRadius), nearby.Length);
        if (nearby.Length < MinHintMatches) return false;

        // ── Sort centroids by brightness (as lost-in-space) and trim to the verification budget ──
        Span<int> sorted = ScratchArray.Ensure(ref s.Sorted, n).AsSpan(0, n);
        Preprocess.SortIndicesByBrightness(
            preprocessed, sorted, ScratchArray.Ensure(ref s.SortKeys, n), ScratchArray.Ensure(ref s.SortScratch, n));
        int matchCentroidCount = (int)Math.Min((uint)n, db.Props.VerificationStarsPerFov);

        // ── Centroid unit vectors in the camera frame, parity applied ──
        Span<Vec3f> centroidVectors = ScratchArray.Ensure(ref ts.CentroidVectors, n).AsSpan(0, n);
        Preprocess.CentroidUnitVectors(preprocessed, sorted, pixelScale, paritySign, centroidVectors);

        // ── Project candidate catalog stars to camera-plane angles through the hint (cam = R·icrs) ──
        float halfW = (((float)config.ImageWidth / 2.0f) + 4.0f) * pixelScale;
        float halfH = (((float)config.ImageHeight / 2.0f) + 4.0f) * pixelScale;
        ScratchList<Predicted<float>> projected = ts.Projected;
        projected.Clear();
        foreach (int catIdx in nearby)
        {
            Vec3f camV = rHint * starVectors.Get(catIdx);
            if (camV.Z > 0.0f)
            {
                float cx = camV.X / camV.Z;
                float cy = camV.Y / camV.Z;
                // Only stars geometrically inside the (slightly padded) image.
                if (MathF.Abs(cx) <= halfW && MathF.Abs(cy) <= halfH) projected.Add(new Predicted<float>(catIdx, cx, cy));
            }
        }
        if (projected.Count < MinHintMatches) return false;

        // ── Initial centroid → catalog matching: the larger of the hint uncertainty and the LIS radius ──
        float hintMatchRadius = RustMath.Max(config.HintUncertaintyRad, config.MatchRadius * fovRad);
        ScratchList<MatchPair> initial = ts.InitialMatches;
        Verify.FindCentroidMatches(
            centroidVectors[..Math.Min(matchCentroidCount, centroidVectors.Length)], projected.Span, hintMatchRadius, s.Verify, initial);
        if (Log.For(LogLevel.Debug) is { } nnLog)
        {
            Log.TrackingInitialMatch(nnLog, initial.Count, RustMath.ToDegrees(hintMatchRadius) * 3600.0f);
        }
        if (initial.Count < MinHintMatches) return false;

        // ── Wahba SVD on the initial correspondences ── a failed SVD or det ≤ 0 (parity mismatch) fails.
        Mat3d h = Mat3d.Zero;
        foreach (ref readonly MatchPair m in initial.Span)
        {
            h = Wahba.Accumulate(h, centroidVectors[m.Point], starVectors.Get(m.Cat));
        }
        if (!Wahba.TryRotation(h, out Mat3f rotation)) return false;
        float det = rotation.Det();
        if (float.IsNaN(det) || det <= 0.0f) return false;

        // ── Verification (as lost-in-space) ── no excluded centroids: the hypothesis comes from the hint.
        Span<float> sigmaPx = ScratchArray.Ensure(ref s.SigmaPx, n).AsSpan(0, n);
        Preprocess.CentroidSigmaPx(preprocessed, sorted, sigmaPx);
        double probMismatch = Verify.VerifyAttitude(
            db, rotation, new CentroidVectors(pixelScale, parityFlip, centroidVectors), matchCentroidCount, fovRad, config,
            starVectors, [], sigmaPx, VerifyStage.Coarse, s.Verify, s.CoarseMatches);

        // Single candidate: no multiple-comparison correction.
        if (probMismatch >= config.MatchThreshold)
        {
            if (Log.For(LogLevel.Debug) is { } rejectLog) Log.TrackingRejected(rejectLog, s.CoarseMatches.Count, probMismatch);
            return false;
        }
        if (Log.For(LogLevel.Debug) is { } verifiedLog) Log.TrackingVerified(verifiedLog, s.CoarseMatches.Count, probMismatch);

        // ── WCS refinement + finalisation (as lost-in-space; the f32 1/f widened to f64) ──
        return Solve.RefineAndFinalize(
            db, rotation, s.CoarseMatches.Span, preprocessed, sorted, starVectors, config, parityFlip, fovRad,
            (double)pixelScale, matchCentroidCount, MinHintMatches, probMismatch, t0, s);
    }
}
