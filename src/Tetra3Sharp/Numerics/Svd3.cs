// Ported to C# from numeris 0.6.0 (src/linalg/svd.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/linalg/symmetric_eigen.rs), MIT; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Numerics;

/// <summary>
/// numeris <c>Matrix3&lt;f64&gt;::svd()</c>, specialised to 3×3 real matrices: pre-scaling by the
/// largest |element|, Householder bidiagonalisation, Golub–Kahan implicit-shift QR with a 5ε
/// deflation threshold, sign fix and a descending selection sort, exactly as numeris orders them.
/// The only failure is numeris's <c>ConvergenceFailure</c> (more than 30·3 = 90 QR sweeps). There is
/// no rank or finiteness check: a zero matrix succeeds with U = V = I and S = 0, as in numeris.
/// Scratch is column-major (<c>[col * 3 + row]</c>), as numeris stores it. Allocation-free.
/// </summary>
internal static class Svd3
{
    private const int M = 3;
    private const int N = 3;
    private const double Eps = RustMath.F64Epsilon;

    /// <summary>
    /// <c>a.svd()</c>: on success <c>a = U · diag(S) · Vᵀ</c> with S non-negative and descending.
    /// Returns false where numeris returns <c>Err(ConvergenceFailure)</c>.
    /// </summary>
    public static bool TryDecompose(in Mat3d a, out Mat3d u, out Vec3d singularValues, out Mat3d vt)
    {
        Span<double> work = stackalloc double[M * N];
        Span<double> uu = stackalloc double[M * M];
        Span<double> vv = stackalloc double[N * N];
        Span<double> diag = stackalloc double[N];
        Span<double> offDiag = stackalloc double[N]; // only the first N − 1 are used

        for (int col = 0; col < N; col++)
        {
            for (int row = 0; row < M; row++)
            {
                work[(col * M) + row] = a[row, col];
            }
        }

        // Pre-scale by the max absolute element to prevent overflow/underflow.
        double amax = 0.0;
        for (int col = 0; col < N; col++)
        {
            for (int row = 0; row < M; row++)
            {
                double v = Math.Abs(work[(col * M) + row]);
                if (v > amax) amax = v;
            }
        }
        bool hasScale = amax > 0.0;
        if (hasScale)
        {
            double invAmax = 1.0 / amax;
            for (int col = 0; col < N; col++)
            {
                for (int row = 0; row < M; row++)
                {
                    work[(col * M) + row] = work[(col * M) + row] * invAmax;
                }
            }
        }

        Bidiagonalize(work, diag, offDiag, uu, vv);
        if (!BidiagonalQr(diag, offDiag[..(N - 1)], uu, vv, 30 * Math.Max(M, N)))
        {
            u = default;
            singularValues = default;
            vt = default;
            return false;
        }

        if (hasScale)
        {
            for (int i = 0; i < N; i++) diag[i] = diag[i] * amax;
        }

        u = FromColMajor(uu);
        singularValues = new Vec3d(diag[0], diag[1], diag[2]);
        // Vᵀ (= Vᴴ for reals): vt[i, j] = v[j, i].
        vt = FromColMajor(vv).Transpose();
        return true;
    }

    /// <summary>
    /// The Wahba step of tetra3's <c>wahba_rotation</c> after the SVD: <c>R = U · Vᵀ</c> (no
    /// determinant correction; its sign is the parity signal). False when the SVD fails.
    /// </summary>
    public static bool TryRotationUVt(in Mat3d h, out Mat3d r)
    {
        if (!TryDecompose(h, out Mat3d u, out _, out Mat3d vt))
        {
            r = default;
            return false;
        }
        r = u * vt;
        return true;
    }

    private static Mat3d FromColMajor(ReadOnlySpan<double> m) => new(
        m[0], m[3], m[6],
        m[1], m[4], m[7],
        m[2], m[5], m[8]);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Ix(int row, int col, int nrows) => (col * nrows) + row;

