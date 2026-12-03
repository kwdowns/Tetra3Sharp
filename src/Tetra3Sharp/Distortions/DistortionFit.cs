// Ported to C# from tetra3 0.14.0 (src/distortion/fit.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp.Distortions;

/// <summary>
/// Distortion model fitting from matched (observed, ideal) points: iterative sigma-clipped fits of
/// the Brown–Conrady intrinsics model (Levenberg–Marquardt) and of the SIP-like polynomial (QR least
/// squares), and the helpers that gather matched points from solutions.
/// </summary>
/// <remarks>
/// C# differences: the debug log lines are not ported. <c>f64::hypot</c> is the platform C library's
/// <c>hypot</c> in Rust and <see cref="double.Hypot"/> here; the two can differ in the last bit, which
/// the LM fit can carry into the last bits of a radial model.
/// </remarks>
internal static class DistortionFit
{
    /// <summary>
    /// <c>MIN_RADIAL_POINTS</c>: the intrinsics LM solves for 8 parameters (cx, cy, γ, k1–k3, p1, p2),
    /// so fewer points leave it under-determined.
    /// </summary>
    internal const int MinRadialPoints = 8;

    /// <summary><c>PooledFit</c>: a sigma-clipped fit over a pooled set of matched points.</summary>
    /// <param name="Model">The fitted model.</param>
    /// <param name="FocalScale">
    /// Correction of the anchor focal length, <c>f_true = focal_scale · f_anchor</c>: 1 for polynomial
    /// fits, the jointly fitted γ for radial ones.
    /// </param>
    /// <param name="Mask">Inlier mask over the input points.</param>
    /// <param name="Iterations">Sigma-clip (polynomial) or total LM (radial) iterations.</param>
    /// <param name="RmseBeforePx">RMS residual before correction, over the inliers.</param>
    /// <param name="RmseAfterPx">RMS residual after correction, over the inliers.</param>
    internal sealed record PooledFit(Distortion Model, double FocalScale, bool[] Mask, uint Iterations, double RmseBeforePx, double RmseAfterPx)
    {
        /// <summary><c>n_inliers</c>.</summary>
        public int NInliers => CountTrue(Mask);
    }

    /// <summary><c>CenteredRadialFitResult</c>: optical centre, focal-scale factor and Brown–Conrady coefficients, in pixels.</summary>
    internal sealed record CenteredRadialFitResult(double Cx, double Cy, double Gamma, double K1, double K2, double K3, double P1, double P2, bool[] Mask, uint Iterations)
    {
        /// <summary>
        /// <c>rescaled_model</c>: the fit re-expressed in the corrected ideal frame (focal length × γ):
        /// <c>kᵢ′ = kᵢ/γ^2i</c>, <c>p′ = p/γ</c>, centred on the fitted optical axis.
        /// </summary>
        public RadialDistortion RescaledModel()
        {
            double g = Gamma;
            double g2 = g * g;
            return new RadialDistortion(K1 / g2, K2 / (g2 * g2), K3 / (g2 * g2 * g2), P1 / g, P2 / g, Cx, Cy);
        }

        /// <summary>The raw parameters <c>[cx, cy, γ, k1, k2, k3, p1, p2]</c>.</summary>
        public double[] Params => [Cx, Cy, Gamma, K1, K2, K3, P1, P2];
    }

    /// <summary><c>PolyFitResult</c>: forward polynomial coefficients and the inlier mask.</summary>
    internal sealed record PolyFitResult(double[] ACoeffs, double[] BCoeffs, bool[] Mask, uint Iterations);

    /// <summary><c>min_points</c>: the fewest matched points that determine <paramref name="model"/>.</summary>
    internal static int MinPoints(DistortionModelType model) =>
        model.Kind == DistortionModelKind.Polynomial ? (int)PolynomialDistortion.NumCoeffs(model.Order) : MinRadialPoints;

