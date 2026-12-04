using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>
/// WCS TAN-projection iterative refinement (constrained): after the pattern match gives a seed
/// rotation, fit rotation angle θ and tangent-plane offset (dξ₀, dη₀) with the pixel scale locked by
/// the caller, alternating least squares, MAD outlier rejection and re-association.
/// </summary>
internal static class WcsRefine
{
    /// <summary>Tangent-plane offset convergence.</summary>
    private const double ConvergenceRad = 1e-12;

    /// <summary>Sigma-clip factor for MAD-based outlier rejection.</summary>
    private const double ClipNSigma = 3.0;

    // ── TAN projection ──

    /// <summary>
    /// <c>tan_project</c>: forward gnomonic projection of (ra, dec) onto the tangent plane at
    /// (crval_ra, crval_dec). False when the point is on or behind the tangent plane.
    /// </summary>
    public static bool TanProject(double ra, double dec, double crvalRa, double crvalDec, out double xi, out double eta)
    {
        double da = ra - crvalRa;
        double sinDec = Math.Sin(dec);
        double cosDec = Math.Cos(dec);
        double sinDec0 = Math.Sin(crvalDec);
        double cosDec0 = Math.Cos(crvalDec);
        double cosDa = Math.Cos(da);

        double denom = (sinDec * sinDec0) + (cosDec * cosDec0 * cosDa);
        if (denom <= 1e-12)
        {
            xi = 0.0;
            eta = 0.0;
            return false; // behind or on the tangent plane
        }
        xi = cosDec * Math.Sin(da) / denom;
        eta = ((sinDec * cosDec0) - (cosDec * sinDec0 * cosDa)) / denom;
        return true;
    }

    /// <summary><c>inverse_tan_project</c>: tangent plane (ξ, η) at CRVAL → (ra, dec), radians.</summary>
    public static (double Ra, double Dec) InverseTanProject(double xi, double eta, double crvalRa, double crvalDec)
    {
        double sinDec0 = Math.Sin(crvalDec);
        double cosDec0 = Math.Cos(crvalDec);
        double rhoSq = (xi * xi) + (eta * eta);
        if (rhoSq < 1e-30)
        {
            return (crvalRa, crvalDec); // on the reference point itself
        }
        double rho = Math.Sqrt(rhoSq);
        double c = Math.Atan(rho); // for TAN projection, c = atan(rho)
        double sinC = Math.Sin(c);
        double cosC = Math.Cos(c);
        double dec = Math.Asin(Math.Clamp((cosC * sinDec0) + (eta * sinC * cosDec0 / rho), -1.0, 1.0));
        double ra = crvalRa + Math.Atan2(xi * sinC, (rho * cosDec0 * cosC) - (eta * sinDec0 * sinC));
        return (ra, dec);
    }

    /// <summary><c>cd_inverse</c> (kept for tests in tetra3): the inverse of a 2×2 matrix, false if |det| &lt; 1e-30.</summary>
    internal static bool CdInverse(in Matrix2D cd, out Matrix2D inv)
    {
        double det = (cd.A00 * cd.A11) - (cd.A01 * cd.A10);
        if (Math.Abs(det) < 1e-30)
        {
            inv = default;
            return false;
        }
        double invDet = 1.0 / det;
        inv = new Matrix2D(cd.A11 * invDet, -cd.A01 * invDet, -cd.A10 * invDet, cd.A00 * invDet);
        return true;
    }

    /// <summary>
    /// <c>cd_from_theta</c>: <c>ps·R(θ)</c>, or <c>ps·R(θ)·diag(−1, 1)</c> with parity (the CD matrix
    /// maps observed pixel offsets).
    /// </summary>
    public static Matrix2D CdFromTheta(double theta, double pixelScale, bool parityFlip)
    {
        double cosT = Math.Cos(theta);
        double sinT = Math.Sin(theta);
        double ps = pixelScale;
        return parityFlip
            ? new Matrix2D(-ps * cosT, -ps * sinT, -ps * sinT, ps * cosT)
            : new Matrix2D(ps * cosT, -ps * sinT, ps * sinT, ps * cosT);
    }

    // ── 3×3 linear solve ──