    /// <summary>numeris <c>bidiagonalize</c> with <c>compute_u = compute_v = true</c>.</summary>
    private static void Bidiagonalize(Span<double> a, Span<double> diag, Span<double> offDiag, Span<double> u, Span<double> v)
    {
        // U = I_m, V = I_n
        for (int i = 0; i < M; i++)
        {
            for (int j = 0; j < M; j++) u[Ix(i, j, M)] = i == j ? 1.0 : 0.0;
        }
        for (int i = 0; i < N; i++)
        {
            for (int j = 0; j < N; j++) v[Ix(i, j, N)] = i == j ? 1.0 : 0.0;
        }

        for (int k = 0; k < N; k++)
        {
            // ── Left Householder: zero out a[k+1:m, k] ──
            double normSq = 0.0;
            for (int r = k; r < M; r++)
            {
                double val = a[Ix(r, k, M)];
                normSq = normSq + (val * val);
            }

            if (normSq > Eps * Eps)
            {
                double norm = Math.Sqrt(normSq);
                double akk = a[Ix(k, k, M)];
                double alpha = Math.Abs(akk);

                double sigma = alpha < Eps ? norm : norm * (akk / alpha);

                double v0 = akk + sigma;
                a[Ix(k, k, M)] = v0;

                for (int r = k + 1; r < M; r++)
                {
                    a[Ix(r, k, M)] = a[Ix(r, k, M)] / v0;
                }

                double tau = v0 / sigma;

                // A[k:m, k+1:n] -= tau * v * (vᴴ * A). The conjugated dot over rows k+1.. is
                // shorter than numeris's SIMD cutoff (8), so it is the scalar loop from zero; the
                // AXPY is likewise the scalar `y[i] = y[i] - alpha * x[i]`.
                for (int j = k + 1; j < N; j++)
                {
                    double dot = a[Ix(k, j, M)]; // v[0] = 1 (implicit)
                    double acc = 0.0;
                    for (int i = k + 1; i < M; i++)
                    {
                        acc = acc + (a[Ix(i, k, M)] * a[Ix(i, j, M)]);
                    }
                    dot = (dot + acc) * tau;
                    for (int i = k + 1; i < M; i++)
                    {
                        a[Ix(i, j, M)] = a[Ix(i, j, M)] - (dot * a[Ix(i, k, M)]);
                    }
                    a[Ix(k, j, M)] = a[Ix(k, j, M)] - dot;
                }

                // U = U * H_L = U * (I - tau * v * vᴴ)
                for (int row = 0; row < M; row++)
                {
                    double dot = u[Ix(row, k, M)];
                    for (int i = k + 1; i < M; i++)
                    {
                        dot = dot + (u[Ix(row, i, M)] * a[Ix(i, k, M)]);
                    }
                    dot = dot * tau;

                    u[Ix(row, k, M)] = u[Ix(row, k, M)] - dot;
                    for (int i = k + 1; i < M; i++)
                    {
                        double viConj = a[Ix(i, k, M)];
                        u[Ix(row, i, M)] = u[Ix(row, i, M)] - (dot * viConj);
                    }
                }

                diag[k] = 0.0 - sigma;
            }
            else
            {
                diag[k] = a[Ix(k, k, M)];
            }

            // ── Right Householder: zero out a[k, k+2:n] ──
            if (k + 2 <= N - 1)
            {
                double normSqR = 0.0;
                for (int j = k + 1; j < N; j++)
                {
                    double val = a[Ix(k, j, M)];
                    normSqR = normSqR + (val * val);
                }

                if (normSqR > Eps * Eps)
                {
                    double norm = Math.Sqrt(normSqR);
                    double akk1 = a[Ix(k, k + 1, M)];
                    double alpha = Math.Abs(akk1);

                    double sigma = alpha < Eps ? norm : norm * (akk1 / alpha);

                    double v0 = akk1 + sigma;
                    a[Ix(k, k + 1, M)] = v0;

                    for (int j = k + 2; j < N; j++)
                    {
                        double val = a[Ix(k, j, M)] / v0;
                        a[Ix(k, j, M)] = val;
                    }

                    double tau = v0 / sigma;

                    // Apply from the right to rows k+1..m
                    for (int i = k + 1; i < M; i++)
                    {
                        double dot = a[Ix(i, k + 1, M)];
                        for (int j = k + 2; j < N; j++)
                        {
                            dot = dot + (a[Ix(i, j, M)] * a[Ix(k, j, M)]);
                        }
                        dot = dot * tau;

                        a[Ix(i, k + 1, M)] = a[Ix(i, k + 1, M)] - dot;
                        for (int j = k + 2; j < N; j++)
                        {
                            double vjConj = a[Ix(k, j, M)];
                            a[Ix(i, j, M)] = a[Ix(i, j, M)] - (dot * vjConj);
                        }
                    }

                    // V = V * H_R
                    for (int row = 0; row < N; row++)
                    {
                        double dot = v[Ix(row, k + 1, N)];
                        for (int j = k + 2; j < N; j++)
                        {
                            dot = dot + (v[Ix(row, j, N)] * a[Ix(k, j, M)]);
                        }
                        dot = dot * tau;

                        v[Ix(row, k + 1, N)] = v[Ix(row, k + 1, N)] - dot;
                        for (int j = k + 2; j < N; j++)
                        {
                            double vjConj = a[Ix(k, j, M)];
                            v[Ix(row, j, N)] = v[Ix(row, j, N)] - (dot * vjConj);
                        }
                    }

                    offDiag[k] = 0.0 - sigma;
                }
                else
                {
                    offDiag[k] = a[Ix(k, k + 1, M)];
                }
            }
            else if (k + 1 < N)
            {
                offDiag[k] = a[Ix(k, k + 1, M)];
            }
        }
    }

