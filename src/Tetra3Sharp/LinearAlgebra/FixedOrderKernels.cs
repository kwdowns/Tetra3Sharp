namespace Tetra3Sharp.LinearAlgebra;

/// <summary>
/// Double dot product and matrix product summed in exactly the order of two-lane (SSE2) SIMD kernels,
/// written as scalar code so every runtime and CPU rounds them the same way, matching tetra3rs's
/// x86-64 build. The element-wise kernels (AXPY, scaling) round the same as a scalar loop and are
/// written inline by their callers.
/// </summary>
/// <remarks>
/// Wider kernels (AVX, AVX-512) and fused multiply-adds (NEON) sum in other orders, so
/// <c>TensorPrimitives.Dot</c> and <c>Vector.Dot</c> cannot stand in. Explicit
/// <c>Vector128&lt;double&gt;</c> accumulators would round the same as these scalar lanes; the scalar
/// form is kept because only the distortion fit and calibration use it, off the solve path.
/// </remarks>
internal static class FixedOrderKernels
{
    /// <summary>
    /// Dot product: four two-lane accumulators over blocks of 8, combined as
    /// <c>((l0 + l2) + (l4 + l6)) + ((l1 + l3) + (l5 + l7))</c>; then one two-lane accumulator over
    /// the remaining pairs, added as <c>sum + (r0 + r1)</c>; then the last odd element.
    /// </summary>
    public static double Dot(ReadOnlySpan<double> a, ReadOnlySpan<double> b)
    {
        if (a.Length != b.Length) throw new ArgumentException("vector length mismatch");
        int n = a.Length;
        double l0 = 0.0, l1 = 0.0, l2 = 0.0, l3 = 0.0, l4 = 0.0, l5 = 0.0, l6 = 0.0, l7 = 0.0;
        int i = 0;
        for (; i + 8 <= n; i += 8)
        {
            l0 += a[i] * b[i];
            l1 += a[i + 1] * b[i + 1];
            l2 += a[i + 2] * b[i + 2];
            l3 += a[i + 3] * b[i + 3];
            l4 += a[i + 4] * b[i + 4];
            l5 += a[i + 5] * b[i + 5];
            l6 += a[i + 6] * b[i + 6];
            l7 += a[i + 7] * b[i + 7];
        }
        double lo = (l0 + l2) + (l4 + l6);
        double hi = (l1 + l3) + (l5 + l7);
        double sum = lo + hi;

        double r0 = 0.0, r1 = 0.0;
        for (; i + 2 <= n; i += 2)
        {
            r0 += a[i] * b[i];
            r1 += a[i + 1] * b[i + 1];
        }
        sum += r0 + r1;
        for (; i < n; i++) sum += a[i] * b[i];
        return sum;
    }

    /// <summary>
    /// The dot product as the reference dispatches it for real doubles: the SIMD <see cref="Dot"/> from 8 elements up, a plain
    /// sequential sum below that.
    /// </summary>
    public static double DotC(ReadOnlySpan<double> a, ReadOnlySpan<double> b)
    {
        const int DotcSimdCutoff = 8;
        if (a.Length >= DotcSimdCutoff) return Dot(a, b);
        double acc = 0.0;
        for (int i = 0; i < a.Length; i++) acc += a[i] * b[i];
        return acc;
    }

    /// <summary>
    /// Matrix product <c>C += A·B</c> for column-major <c>A</c> (m×n), <c>B</c> (n×p) and
    /// <c>C</c> (m×p). The k-sum runs in blocks of 256. Rows covered by the 4×4 and 2×4 tiles
    /// (columns below <c>p − p mod 4</c>) sum each block from zero and add it to C; a last odd row
    /// and the columns past the tiles add each product straight into C.
    /// </summary>
    public static void Matmul(ReadOnlySpan<double> a, ReadOnlySpan<double> b, Span<double> c, int m, int n, int p)
    {
        if (a.Length != m * n || b.Length != n * p || c.Length != m * p) throw new ArgumentException("matmul: slice lengths do not match the dimensions");
        const int Mr = 4;
        const int Nr = 4;
        const int Kc = 256;
        int mFull = m / Mr * Mr;
        int pFull = p / Nr * Nr;

        for (int kb = 0; kb < n; kb += Kc)
        {
            int kEnd = Math.Min(kb + Kc, n);

            // Interior tiles and the 2×4 bottom-edge tiles: rows 0..(m rounded down to even).
            int iTiled = mFull + ((m - mFull) / 2 * 2);
            for (int j = 0; j < pFull; j++)
            {
                for (int i = 0; i < iTiled; i++)
                {
                    double acc = 0.0;
                    for (int k = kb; k < kEnd; k++) acc += a[(k * m) + i] * b[(j * n) + k];
                    c[(j * m) + i] += acc;
                }
            }

            // Scalar tail: a single remaining row.
            if (iTiled < m)
            {
                for (int j = 0; j < pFull; j++)
                {
                    for (int k = kb; k < kEnd; k++) c[(j * m) + iTiled] += a[(k * m) + iTiled] * b[(j * n) + k];
                }
            }

            // Right edge: columns pFull..p, every row.
            for (int j = pFull; j < p; j++)
            {
                for (int k = kb; k < kEnd; k++)
                {
                    double bkj = b[(j * n) + k];
                    for (int i = 0; i < m; i++) c[(j * m) + i] += a[(k * m) + i] * bkj;
                }
            }
        }
    }
}