    /// <summary>
    /// <c>solve_3x3</c>: Gaussian elimination with partial pivoting on a row-major 3×3
    /// <paramref name="a"/>. False when singular (pivot &lt; 1e-30) or non-finite.
    /// </summary>
    internal static bool Solve3x3(ReadOnlySpan<double> a, ReadOnlySpan<double> b, Span<double> x)
    {
        Span<double> m = stackalloc double[9];
        Span<double> rhs = stackalloc double[3];
        a[..9].CopyTo(m);
        b[..3].CopyTo(rhs);

        // Forward elimination with partial pivoting
        for (int col = 0; col < 3; col++)
        {
            double maxAbs = Math.Abs(m[(col * 3) + col]);
            int maxRow = col;
            for (int row = col + 1; row < 3; row++)
            {
                double v = Math.Abs(m[(row * 3) + col]);
                if (v > maxAbs)
                {
                    maxAbs = v;
                    maxRow = row;
                }
            }
            if (maxAbs < 1e-30 || !double.IsFinite(maxAbs)) return false; // singular, or NaN/inf contaminated

            if (maxRow != col)
            {
                for (int j = 0; j < 3; j++) (m[(col * 3) + j], m[(maxRow * 3) + j]) = (m[(maxRow * 3) + j], m[(col * 3) + j]);
                (rhs[col], rhs[maxRow]) = (rhs[maxRow], rhs[col]);
            }

            double pivot = m[(col * 3) + col];
            for (int row = col + 1; row < 3; row++)
            {
                double factor = m[(row * 3) + col] / pivot;
                for (int j = col; j < 3; j++) m[(row * 3) + j] -= factor * m[(col * 3) + j];
                rhs[row] -= factor * rhs[col];
            }
        }

        // Back substitution
        for (int i = 2; i >= 0; i--)
        {
            double sum = rhs[i];
            for (int j = i + 1; j < 3; j++) sum -= m[(i * 3) + j] * x[j];
            if (Math.Abs(m[(i * 3) + i]) < 1e-30) return false;
            x[i] = sum / m[(i * 3) + i];
        }
        return double.IsFinite(x[0]) && double.IsFinite(x[1]) && double.IsFinite(x[2]);
    }

    // ── Constrained prediction helpers ──

    /// <summary><c>predict_tanplane</c>: <c>ξ = ps·(cosθ·px − sinθ·py)</c>, <c>η = ps·(sinθ·px + cosθ·py)</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static (double Xi, double Eta) PredictTanplane(double px, double py, double cosT, double sinT, double ps) =>
        (ps * ((cosT * px) - (sinT * py)), ps * ((sinT * px) + (cosT * py)));

    /// <summary><c>predict_pixel</c> (kept for tests in tetra3): the inverse of <see cref="PredictTanplane"/>.</summary>
    internal static (double Px, double Py) PredictPixel(double xi, double eta, double cosT, double sinT, double invPs) =>
        (invPs * ((cosT * xi) + (sinT * eta)), invPs * ((-sinT * xi) + (cosT * eta)));

    /// <summary>
    /// <c>tan_project_vec</c>: TAN projection of a catalog unit vector onto the tangent plane spanned
    /// by <paramref name="basis"/> (rows <c>[e_ξ, e_η, boresight]</c>), written as tetra3 writes the
    /// dot products. False for a star on or behind the tangent plane.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TanProjectVec(in Float3 sv, in Double3x3 basis, out double xi, out double eta)
    {
        double v0 = sv.X, v1 = sv.Y, v2 = sv.Z;
        double denom = (basis.M20 * v0) + (basis.M21 * v1) + (basis.M22 * v2);
        if (denom <= 1e-12)
        {
            xi = 0.0;
            eta = 0.0;
            return false;
        }
        xi = ((basis.M00 * v0) + (basis.M01 * v1) + (basis.M02 * v2)) / denom;
        eta = ((basis.M10 * v0) + (basis.M11 * v1) + (basis.M12 * v2)) / denom;
        return true;
    }