    /// <summary>numeris <c>givens</c>: (c, s, r) with [c, s; −s, c]·[a; b] = [r; 0] (LAPACK DLARTG pattern).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (double C, double S, double R) Givens(double a, double b)
    {
        if (b == 0.0)
        {
            return (1.0, 0.0, a);
        }
        else if (a == 0.0)
        {
            double s = b >= 0.0 ? 1.0 : 0.0 - 1.0;
            return (0.0, s, Math.Abs(b));
        }
        else
        {
            // Rust f64::hypot is the platform libm hypot; double.Hypot may differ by an ulp (libm drift).
            double r = double.Hypot(a, b);
            return (a / r, b / r, r);
        }
    }

    /// <summary>numeris <c>bidiagonal_qr</c> with <c>compute_u = compute_v = true</c>. False on convergence failure.</summary>
    private static bool BidiagonalQr(Span<double> diag, Span<double> offDiag, Span<double> u, Span<double> v, int maxIter)
    {
        int n = diag.Length;
        const int mu = M; // u.nrows()
        const int nv = N; // v.nrows()

        // 5× machine epsilon deflation threshold, scaled by the global σ_max.
        const double five = 1.0 + 1.0 + 1.0 + 1.0 + 1.0;
        double eps = Eps * five;
        double sigmaMax = 0.0;
        for (int i = 0; i < n; i++)
        {
            double av = Math.Abs(diag[i]);
            if (av > sigmaMax) sigmaMax = av;
        }
        double threshold = eps * sigmaMax;

        int iter = 0;
        int hi = n - 1;

        while (hi > 0)
        {
            // Deflation: trailing off-diagonal negligible
            if (Math.Abs(offDiag[hi - 1]) <= threshold)
            {
                offDiag[hi - 1] = 0.0;
                hi -= 1;
                continue;
            }

            // Find lo: start of the unreduced block
            int lo = hi - 1;
            while (lo > 0)
            {
                if (Math.Abs(offDiag[lo - 1]) <= threshold)
                {
                    offDiag[lo - 1] = 0.0;
                    break;
                }
                lo -= 1;
            }

            iter += 1;
            if (iter > maxIter)
            {
                return false;
            }

            // A (near-)zero diagonal entry: chase its off-diagonal off the bottom with left rotations.
            bool foundZero = false;
            for (int idx = lo; idx < hi; idx++)
            {
                if (Math.Abs(diag[idx]) <= eps)
                {
                    diag[idx] = 0.0;
                    double z = offDiag[idx];
                    offDiag[idx] = 0.0;
                    for (int j = idx + 1; j <= hi; j++)
                    {
                        (double c, double s, _) = Givens(diag[j], z);
                        diag[j] = (c * diag[j]) + (s * z);
                        if (j < hi)
                        {
                            z = 0.0 - (s * offDiag[j]);
                            offDiag[j] = c * offDiag[j];
                        }
                        for (int row = 0; row < mu; row++)
                        {
                            double uj = u[Ix(row, j, M)];
                            double ui = u[Ix(row, idx, M)];
                            u[Ix(row, j, M)] = (c * uj) + (s * ui);
                            u[Ix(row, idx, M)] = (c * ui) - (s * uj);
                        }
                    }
                    foundZero = true;
                    break;
                }
            }
            if (foundZero)
            {
                continue;
            }

            // Wilkinson shift from the trailing 2×2 of BᵀB
            double dHi = diag[hi];
            double dHi1 = diag[hi - 1];
            double eHi1 = offDiag[hi - 1];
            double eHi2 = hi >= 2 && hi - 2 >= lo ? offDiag[hi - 2] : 0.0;

            double t11 = (dHi1 * dHi1) + (eHi2 * eHi2);
            double t12 = dHi1 * eHi1;
            double t22 = (dHi * dHi) + (eHi1 * eHi1);

            const double two = 1.0 + 1.0;
            double d = (t11 - t22) / two;
            double signD = d >= 0.0 ? 1.0 : 0.0 - 1.0;
            double shift = t22 - (t12 * t12 / (d + (signD * double.Hypot(d, t12))));

            // Implicit QR chase
            double x = (diag[lo] * diag[lo]) - shift;
            double zz = diag[lo] * offDiag[lo];

            for (int k = lo; k < hi; k++)
            {
                // Right Givens rotation: zero zz
                (double c, double s, _) = Givens(x, zz);

                if (k > lo)
                {
                    offDiag[k - 1] = (c * x) + (s * zz);
                }

                double dk = diag[k];
                double ek = offDiag[k];
                double dk1 = diag[k + 1];

                diag[k] = (c * dk) + (s * ek);
                offDiag[k] = (c * ek) - (s * dk);
                double bulge = s * dk1;
                diag[k + 1] = c * dk1;

                for (int row = 0; row < nv; row++)
                {
                    double vk = v[Ix(row, k, N)];
                    double vk1 = v[Ix(row, k + 1, N)];
                    v[Ix(row, k, N)] = (c * vk) + (s * vk1);
                    v[Ix(row, k + 1, N)] = (c * vk1) - (s * vk);
                }

                // Left Givens rotation: zero the bulge at B[k+1, k]
                (double c2, double s2, _) = Givens(diag[k], bulge);

                diag[k] = (c2 * diag[k]) + (s2 * bulge);
                double oldEk = offDiag[k];
                double oldDk1 = diag[k + 1];
                offDiag[k] = (c2 * oldEk) + (s2 * oldDk1);
                diag[k + 1] = (c2 * oldDk1) - (s2 * oldEk);

                if (k + 1 < hi)
                {
                    double oldEk1 = offDiag[k + 1];
                    x = offDiag[k];
                    zz = s2 * oldEk1;
                    offDiag[k + 1] = c2 * oldEk1;
                }

                for (int row = 0; row < mu; row++)
                {
                    double uk = u[Ix(row, k, M)];
                    double uk1 = u[Ix(row, k + 1, M)];
                    u[Ix(row, k, M)] = (c2 * uk) + (s2 * uk1);
                    u[Ix(row, k + 1, M)] = (c2 * uk1) - (s2 * uk);
                }
            }
        }

        // Make all singular values non-negative
        for (int i = 0; i < n; i++)
        {
            if (diag[i] < 0.0)
            {
                diag[i] = 0.0 - diag[i];
                for (int row = 0; row < M; row++)
                {
                    double val = u[Ix(row, i, M)];
                    u[Ix(row, i, M)] = 0.0 - val;
                }
            }
        }

        // Sort singular values descending (selection sort, strict >), permuting U and V columns
        for (int i = 0; i < n; i++)
        {
            int maxIdx = i;
            for (int j = i + 1; j < n; j++)
            {
                if (diag[j] > diag[maxIdx]) maxIdx = j;
            }
            if (maxIdx != i)
            {
                (diag[i], diag[maxIdx]) = (diag[maxIdx], diag[i]);
                for (int row = 0; row < M; row++)
                {
                    (u[Ix(row, i, M)], u[Ix(row, maxIdx, M)]) = (u[Ix(row, maxIdx, M)], u[Ix(row, i, M)]);
                }
                for (int row = 0; row < nv; row++)
                {
                    (v[Ix(row, i, N)], v[Ix(row, maxIdx, N)]) = (v[Ix(row, maxIdx, N)], v[Ix(row, i, N)]);
                }
            }
        }

        return true;
    }
}