    /// <summary>
    /// <c>fit_pooled</c>: fit <paramref name="model"/> with iterative sigma clipping and report the
    /// before / after RMSE on the same final inlier set. Null below <see cref="MinPoints"/>.
    /// </summary>
    internal static PooledFit? FitPooled(IReadOnlyList<MatchedPoint> points, DistortionModelType model, double scale, DistortionFitConfig config)
    {
        if (points.Count < MinPoints(model)) return null;
        Distortion dist;
        double focalScale;
        bool[] mask;
        uint iterations;
        double rmseAfter;
        if (model.Kind == DistortionModelKind.Polynomial)
        {
            PolyFitResult fit = FitPolynomialSigmaClip(points, model.Order, scale, config);
            dist = new PolynomialDistortion(model.Order, scale, fit.ACoeffs, fit.BCoeffs);
            rmseAfter = ComputeCorrectedRmse(points, fit.Mask, dist);
            focalScale = 1.0;
            mask = fit.Mask;
            iterations = fit.Iterations;
        }
        else
        {
            CenteredRadialFitResult fit = FitRadialCenteredSigmaClip(points, config);
            // Residuals under the raw fit (γ included): the same as the rescaled model in the corrected frame.
            double[] residuals = IntrinsicsResiduals(points, fit.Params);
            rmseAfter = MaskedRms(residuals, fit.Mask);
            dist = fit.RescaledModel();
            focalScale = fit.Gamma;
            mask = fit.Mask;
            iterations = fit.Iterations;
        }
        // Raw obs-vs-ideal RMS on the SAME inlier set, so before/after compare fairly.
        double rmseBefore = ComputeCorrectedRmse(points, mask, null);
        return new PooledFit(dist, focalScale, mask, iterations, rmseBefore, rmseAfter);
    }

    // ── Radial distortion fitting ──

    /// <summary>
    /// <c>fit_radial_centered_sigma_clip</c>: joint nonlinear least squares of optical centre (cx, cy),
    /// focal-scale γ and Brown–Conrady (k1, k2, k3, p1, p2) by Levenberg–Marquardt on coordinates
    /// normalised to a field radius of ~1, inside a MAD sigma-clip loop. Warm-starts k from
    /// <see cref="FitRadialLs"/>, γ at 1 and the rest at 0.
    /// </summary>
    internal static CenteredRadialFitResult FitRadialCenteredSigmaClip(IReadOnlyList<MatchedPoint> points, DistortionFitConfig config)
    {
        double norm = 0.0;
        foreach (MatchedPoint p in points) norm = RustMath.Max(norm, double.Hypot(p.XIdeal, p.YIdeal));
        norm = RustMath.Max(norm, 1.0);
        var npoints = new MatchedPoint[points.Count];
        for (int i = 0; i < npoints.Length; i++)
        {
            MatchedPoint p = points[i];
            npoints[i] = new MatchedPoint(p.XObs / norm, p.YObs / norm, p.XIdeal / norm, p.YIdeal / norm);
        }

        bool[] initialMask = new bool[npoints.Length];
        Array.Fill(initialMask, true);
        (double k1Init, double k2Init, double k3Init) = FitRadialLs(npoints, initialMask);
        double[] x = [0.0, 0.0, 1.0, k1Init, k2Init, k3Init, 0.0, 0.0];
        bool[] mask = initialMask;
        uint totalLmIters = 0;
        var scratch = new double[npoints.Length];

        for (uint outer = 0; outer < config.MaxIterations; outer++)
        {
            if (CountTrue(mask) < MinRadialPoints) break;
            double[] prevX = (double[])x.Clone();

            if (!TryRunIntrinsicsLm(npoints, mask, x, out double[] newX, out uint iters)) break;
            x = newX;
            totalLmIters += iters;

            // Median and MAD-σ over ALL points, so the threshold tracks the model.
            double[] residuals = IntrinsicsResiduals(npoints, x);
            residuals.CopyTo(scratch, 0);
            (double median, double sigma) = Stats.MedianMadSigma(scratch);
            if (sigma < 1e-12 / norm) break;
            double threshold = median + (config.SigmaClip * sigma);
            bool[] newMask = Threshold(residuals, threshold);
            // Keep the previous (usable) mask rather than commit a degenerate one.
            if (CountTrue(newMask) < MinRadialPoints) break;
            bool maskChanged = !mask.AsSpan().SequenceEqual(newMask);
            mask = newMask;
            bool paramsChanged = false;
            for (int i = 0; i < 8; i++) paramsChanged |= Math.Abs(x[i] - prevX[i]) > 1e-12;
            if (!maskChanged && !paramsChanged) break;
        }

        double n2 = norm * norm;
        return new CenteredRadialFitResult(
            Cx: x[0] * norm,
            Cy: x[1] * norm,
            Gamma: x[2],
            K1: x[3] / n2,
            K2: x[4] / (n2 * n2),
            K3: x[5] / (n2 * n2 * n2),
            P1: x[6] / norm,
            P2: x[7] / norm,
            Mask: mask,
            Iterations: totalLmIters);
    }