    /// <summary>
    /// <c>accumulate_normal_equations</c>: one matched star's contribution to <c>AᵀA x = Aᵀb</c> for
    /// <c>[δθ, dξ₀, dη₀]</c>. <paramref name="ata"/> is row-major 3×3.
    /// </summary>
    private static void AccumulateNormalEquations(
        Span<double> ata,
        Span<double> atb,
        double px,
        double py,
        double cosT,
        double sinT,
        double ps,
        double rXi,
        double rEta)
    {
        double jXiTheta = ps * ((-sinT * px) - (cosT * py));
        double jEtaTheta = ps * ((cosT * px) - (sinT * py));
        Span<double> jxi = stackalloc double[3];
        Span<double> jeta = stackalloc double[3];
        jxi[0] = jXiTheta;
        jxi[1] = 1.0;
        jxi[2] = 0.0;
        jeta[0] = jEtaTheta;
        jeta[1] = 0.0;
        jeta[2] = 1.0;
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
            {
                ata[(i * 3) + j] += (jxi[i] * jxi[j]) + (jeta[i] * jeta[j]);
            }
            atb[i] += (jxi[i] * rXi) + (jeta[i] * rEta);
        }
    }

    /// <summary>
    /// <c>covariance_from_normal</c>: <c>σ²·(JᵀJ)⁻¹</c> with <c>σ² = Σr² / (2n − 3)</c>, symmetrised;
    /// the unconstrained matrix (+∞ diagonal) when dof &lt; 1 or the normal matrix is singular.
    /// </summary>
    internal static Double3x3 CovarianceFromNormal(ReadOnlySpan<double> ata, double sumR2, int nMatches)
    {
        Double3x3 unconstrained = new(double.PositiveInfinity, 0.0, 0.0, 0.0, double.PositiveInfinity, 0.0, 0.0, 0.0, double.PositiveInfinity);
        long dof = (2 * (long)nMatches) - 3;
        if (dof < 1) return unconstrained;
        double sigma2 = sumR2 / dof;
        Span<double> inv = stackalloc double[9];
        Span<double> e = stackalloc double[3];
        Span<double> x = stackalloc double[3];
        for (int col = 0; col < 3; col++)
        {
            e.Clear();
            e[col] = 1.0;
            if (!Solve3x3(ata, e, x)) return unconstrained;
            for (int row = 0; row < 3; row++) inv[(row * 3) + col] = x[row];
        }
        // Symmetrize (the two triangles differ only by solver rounding).
        Span<double> cov = stackalloc double[9];
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++) cov[(i * 3) + j] = sigma2 * 0.5 * (inv[(i * 3) + j] + inv[(j * 3) + i]);
        }
        return new Double3x3(cov[0], cov[1], cov[2], cov[3], cov[4], cov[5], cov[6], cov[7], cov[8]);
    }

    /// <summary>
    /// <c>normal_matrix</c>: <c>JᵀJ</c> of the 3-parameter fit over <paramref name="matches"/> at
    /// (θ, CRVAL), and the number of stars that projected validly.
    /// </summary>
    private static int NormalMatrix(
        ReadOnlySpan<MatchPair> matches,
        in StarVectors starVectors,
        ReadOnlySpan<(double X, double Y)> centroidsPx,
        double theta,
        double crvalRa,
        double crvalDec,
        double ps,
        Span<double> ata)
    {
        double cosT = Math.Cos(theta);
        double sinT = Math.Sin(theta);
        Double3x3 basis = TanBasis(crvalRa, crvalDec);
        ata.Clear();
        Span<double> atb = stackalloc double[3];
        atb.Clear();
        int n = 0;
        foreach (MatchPair mp in matches)
        {
            if (!TanProjectVec(starVectors.Get(mp.Cat), basis, out _, out _)) continue;
            (double px, double py) = centroidsPx[mp.Point];
            AccumulateNormalEquations(ata, atb, px, py, cosT, sinT, ps, 0.0, 0.0);
            n++;
        }
        return n;
    }

    // ── Main refinement entry point ──

    /// <summary><c>residual_median_sigma</c>: median and MAD-derived σ of the residual values.</summary>
    private static (double Median, double Sigma) ResidualMedianSigma(ReadOnlySpan<(int MatchIdx, double Residual)> residuals, WcsScratch s)
    {
        double[] vals = ScratchArray.Ensure(ref s.ResVals, residuals.Length);
        for (int i = 0; i < residuals.Length; i++) vals[i] = residuals[i].Residual;
        return Stats.MedianMadSigma(vals.AsSpan(0, residuals.Length));
    }

    /// <summary>
    /// <c>mad_clip_matches</c>: keep the matches whose residual is within <c>median + 3σ</c>. True
    /// (and <paramref name="keep"/> filled) only when the clip removed something and at least 4 survive.
    /// </summary>
    private static bool MadClipMatches(
        ReadOnlySpan<(int MatchIdx, double Residual)> residuals,
        ReadOnlySpan<MatchPair> matches,
        double median,
        double sigmaEst,
        ScratchList<MatchPair> keep)
    {
        double clipThreshold = median + (ClipNSigma * sigmaEst);
        keep.Clear();
        foreach ((int matchIdx, double residual) in residuals)
        {
            if (residual <= clipThreshold) keep.Add(matches[matchIdx]);
        }
        return keep.Count < matches.Length && keep.Count >= 4;
    }

    /// <summary>
    /// <c>compute_residuals</c>: tangent-plane residual magnitude per match under (θ, CRVAL), as
    /// <c>(match_idx, residual_rad)</c>; matches projecting behind the tangent plane are skipped.
    /// </summary>
    private static void ComputeResiduals(
        ReadOnlySpan<MatchPair> matches,
        in StarVectors starVectors,
        ReadOnlySpan<(double X, double Y)> centroidsPx,
        double theta,
        double crvalRa,
        double crvalDec,
        double ps,
        ScratchList<(int MatchIdx, double Residual)> residuals)
    {
        double cosT = Math.Cos(theta);
        double sinT = Math.Sin(theta);
        Double3x3 basis = TanBasis(crvalRa, crvalDec);
        residuals.Clear();
        for (int matchIdx = 0; matchIdx < matches.Length; matchIdx++)
        {
            MatchPair mp = matches[matchIdx];
            if (TanProjectVec(starVectors.Get(mp.Cat), basis, out double xiCat, out double etaCat))
            {
                (double px, double py) = centroidsPx[mp.Point];
                (double xiPred, double etaPred) = PredictTanplane(px, py, cosT, sinT, ps);
                double dxi = xiPred - xiCat;
                double deta = etaPred - etaCat;
                residuals.Add((matchIdx, Math.Sqrt((dxi * dxi) + (deta * deta))));
            }
        }
    }

    /// <summary>
    /// <c>ls_fit_once</c>: one least-squares pass for <c>[δθ, dξ₀, dη₀]</c>. False if fewer than 3
    /// matches project validly or the normal equations are singular.
    /// </summary>
    private static bool LsFitOnce(
        ReadOnlySpan<MatchPair> matches,
        in StarVectors starVectors,
        ReadOnlySpan<(double X, double Y)> centroidsPx,
        double theta,
        double crvalRa,
        double crvalDec,
        double ps,
        Span<double> sol)
    {
        double cosT = Math.Cos(theta);
        double sinT = Math.Sin(theta);
        Double3x3 basis = TanBasis(crvalRa, crvalDec);
        Span<double> ata = stackalloc double[9];
        Span<double> atb = stackalloc double[3];
        ata.Clear();
        atb.Clear();
        uint nValid = 0;
        foreach (MatchPair mp in matches)
        {
            if (!TanProjectVec(starVectors.Get(mp.Cat), basis, out double xiCat, out double etaCat)) continue;
            (double px, double py) = centroidsPx[mp.Point];
            (double xiPred, double etaPred) = PredictTanplane(px, py, cosT, sinT, ps);
            AccumulateNormalEquations(ata, atb, px, py, cosT, sinT, ps, xiCat - xiPred, etaCat - etaPred);
            nValid++;
        }
        if (nValid < 3) return false;
        return Solve3x3(ata, atb, sol);
    }

    /// <summary>
    /// <c>wcs_refine</c>: constrained iterative WCS TAN-projection refinement from the seed
    /// <paramref name="initialRotation"/> and <paramref name="initialMatches"/>, with the pixel scale
    /// locked to <paramref name="pixelScale"/>. <paramref name="centroidsPx"/> are CRPIX-subtracted,
    /// undistorted, parity-applied pixel coordinates in brightness order.
    /// </summary>
    public static WcsRefineResult Refine(
        in Float3x3 initialRotation,
        ReadOnlySpan<MatchPair> initialMatches,
        ReadOnlySpan<(double X, double Y)> centroidsPx,
        in StarVectors starVectors,
        StarCatalog starCatalog,
        double pixelScale,
        bool parityFlip,
        float matchRadiusRad,
        int maxMatchCentroids,
        uint maxIterations,
        WcsScratch s)
    {
        double ps = pixelScale;
        double invPs = 1.0 / ps; // focal_length_px

        // ── Step 0: initial CRVAL and θ from the SVD rotation ──
        // Boresight in ICRS = Rᵀ·[0, 0, 1] = third row of R.
        double bx = initialRotation.M20;
        double by = initialRotation.M21;
        double bz = initialRotation.M22;
        double crvalRa = Math.Atan2(by, bx);
        // f32 rotation rows can round a hair past ±1; asin would return NaN.
        double crvalDec = Math.Asin(Math.Clamp(bz, -1.0, 1.0));

        // Camera +X direction in ICRS = first row of R.
        var camXIcrs = new Double3(initialRotation.M00, initialRotation.M01, initialRotation.M02);
        double sinA = Math.Sin(crvalRa);
        double cosA = Math.Cos(crvalRa);
        double sinD = Math.Sin(crvalDec);
        double cosD = Math.Cos(crvalDec);
        var eXi = new Double3(-sinA, cosA, 0.0);
        var eEta = new Double3(-sinD * cosA, -sinD * sinA, cosD);
        double xiComp = camXIcrs.Dot(eXi);
        double etaComp = camXIcrs.Dot(eEta);
        double theta = Math.Atan2(etaComp, xiComp);

        if (Log.For(LogLevel.Debug) is { } log)
        {
            Log.WcsInitial(
                log, FloatMath.ToDegrees(crvalRa), FloatMath.ToDegrees(crvalDec), FloatMath.ToDegrees(theta), ps,
                initialMatches.Length, centroidsPx.Length);
        }

        // ── Working state ──
        ScratchList<MatchPair> current = s.Current;
        current.CopyFrom(initialMatches);

        // Phase-D search geometry is constant across iterations.
        double maxCentDistPx = 0.0;
        foreach ((double x, double y) in centroidsPx) maxCentDistPx = double.MaxNumber(maxCentDistPx, Math.Sqrt((x * x) + (y * y)));
        double searchRadius = double.MaxNumber(ps * maxCentDistPx * 1.5, (double)matchRadiusRad * 2.0);

        // Phase-D re-association cache, keyed by (boresight, θ).
        double requeryMargin = (double)matchRadiusRad * 2.0;
        double requeryCos = Math.Cos(requeryMargin);
        bool haveCache = false;
        Double3 cacheBoresight = default;
        double cacheTheta = 0.0;
        int cacheCount = 0;

        ScratchList<Predicted<double>> predicted = s.Predicted;
        Span<double> sol = stackalloc double[3];

        // ── Outer refinement loop ──
        for (uint outerIter = 0; outerIter < maxIterations; outerIter++)
        {
            Profiling.Count(ProfileBucket.WcsOuter, 1);
            // ── Phase A: LS fit (δθ, dξ₀, dη₀) ──
            for (int innerIter = 0; innerIter < 10; innerIter++)
            {
                if (current.Count < 3) break;
                Profiling.Count(ProfileBucket.WcsInner, 1);
                if (!LsFitOnce(current.Span, starVectors, centroidsPx, theta, crvalRa, crvalDec, ps, sol))
                {
                    if (Log.For(LogLevel.Debug) is { } fitLog) Log.WcsLsFitFailed(fitLog);
                    break;
                }
                double dTheta = sol[0], dxi0 = sol[1], deta0 = sol[2];
                theta += dTheta;
                (crvalRa, crvalDec) = InverseTanProject(dxi0, deta0, crvalRa, crvalDec);
                if (Log.For(LogLevel.Debug) is { } innerLog) Log.WcsInner(innerLog, innerIter, FloatMath.ToDegrees(dTheta), dxi0, deta0);
                if (Math.Abs(dTheta) < 1e-10 && Math.Abs(dxi0) + Math.Abs(deta0) < ConvergenceRad) break;
            }

            // ── Phase B: residuals ──
            ComputeResiduals(current.Span, starVectors, centroidsPx, theta, crvalRa, crvalDec, ps, s.Residuals);
            bool haveMad = s.Residuals.Count >= 6;
            (double median, double sigmaEst) = haveMad ? ResidualMedianSigma(s.Residuals.Span, s) : (0.0, 0.0);

            // ── Phase C: MAD-based outlier rejection ──
            if (haveMad && MadClipMatches(s.Residuals.Span, current.Span, median, sigmaEst, s.Keep))
            {
                if (Log.For(LogLevel.Debug) is { } clipLog)
                {
                    Log.WcsMadClip(clipLog, outerIter, current.Count, s.Keep.Count, sigmaEst, median + (ClipNSigma * sigmaEst));
                }
                current.CopyFrom(s.Keep.Span);
            }

            // ── Phase D: re-associate ──
            double radiusPx = (double)matchRadiusRad / ps;
            double adaptiveRadiusPx = haveMad ? double.MinNumber(double.MaxNumber(5.0 * sigmaEst / ps, 2.5), radiusPx) : radiusPx;
            double pruneR = maxCentDistPx + radiusPx;
            double pruneR2 = pruneR * pruneR;
            double marginPx = requeryMargin / ps;
            double keepR = pruneR + (3.0 * marginPx);
            double keepR2 = keepR * keepR;
            double thetaMargin = marginPx / keepR;

            var boresight = new Double3(Math.Cos(crvalDec) * Math.Cos(crvalRa), Math.Cos(crvalDec) * Math.Sin(crvalRa), Math.Sin(crvalDec));
            bool needQuery = !haveCache
                || cacheBoresight.Dot(boresight) < requeryCos
                || Math.Abs(theta - cacheTheta) > thetaMargin;
            if (needQuery)
            {
                long queryT0 = Profiling.Start();
                int n = starCatalog.QueryIndicesFromUvecCached(
                    new Float3((float)boresight.X, (float)boresight.Y, (float)boresight.Z),
                    (float)(searchRadius + requeryMargin),
                    starVectors.Base,
                    s.Query);
                Profiling.Stop(ProfileBucket.WcsReassocQuery, queryT0);
                Profiling.Count(ProfileBucket.WcsReassocCall, 1);
                Profiling.Count(ProfileBucket.WcsReassocStars, (ulong)n);
                s.Query.AsSpan().CopyTo(ScratchArray.Ensure(ref s.Cache, n));
                cacheCount = n;
                haveCache = true;
                cacheBoresight = boresight;
                cacheTheta = theta;
            }

            // Project each cached star to pixels with the camera rows of the current fit; on the
            // fresh-query pass, prune the cache to keep_r.
            Double3x3 rows = CameraRowsF64(theta, crvalRa, crvalDec);
            long projectT0 = Profiling.Start();
            predicted.Clear();
            int[] cache = s.Cache;
            int kept = 0;
            for (int k = 0; k < cacheCount; k++)
            {
                int catIdx = cache[k];
                Float3 sv = starVectors.Get(catIdx);
                double v0 = sv.X, v1 = sv.Y, v2 = sv.Z;
                double z = (rows.M20 * v0) + (rows.M21 * v1) + (rows.M22 * v2);
                if (z <= 1e-12) continue; // behind or on the tangent plane
                double predX = invPs * ((rows.M00 * v0) + (rows.M01 * v1) + (rows.M02 * v2)) / z;
                double predY = invPs * ((rows.M10 * v0) + (rows.M11 * v1) + (rows.M12 * v2)) / z;
                double r2 = (predX * predX) + (predY * predY);
                if (r2 <= pruneR2) predicted.Add(new Predicted<double>(catIdx, predX, predY));
                if (needQuery && r2 <= keepR2) cache[kept++] = catIdx;
            }
            if (needQuery) cacheCount = kept;
            Profiling.Stop(ProfileBucket.WcsReassocProject, projectT0);

            long matchT0 = Profiling.Start();
            ReadOnlySpan<MatchPair> newMatches = Matching.GreedyUniqueMatches(
                centroidsPx, maxMatchCentroids, predicted.Span, adaptiveRadiusPx * adaptiveRadiusPx, s.Match);
            Profiling.Stop(ProfileBucket.WcsReassocMatch, matchT0);

            if (newMatches.Length >= 4 && !SameSet(newMatches, current.Span, s))
            {
                if (Log.For(LogLevel.Debug) is { } reassocLog)
                {
                    Log.WcsReassociate(reassocLog, outerIter, current.Count, newMatches.Length, adaptiveRadiusPx);
                }
                current.CopyFrom(newMatches);
                continue;
            }

            // Converged: re-association produced no change this iteration.
            if (Log.For(LogLevel.Debug) is { } convergedLog) Log.WcsConverged(convergedLog, outerIter);
            break;
        }

        // ── Final MAD clip passes (clip-only, no re-association) ──
        for (int clipPass = 0; clipPass < 3; clipPass++)
        {
            if (current.Count < 6) break;
            ComputeResiduals(current.Span, starVectors, centroidsPx, theta, crvalRa, crvalDec, ps, s.Residuals);
            if (s.Residuals.Count < 6) break;
            (double median, double sigmaEst) = ResidualMedianSigma(s.Residuals.Span, s);
            if (!MadClipMatches(s.Residuals.Span, current.Span, median, sigmaEst, s.Keep)) break;
            if (Log.For(LogLevel.Debug) is { } finalClipLog) Log.WcsFinalClip(finalClipLog, clipPass, current.Count, s.Keep.Count);
            current.CopyFrom(s.Keep.Span);

            // Re-fit theta + CRVAL on the cleaned set (one LS pass)
            if (LsFitOnce(current.Span, starVectors, centroidsPx, theta, crvalRa, crvalDec, ps, sol))
            {
                theta += sol[0];
                (crvalRa, crvalDec) = InverseTanProject(sol[1], sol[2], crvalRa, crvalDec);
            }
        }

        // ── Final residual statistics ──
        ComputeResiduals(current.Span, starVectors, centroidsPx, theta, crvalRa, crvalDec, ps, s.Residuals);
        double sumR2 = 0.0;
        foreach ((int _, double r) in s.Residuals.Span) sumR2 += r * r;
        double rmse = s.Residuals.Count == 0 ? 0.0 : Math.Sqrt(sumR2 / s.Residuals.Count);

        // Parameter covariance at the converged fit.
        Span<double> ata = stackalloc double[9];
        int nFit = NormalMatrix(current.Span, starVectors, centroidsPx, theta, crvalRa, crvalDec, ps, ata);
        Double3x3 covariance = CovarianceFromNormal(ata, sumR2, nFit);

        // The p90 / max order statistics exist only for the debug message, so the sort runs only then.
        if (Log.For(LogLevel.Debug) is { } doneLog)
        {
            int nr = s.Residuals.Count;
            double[] sortedRes = ScratchArray.Ensure(ref s.ResVals, nr);
            for (int i = 0; i < nr; i++) sortedRes[i] = s.Residuals.Span[i].Residual;
            Array.Sort(sortedRes, 0, nr);
            double p90e = nr == 0 ? 0.0 : sortedRes[(int)(0.9 * (double)(nr - 1))];
            double maxErr = nr == 0 ? 0.0 : sortedRes[nr - 1];
            Log.WcsDone(
                doneLog, current.Count, FloatMath.ToDegrees(theta), FloatMath.ToDegrees(rmse) * 3600.0,
                FloatMath.ToDegrees(p90e) * 3600.0, FloatMath.ToDegrees(maxErr) * 3600.0);
        }

        return new WcsRefineResult
        {
            CdMatrix = CdFromTheta(theta, ps, parityFlip),
            CrvalRa = crvalRa,
            CrvalDec = crvalDec,
            ThetaRad = theta,
            PixelScale = ps,
            Matches = current.Span,
            RmseRad = rmse,
            Covariance = covariance,
        };
    }

    /// <summary>Whether two match lists hold the same pairs (tetra3 sorts copies of both and compares).</summary>
    private static bool SameSet(ReadOnlySpan<MatchPair> a, ReadOnlySpan<MatchPair> b, WcsScratch s)
    {
        if (a.Length != b.Length) return false;
        Span<ulong> ka = ScratchArray.Ensure(ref s.SortedA, a.Length).AsSpan(0, a.Length);
        Span<ulong> kb = ScratchArray.Ensure(ref s.SortedB, b.Length).AsSpan(0, b.Length);
        for (int i = 0; i < a.Length; i++)
        {
            ka[i] = ((ulong)(uint)a[i].Point << 32) | (uint)a[i].Cat;
            kb[i] = ((ulong)(uint)b[i].Point << 32) | (uint)b[i].Cat;
        }
        // Equal keys are identical values, so an unstable sort is unobservable here.
        ka.Sort();
        kb.Sort();
        return ka.SequenceEqual(kb);
    }

    /// <summary>
    /// <c>rotation_from_theta_crval</c>: the ICRS→camera rotation (rows <c>[cam_x, cam_y,
    /// boresight]</c>) of the constrained fit, computed in f64 and cast to f32. Always proper.
    /// </summary>
    public static Float3x3 RotationFromThetaCrval(double theta, double crvalRa, double crvalDec) =>
        CameraRowsF64(theta, crvalRa, crvalDec).ToFloat3x3();

    /// <summary><c>tan_basis</c>: <c>[e_ξ, e_η, boresight]</c> at CRVAL (the camera rows at θ = 0).</summary>
    private static Double3x3 TanBasis(double crvalRa, double crvalDec) => CameraRowsF64(0.0, crvalRa, crvalDec);

    /// <summary><c>camera_rows_f64</c>: <c>cam_x = normalize(cosθ·e_ξ + sinθ·e_η)</c>, <c>cam_y = normalize(−sinθ·e_ξ + cosθ·e_η)</c>, boresight.</summary>
    private static Double3x3 CameraRowsF64(double theta, double crvalRa, double crvalDec)
    {
        double sinA = Math.Sin(crvalRa);
        double cosA = Math.Cos(crvalRa);
        double sinD = Math.Sin(crvalDec);
        double cosD = Math.Cos(crvalDec);

        var eXi = new Double3(-sinA, cosA, 0.0);
        var eEta = new Double3(-sinD * cosA, -sinD * sinA, cosD);
        var boresight = new Double3(cosD * cosA, cosD * sinA, sinD);

        double cosT = Math.Cos(theta);
        double sinT = Math.Sin(theta);
        Double3 camX = ((eXi * cosT) + (eEta * sinT)).Normalize();
        Double3 camY = ((eXi * -sinT) + (eEta * cosT)).Normalize();
        return Double3x3.FromRows(camX, camY, boresight);
    }

    /// <summary>
    /// <c>wcs_to_rotation</c>: the ICRS→camera rotation, FOV and parity from a CD matrix and CRVAL.
    /// For <c>det(CD) &lt; 0</c> the observed +X column is negated so the rows stay right-handed.
    /// </summary>
    public static (Float3x3 Rotation, float FovRad, bool ParityFlip) WcsToRotation(in Matrix2D cd, double crvalRa, double crvalDec, uint imageWidth)
    {
        double sinA = Math.Sin(crvalRa);
        double cosA = Math.Cos(crvalRa);
        double sinD = Math.Sin(crvalDec);
        double cosD = Math.Cos(crvalDec);

        var eXi = new Double3(-sinA, cosA, 0.0);
        var eEta = new Double3(-sinD * cosA, -sinD * sinA, cosD);
        var boresight = new Double3(cosD * cosA, cosD * sinA, sinD);

        double detCd = (cd.A00 * cd.A11) - (cd.A01 * cd.A10);
        bool parityFlip = detCd < 0.0;

        Double3 camXRaw = parityFlip ? -((eXi * cd.A00) + (eEta * cd.A10)) : (eXi * cd.A00) + (eEta * cd.A10);
        Double3 camYRaw = (eXi * cd.A01) + (eEta * cd.A11);
        Double3 camX = camXRaw.Normalize();
        Double3 camY = camYRaw.Normalize();
        Float3x3 rot = Double3x3.FromRows(camX, camY, boresight).ToFloat3x3();

        double psX = camXRaw.Norm(); // radians per pixel
        float fov = (float)(2.0 * Math.Atan((psX * imageWidth) / 2.0));
        return (rot, fov, parityFlip);
    }
}
