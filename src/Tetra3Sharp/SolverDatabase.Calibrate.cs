// Ported to C# from tetra3 0.14.0 (src/distortion/calibrate.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.InteropServices;
using Tetra3Sharp.Distortions;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Solver;
using CatalogVectors = Tetra3Sharp.Solver.StarVectors;

namespace Tetra3Sharp;

// calibrate_camera, placed where the tetra3rs Python binding puts it (SolverDatabase.calibrate_camera).
public sealed partial class SolverDatabase
{
    /// <summary>
    /// <c>calibrate_camera</c> for one image: fit a <see cref="CameraModel"/> (focal length, optical
    /// centre, distortion) from a solve and the centroids it was solved from. See
    /// <see cref="CalibrateCamera(IReadOnlyList{SolveResult}, IReadOnlyList{Centroid[]}, uint, uint, CalibrateConfig?)"/>.
    /// </summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>: the solve failed, or too few matched points remain for the fit.</exception>
    public CalibrateResult CalibrateCamera(SolveResult solveResult, ReadOnlySpan<Centroid> centroids, uint imageWidth, uint imageHeight, CalibrateConfig? config = null) =>
        CalibrateCamera([solveResult], [centroids.ToArray()], imageWidth, imageHeight, config);

    /// <summary>
    /// <c>calibrate_camera</c>: fit a <see cref="CameraModel"/> from one or more plate solves.
    /// <paramref name="centroids"/>[i] are the centroids <paramref name="solveResults"/>[i] was solved
    /// from; failed solves are skipped, so solve outputs can be passed straight through.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each image's catalogue positions are aberration-corrected with the observer velocity its solve
    /// recorded, so differential aberration is not fitted as lens distortion. One successful solve:
    /// its matched stars are projected with its own attitude and FOV, and the model is fitted once
    /// with sigma clipping. Several: up to three rounds alternate per-image WCS refinement (attitude)
    /// with one global fit (shared distortion); images whose parity disagrees with the majority are
    /// left out.
    /// </para>
    /// <para>
    /// Polynomial fits move their order-0 terms into CRPIX and take the focal length from the
    /// (median) solve FOV. Radial fits keep the optical axis inside the model
    /// (<see cref="RadialDistortion.CenterX"/>, CRPIX stays 0) and fold the fitted focal-scale factor
    /// into the focal length.
    /// </para>
    /// <para>
    /// A <see cref="PlateSolver"/> reuses its <see cref="Solution"/> on the next solve, so results
    /// from one solver must be calibrated before solving again (or come from
    /// <see cref="SolveFromCentroids"/>, which uses a fresh solver each call). The Python binding's
    /// <c>max_iterations</c> defaults to 10; <see cref="CalibrateConfig"/> uses Rust's 20.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">An image dimension is zero (the Python binding's <c>ValueError</c>).</exception>
    /// <exception cref="Tetra3Exception">
    /// Kind <see cref="Tetra3ErrorKind.InvalidInput"/>: the lists differ in length, the polynomial order
    /// is outside [2, 6], no solve succeeded, or too few matched points remain for any fit.
    /// </exception>
    public CalibrateResult CalibrateCamera(IReadOnlyList<SolveResult> solveResults, IReadOnlyList<Centroid[]> centroids, uint imageWidth, uint imageHeight, CalibrateConfig? config = null)
    {
        ArgumentNullException.ThrowIfNull(solveResults);
        ArgumentNullException.ThrowIfNull(centroids);
        if (imageWidth == 0 || imageHeight == 0)
        {
            throw new ArgumentOutOfRangeException(imageWidth == 0 ? nameof(imageWidth) : nameof(imageHeight), $"image dimensions must be non-zero, got {imageWidth}x{imageHeight}");
        }
        config ??= new CalibrateConfig();
        var sols = new Solution?[solveResults.Count];
        var seen = new HashSet<Solution>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < sols.Length; i++)
        {
            sols[i] = solveResults[i].Solution;
            // A PlateSolver reuses one Solution for every solve, so results kept from one solver all
            // show its last solve; fitting them against each image's centroids would be silently wrong.
            if (sols[i] is Solution s && !seen.Add(s))
            {
                throw Tetra3Exception.InvalidInput(
                    $"calibrate_camera: solve results {i} and an earlier one share one Solution object (a PlateSolver reuses its solution); use a solver per image or SolverDatabase.SolveFromCentroids");
            }
        }
        return CalibrateCameraCore(sols, centroids, imageWidth, imageHeight, config);
    }

    /// <summary><c>calibrate_camera</c> over solutions (null = a failed solve).</summary>
    internal CalibrateResult CalibrateCameraCore(Solution?[] solveResults, IReadOnlyList<Centroid[]> centroids, uint imageWidth, uint imageHeight, CalibrateConfig config)
    {
        if (solveResults.Length != centroids.Count)
        {
            throw Tetra3Exception.InvalidInput(
                $"calibrate_camera: solve_results ({solveResults.Length}) and centroids ({centroids.Count}) must have the same length");
        }
        if (config.Model.Kind == DistortionModelKind.Polynomial && config.Model.Order is < 2 or > 6)
        {
            throw Tetra3Exception.InvalidInput($"calibrate_camera: polynomial order must be in [2, 6], got {config.Model.Order}");
        }

        int nValid = 0;
        foreach (Solution? s in solveResults)
        {
            if (s is not null) nValid++;
        }
        if (nValid == 0) throw Tetra3Exception.InvalidInput("calibrate_camera: no successful solves in input");

        CalibrateResult result = nValid == 1
            ? SingleImageCalibrate(solveResults, centroids, imageWidth, imageHeight, config)
            : MultiImageCalibrate(solveResults, centroids, imageWidth, imageHeight, config);

        // A model that fails the invariants every load path enforces must never be returned.
        if (!result.CameraModel.TryValidate(out string? error))
        {
            throw Tetra3Exception.InvalidInput($"calibrate_camera: fitted camera model is invalid (invalid input: {error})");
        }
        return result;
    }

    /// <summary>
    /// <c>extract_crpix</c>: move a polynomial's order-0 terms (where the optical centre lands on the
    /// sensor) into CRPIX and zero them. Other models keep CRPIX [0, 0].
    /// </summary>
    private static (double CrpixX, double CrpixY, Distortion? Distortion) ExtractCrpix(Distortion? distortion)
    {
        if (distortion is PolynomialDistortion poly)
        {
            double crpixX = poly.ACoeffs[0] * poly.Scale;
            double crpixY = poly.BCoeffs[0] * poly.Scale;
            double[] a = poly.ACoeffs.ToArray();
            double[] b = poly.BCoeffs.ToArray();
            a[0] = 0.0;
            b[0] = 0.0;
            return (crpixX, crpixY, new PolynomialDistortion(poly.Order, poly.Scale, a, b));
        }
        return (0.0, 0.0, distortion);
    }

    /// <summary>
    /// <c>single_image_calibrate</c>: project the solve's matched stars with its own attitude and FOV,
    /// then run the pooled fitter once.
    /// </summary>
    private CalibrateResult SingleImageCalibrate(Solution?[] solveResults, IReadOnlyList<Centroid[]> centroids, uint imageWidth, uint imageHeight, CalibrateConfig config)
    {
        int k = Array.FindIndex(solveResults, s => s is not null);
        Solution solution = solveResults[k]!;
        Centroid[] cents = centroids[k];
        float fovRad = solution.FovRad;
        bool parityFlip = solution.ParityFlip;
        double paritySign = parityFlip ? -1.0 : 1.0;

        Dictionary<long, int> idToIdx = DistortionFit.BuildIdLookup(this);
        var points = new List<MatchedPoint>();
        List<MatchPair> pairs = DistortionFit.MatchedPairs(solution, cents.Length, idToIdx);
        DistortionFit.ProjectMatches(
            solution.Quaternion.ToQuatf().ToRotationMatrix(),
            CollectionsMarshal.AsSpan(pairs),
            cents,
            CatalogVectors.WithObserverVelocity(StarVectors, solution.ObserverVelocityKmS),
            paritySign,
            FovMath.PixelScaleFromFov(imageWidth, fovRad),
            points);

        double scale = imageWidth / 2.0;
        DistortionFit.PooledFit fit = DistortionFit.FitPooled(points, config.Model, scale, DistortionFitConfig.From(config))
            ?? throw Tetra3Exception.InvalidInput($"calibrate_camera: too few matched points ({points.Count}) for a {config.Model} distortion fit");

        // Anchor focal length from the solve FOV, corrected by the fitted linear scale (1 for polynomial).
        double fAnchor = FovMath.FocalLengthFromFov(imageWidth, fovRad);
        double focalLengthPx = fAnchor * fit.FocalScale;
        int nInliers = fit.NInliers;
        (double crpixX, double crpixY, Distortion? distortion) = ExtractCrpix(fit.Model);

        var cam = new CameraModel(focalLengthPx, imageWidth, imageHeight)
        {
            CrpixX = crpixX,
            CrpixY = crpixY,
            ParityFlip = parityFlip,
            Distortion = distortion,
        };
        return new CalibrateResult(cam, fit.RmseBeforePx, fit.RmseAfterPx, nInliers, points.Count - nInliers, fit.Iterations);
    }

    /// <summary>One successful, majority-parity image of a multi-image calibration.</summary>
    private sealed record CalibrationImage(Solution Sol, Centroid[] Centroids, Mat3f Rotation, float FovRad, CatalogVectors Stars);

    /// <summary>One image after per-image WCS refinement.</summary>
    private sealed record RefinedImage(Centroid[] Centroids, MatchPair[] Matches, double CrvalRa, double CrvalDec, Matrix2D CdMatrix, CatalogVectors Stars);

    /// <summary>
    /// <c>multi_image_calibrate</c>: up to three rounds of per-image attitude refinement (WCS refine on
    /// centroids undistorted by the current model) followed by one global fit of the pooled matches.
    /// </summary>
    private CalibrateResult MultiImageCalibrate(Solution?[] solveResults, IReadOnlyList<Centroid[]> centroids, uint imageWidth, uint imageHeight, CalibrateConfig config)
    {
        double scale = imageWidth / 2.0;
        Dictionary<long, int> idToIdx = DistortionFit.BuildIdLookup(this);

        // Parity is physical: take the majority and leave out images that disagree (likely mirror solves).
        int nValid = 0;
        int nFlipped = 0;
        foreach (Solution? s in solveResults)
        {
            if (s is null) continue;
            nValid++;
            if (s.ParityFlip) nFlipped++;
        }
        bool parityFlip = 2 * nFlipped > nValid;

        var fovs = new List<float>();
        foreach (Solution? s in solveResults)
        {
            if (s is not null && s.ParityFlip == parityFlip) fovs.Add(s.FovRad);
        }
        fovs.Sort(RustMath.TotalCmp);
        if (fovs.Count == 0) throw Tetra3Exception.InvalidInput("calibrate_camera: no solves agree on parity");
        float medianFov = fovs[fovs.Count / 2];
        // Anchor pixel scale (1/f) from the median FOV; radial fits fold their γ into it.
        double globalPixelScale = FovMath.PixelScaleFromFov(imageWidth, medianFov);
        double paritySign = parityFlip ? -1.0 : 1.0;

        Distortion? currentDistortion = null;
        double scaleCorrection = 1.0;
        double lastRmse = double.MaxValue;
        double lastRmseBefore = 0.0;
        DistortionFitConfig fitConfig = DistortionFitConfig.From(config);

        var imageData = new List<CalibrationImage>();
        for (int idx = 0; idx < solveResults.Length; idx++)
        {
            Solution? sol = solveResults[idx];
            if (sol is null || sol.ParityFlip != parityFlip) continue;
            imageData.Add(new CalibrationImage(
                sol,
                centroids[idx],
                sol.Quaternion.ToQuatf().ToRotationMatrix(),
                sol.FovRad,
                CatalogVectors.WithObserverVelocity(StarVectors, sol.ObserverVelocityKmS)));
        }

        uint totalIterations = 0;
        bool[] finalMask = [];
        int finalNPoints = 0;
        var wcsScratch = new WcsScratch();

        for (int outer = 0; outer < 3; outer++)
        {
            // ── Phase 1: per-image attitude refinement ──
            var refined = new List<RefinedImage>();
            foreach (CalibrationImage img in imageData)
            {
                Centroid[] cents = img.Centroids;
                // Per-image pinhole pixel scale with the cumulative radial scale correction applied:
                // wcs_refine locks the pixel scale, so it must agree with the corrected global frame.
                double perImagePs = 1.0 / (FovMath.FocalLengthFromFov(imageWidth, img.FovRad) * scaleCorrection);

                // Undistort, then parity (CRPIX stays at the image centre for both models).
                var centroidsPx = new (double X, double Y)[cents.Length];
                for (int i = 0; i < cents.Length; i++)
                {
                    (double ux, double uy) = currentDistortion is null ? (cents[i].X, cents[i].Y) : currentDistortion.Undistort(cents[i].X, cents[i].Y);
                    centroidsPx[i] = (paritySign * ux, uy);
                }

                // Seed matches; drop non-finite centroids (they would poison the normal equations).
                List<MatchPair> initial = DistortionFit.MatchedPairs(img.Sol, cents.Length, idToIdx);
                initial.RemoveAll(p => !(float.IsFinite(cents[p.Point].X) && float.IsFinite(cents[p.Point].Y)));
                if (initial.Count < 4) continue;

                float matchRadiusRad = 0.01f * img.FovRad;
                WcsRefineResult wcs = WcsRefine.Refine(
                    img.Rotation,
                    CollectionsMarshal.AsSpan(initial),
                    centroidsPx,
                    img.Stars,
                    StarCatalog,
                    perImagePs,
                    parityFlip,
                    matchRadiusRad,
                    Math.Min(cents.Length, 500),
                    10,
                    wcsScratch);
                if (wcs.Matches.Length < 4) continue;

                // The matches live in the scratch: copy them before the next refine.
                refined.Add(new RefinedImage(cents, wcs.Matches.ToArray(), wcs.CrvalRa, wcs.CrvalDec, wcs.CdMatrix, img.Stars));
            }
            if (refined.Count == 0) break;

            // ── Phase 2: pool the refined matches (raw centroids against the global pixel scale) ──
            var allPoints = new List<MatchedPoint>();
            foreach (RefinedImage r in refined)
            {
                (Mat3f rot, _, _) = WcsRefine.WcsToRotation(r.CdMatrix, r.CrvalRa, r.CrvalDec, imageWidth);
                DistortionFit.ProjectMatches(rot, r.Matches, r.Centroids, r.Stars, paritySign, globalPixelScale, allPoints);
            }

            // ── Phase 3: global model fit ──
            DistortionFit.PooledFit? fit = DistortionFit.FitPooled(allPoints, config.Model, scale, fitConfig);
            if (fit is null) break;
            if (fit.Model is RadialDistortion)
            {
                // Fold γ into the global focal length (f ← γ·f); the rescaled model is in that frame.
                globalPixelScale /= fit.FocalScale;
                scaleCorrection *= fit.FocalScale;
            }

            double rmseAfter = fit.RmseAfterPx;
            totalIterations += fit.Iterations;
            finalMask = fit.Mask;
            finalNPoints = allPoints.Count;
            currentDistortion = fit.Model;
            lastRmseBefore = fit.RmseBeforePx;

            // Converged on an absolute or a 1 % relative RMSE change between rounds.
            const double RmseRelConvergence = 0.01;
            double rmseChange = Math.Abs(lastRmse - rmseAfter);
            double rmseFracChange = lastRmse > 1e-12 ? rmseChange / lastRmse : 0.0;
            lastRmse = rmseAfter;
            if (rmseFracChange < RmseRelConvergence || rmseChange < config.ConvergenceThresholdPx) break;
        }

        (double crpixX, double crpixY, Distortion? distortion) = currentDistortion is PolynomialDistortion
            ? ExtractCrpix(currentDistortion)
            : (0.0, 0.0, currentDistortion);

        var cam = new CameraModel(1.0 / globalPixelScale, imageWidth, imageHeight)
        {
            CrpixX = crpixX,
            CrpixY = crpixY,
            ParityFlip = parityFlip,
            Distortion = distortion,
        };

        // Upstream quirk, kept: f64::MAX is finite, so this never fires; with no completed fit the
        // identity model reaches validation and is returned.
        if (!double.IsFinite(lastRmse))
        {
            throw Tetra3Exception.InvalidInput("calibrate_camera: no distortion fit completed (too few matched points)");
        }

        int nInliers = 0;
        foreach (bool m in finalMask)
        {
            if (m) nInliers++;
        }
        return new CalibrateResult(cam, lastRmseBefore, lastRmse, nInliers, finalNPoints - nInliers, totalIterations);
    }
}