    /// <summary>
    /// <c>intrinsics_predict</c>: the predicted observed position of one point under
    /// <c>params = [cx, cy, γ, k1, k2, k3, p1, p2]</c>.
    /// </summary>
    private static (double X, double Y) IntrinsicsPredict(in MatchedPoint p, ReadOnlySpan<double> prm)
    {
        double cx = prm[0], cy = prm[1], gamma = prm[2];
        BrownConradyEval e = BrownConradyEval.Forward(prm[3], prm[4], prm[5], prm[6], prm[7], p.XIdeal - cx, p.YIdeal - cy);
        return (cx + (gamma * e.Fx), cy + (gamma * e.Fy));
    }

    /// <summary><c>intrinsics_residuals</c>: per-point Euclidean residual (hypot) under the intrinsics model.</summary>
    internal static double[] IntrinsicsResiduals(IReadOnlyList<MatchedPoint> points, ReadOnlySpan<double> prm)
    {
        var r = new double[points.Count];
        for (int i = 0; i < r.Length; i++)
        {
            MatchedPoint p = points[i];
            (double px, double py) = IntrinsicsPredict(p, prm);
            r[i] = double.Hypot(p.XObs - px, p.YObs - py);
        }
        return r;
    }

    /// <summary>
    /// <c>run_intrinsics_lm</c>: one LM run on the inliers. Residual rows are (x, y) per inlier plus
    /// four tie-break rows <c>√μ·(cx, cy, p1, p2)</c> (√μ = 1e-4); the Jacobian is analytic. False
    /// when there are too few inliers or LM fails (numeris discards the iterate at max_iter).
    /// </summary>
    private static bool TryRunIntrinsicsLm(MatchedPoint[] points, bool[] mask, double[] x0, out double[] x, out uint iterations)
    {
        var inliers = new List<int>(points.Length);
        for (int i = 0; i < mask.Length; i++)
        {
            if (mask[i]) inliers.Add(i);
        }
        x = [];
        iterations = 0;
        if (inliers.Count < MinRadialPoints) return false;

        const double SqrtMuTie = 1e-4;
        int m = (2 * inliers.Count) + 4;

        double[] Residual(double[] xv)
        {
            var r = new double[m];
            for (int row = 0; row < inliers.Count; row++)
            {
                MatchedPoint p = points[inliers[row]];
                (double px, double py) = IntrinsicsPredict(p, xv);
                r[2 * row] = p.XObs - px;
                r[(2 * row) + 1] = p.YObs - py;
            }
            r[m - 4] = SqrtMuTie * xv[0];
            r[m - 3] = SqrtMuTie * xv[1];
            r[m - 2] = SqrtMuTie * xv[6];
            r[m - 1] = SqrtMuTie * xv[7];
            return r;
        }

        DynMatrix Jacobian(double[] xv)
        {
            // R = obs − predicted, so the rows are −∂predicted/∂params.
            double cx = xv[0], cy = xv[1], gamma = xv[2];
            double k1 = xv[3], k2 = xv[4], k3 = xv[5], p1 = xv[6], p2 = xv[7];
            DynMatrix j = DynMatrix.Zeros(m, 8);
            for (int row = 0; row < inliers.Count; row++)
            {
                MatchedPoint p = points[inliers[row]];
                double xn = p.XIdeal - cx;
                double yn = p.YIdeal - cy;
                BrownConradyEval e = BrownConradyEval.Forward(k1, k2, k3, p1, p2, xn, yn);
                double r2 = e.R2, r4 = e.R4, r6 = e.R6;
                double dx = e.Fx, dy = e.Fy;
                double ddxDxn = e.J11;
                double ddxDyn = e.J12;
                double ddyDyn = e.J22;
                double ddyDxn = ddxDyn;
                int rowX = 2 * row;
                int rowY = rowX + 1;
                j[rowX, 0] = -1.0 + (gamma * ddxDxn);
                j[rowX, 1] = gamma * ddxDyn;
                j[rowX, 2] = -dx;
                j[rowX, 3] = -gamma * xn * r2;
                j[rowX, 4] = -gamma * xn * r4;
                j[rowX, 5] = -gamma * xn * r6;
                j[rowX, 6] = -gamma * 2.0 * xn * yn;
                j[rowX, 7] = -gamma * (r2 + (2.0 * xn * xn));
                j[rowY, 0] = gamma * ddyDxn;
                j[rowY, 1] = -1.0 + (gamma * ddyDyn);
                j[rowY, 2] = -dy;
                j[rowY, 3] = -gamma * yn * r2;
                j[rowY, 4] = -gamma * yn * r4;
                j[rowY, 5] = -gamma * yn * r6;
                j[rowY, 6] = -gamma * (r2 + (2.0 * yn * yn));
                j[rowY, 7] = -gamma * 2.0 * xn * yn;
            }
            j[m - 4, 0] = SqrtMuTie;
            j[m - 3, 1] = SqrtMuTie;
            j[m - 2, 6] = SqrtMuTie;
            j[m - 1, 7] = SqrtMuTie;
            return j;
        }

        var settings = new LmSettings { MaxIter = 500, FTol = 1e-11, XTol = 1e-11 };
        if (!LevenbergMarquardt.TrySolve(Residual, Jacobian, x0, settings, out LeastSquaresResultDyn result, out _)) return false;
        x = result.X;
        iterations = (uint)result.Iterations;
        return true;
    }

    /// <summary><c>masked_rms</c>: RMS of the masked-in residuals (0 when none).</summary>
    internal static double MaskedRms(ReadOnlySpan<double> residuals, ReadOnlySpan<bool> mask)
    {
        double sumSq = 0.0;
        int n = 0;
        for (int i = 0; i < residuals.Length && i < mask.Length; i++)
        {
            if (mask[i])
            {
                sumSq += residuals[i] * residuals[i];
                n++;
            }
        }
        return n == 0 ? 0.0 : Math.Sqrt(sumSq / n);
    }

    /// <summary>
    /// <c>fit_radial_ls</c>: (k1, k2, k3) by QR least squares of
    /// <c>obs − ideal = ideal·(k1·r² + k2·r⁴ + k3·r⁶)</c>, x and y rows stacked. Zeros with fewer than
    /// 3 inliers or a failed QR.
    /// </summary>
    internal static (double K1, double K2, double K3) FitRadialLs(IReadOnlyList<MatchedPoint> points, bool[] mask)
    {
        int inlierCount = CountTrue(mask);
        if (inlierCount < 3) return (0.0, 0.0, 0.0);

        int nrows = inlierCount * 2;
        DynMatrix a = DynMatrix.Zeros(nrows, 3);
        var b = new double[nrows];
        int row = 0;
        for (int i = 0; i < points.Count; i++)
        {
            if (!mask[i]) continue;
            MatchedPoint p = points[i];
            double r2 = (p.XIdeal * p.XIdeal) + (p.YIdeal * p.YIdeal);
            double r4 = r2 * r2;
            double r6 = r2 * r4;
            a[row, 0] = p.XIdeal * r2;
            a[row, 1] = p.XIdeal * r4;
            a[row, 2] = p.XIdeal * r6;
            b[row] = p.XObs - p.XIdeal;
            row++;
            a[row, 0] = p.YIdeal * r2;
            a[row, 1] = p.YIdeal * r4;
            a[row, 2] = p.YIdeal * r6;
            b[row] = p.YObs - p.YIdeal;
            row++;
        }
        double[] c = a.TrySolveQr(b, out double[] sol, out _) ? sol : new double[3];
        return (c[0], c[1], c[2]);
    }

    // ── Polynomial (SIP-like) distortion fitting ──

    /// <summary><c>poly_point_residuals</c>: per-point Euclidean residual of the forward polynomial.</summary>
    private static double[] PolyPointResiduals(IReadOnlyList<MatchedPoint> points, uint order, double scale, double[] a, double[] b)
    {
        var r = new double[points.Count];
        for (int i = 0; i < r.Length; i++)
        {
            MatchedPoint p = points[i];
            double u = p.XIdeal / scale;
            double v = p.YIdeal / scale;
            double rx = p.XObs - p.XIdeal - (PolynomialDistortion.EvalPoly(a, order, u, v) * scale);
            double ry = p.YObs - p.YIdeal - (PolynomialDistortion.EvalPoly(b, order, u, v) * scale);
            r[i] = Math.Sqrt((rx * rx) + (ry * ry));
        }
        return r;
    }

    /// <summary>
    /// <c>fit_polynomial_sigma_clip</c>: an initial forward least-squares fit, then sigma clipping at
    /// <c>median + k·σ</c> (MAD over all points) and refits until the mask settles.
    /// </summary>
    internal static PolyFitResult FitPolynomialSigmaClip(IReadOnlyList<MatchedPoint> points, uint order, double scale, DistortionFitConfig config)
    {
        int n = points.Count;
        int ncoeffs = (int)PolynomialDistortion.NumCoeffs(order);
        (uint P, uint Q)[] pairs = PolynomialDistortion.TermPairs(order);
        bool[] mask = new bool[n];
        Array.Fill(mask, true);
        uint iterations = 0;
        var a = new double[ncoeffs];
        var b = new double[ncoeffs];
        var scratch = new double[n];

        FitPolyLs(points, mask, pairs, scale, a, b);

        for (uint iter = 0; iter < config.MaxIterations; iter++)
        {
            iterations = iter + 1;
            double[] residuals = PolyPointResiduals(points, order, scale, a, b);
            residuals.CopyTo(scratch, 0);
            (double median, double sigma) = Stats.MedianMadSigma(scratch);
            if (sigma < 1e-12) break;

            double threshold = median + (config.SigmaClip * sigma);
            bool[] newMask = Threshold(residuals, threshold);
            // Keep the previous (usable) mask rather than commit a degenerate one.
            if (CountTrue(newMask) < ncoeffs) break;

            bool changed = !mask.AsSpan().SequenceEqual(newMask);
            mask = newMask;
            if (!changed) break;

            FitPolyLs(points, mask, pairs, scale, a, b);
        }
        return new PolyFitResult(a, b, mask, iterations);
    }

    /// <summary>
    /// <c>fit_poly_ls</c>: the forward polynomial (ideal → distorted) by QR least squares, each axis
    /// on its own. A failed solve (rank-deficient design) keeps that axis's previous coefficients.
    /// </summary>
    internal static void FitPolyLs(IReadOnlyList<MatchedPoint> points, bool[] mask, (uint P, uint Q)[] pairs, double scale, double[] aCoeffs, double[] bCoeffs)
    {
        int ncoeffs = pairs.Length;
        int nInliers = CountTrue(mask);
        if (nInliers < ncoeffs) return;

        DynMatrix a = DynMatrix.Zeros(nInliers, ncoeffs);
        var bx = new double[nInliers];
        var by = new double[nInliers];
        int row = 0;
        for (int i = 0; i < points.Count; i++)
        {
            if (!mask[i]) continue;
            MatchedPoint p = points[i];
            double u = p.XIdeal / scale;
            double v = p.YIdeal / scale;
            for (int j = 0; j < pairs.Length; j++)
            {
                a[row, j] = RustMath.Powi(u, (int)pairs[j].P) * RustMath.Powi(v, (int)pairs[j].Q);
            }
            bx[row] = (p.XObs - p.XIdeal) / scale;
            by[row] = (p.YObs - p.YIdeal) / scale;
            row++;
        }
        if (a.TrySolveQr(bx, out double[] cx, out _)) cx.AsSpan(0, ncoeffs).CopyTo(aCoeffs);
        if (a.TrySolveQr(by, out double[] cy, out _)) cy.AsSpan(0, ncoeffs).CopyTo(bCoeffs);
    }

    // ── Helpers ──

    /// <summary><c>build_id_lookup</c>: catalogue id → star index (a repeated id maps to its last index).</summary>
    internal static Dictionary<long, int> BuildIdLookup(SolverDatabase database)
    {
        long[] ids = database.StarCatalogIds;
        var d = new Dictionary<long, int>(ids.Length);
        for (int i = 0; i < ids.Length; i++) d[ids[i]] = i;
        return d;
    }

    /// <summary>
    /// <c>matched_pairs</c>: the solution's (centroid index, catalogue star index) pairs, zipping the two
    /// match arrays, skipping centroid indices past <paramref name="nCentroids"/> and unknown ids.
    /// </summary>
    internal static List<MatchPair> MatchedPairs(Solution sol, int nCentroids, Dictionary<long, int> idToIdx)
    {
        ReadOnlySpan<long> ids = sol.MatchedCatalogIds;
        ReadOnlySpan<int> cents = sol.MatchedCentroidIndices;
        int n = Math.Min(ids.Length, cents.Length);
        var pairs = new List<MatchPair>(n);
        for (int i = 0; i < n; i++)
        {
            int centIdx = cents[i];
            if ((uint)centIdx >= (uint)nCentroids) continue;
            if (idToIdx.TryGetValue(ids[i], out int starIdx)) pairs.Add(new MatchPair(centIdx, starIdx));
        }
        return pairs;
    }

    /// <summary>
    /// <c>project_matches</c>: one <see cref="MatchedPoint"/> per (centroid, star) pair — the observed
    /// centroid with the star projected through <paramref name="rot"/> at <paramref name="pixelScale"/>.
    /// Stars behind the camera and non-finite centroids are skipped.
    /// </summary>
    internal static void ProjectMatches(
        in Mat3f rot,
        ReadOnlySpan<MatchPair> pairs,
        ReadOnlySpan<Centroid> centroids,
        in StarVectors starVectors,
        double paritySign,
        double pixelScale,
        List<MatchedPoint> output)
    {
        foreach (MatchPair pair in pairs)
        {
            Centroid c = centroids[pair.Point];
            if (TryProjectToMatchedPoint(rot, starVectors.Get(pair.Cat), paritySign, pixelScale, c.X, c.Y, out MatchedPoint mp)) output.Add(mp);
        }
    }

    /// <summary>
    /// <c>project_to_matched_point</c>: the star's ideal pinhole pixel position paired with the
    /// observed centroid; false for a star behind the camera (<c>cam_z ≤ 0</c>) or a non-finite centroid.
    /// </summary>
    private static bool TryProjectToMatchedPoint(in Mat3f rot, in Vec3f sv, double paritySign, double pixelScale, double xObs, double yObs, out MatchedPoint mp)
    {
        mp = default;
        if (!(double.IsFinite(xObs) && double.IsFinite(yObs))) return false;
        Vec3f camV = rot * sv;
        if (camV.Z <= 0.0f) return false;
        double xIdeal = paritySign * camV.X / camV.Z / pixelScale;
        double yIdeal = (double)camV.Y / camV.Z / pixelScale;
        mp = new MatchedPoint(xObs, yObs, xIdeal, yIdeal);
        return true;
    }

    /// <summary><c>compute_corrected_rmse</c>: RMS of <c>undistort(obs) − ideal</c> over the inliers (null distortion: none).</summary>
    internal static double ComputeCorrectedRmse(IReadOnlyList<MatchedPoint> points, bool[] mask, Distortion? distortion)
    {
        double sumSq = 0.0;
        int count = 0;
        for (int i = 0; i < points.Count; i++)
        {
            if (!mask[i]) continue;
            MatchedPoint p = points[i];
            (double xu, double yu) = distortion is null ? (p.XObs, p.YObs) : distortion.Undistort(p.XObs, p.YObs);
            double dx = xu - p.XIdeal;
            double dy = yu - p.YIdeal;
            sumSq += (dx * dx) + (dy * dy);
            count++;
        }
        return count == 0 ? 0.0 : Math.Sqrt(sumSq / count);
    }

    private static bool[] Threshold(double[] residuals, double threshold)
    {
        var mask = new bool[residuals.Length];
        for (int i = 0; i < mask.Length; i++) mask[i] = residuals[i] <= threshold;
        return mask;
    }

    private static int CountTrue(ReadOnlySpan<bool> mask)
    {
        int n = 0;
        foreach (bool m in mask)
        {
            if (m) n++;
        }
        return n;
    }
}
