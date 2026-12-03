// Ported to C# from numeris 0.6.0 (src/linalg/qr.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/dynmatrix/linalg.rs), MIT; modified by Kyle Downs, 2026.

namespace Tetra3Sharp.Numerics;

/// <summary>
/// numeris <c>DynQr&lt;f64&gt;</c>: packed Householder QR of an M×N matrix (M ≥ N) — R in the upper
/// triangle, the scaled reflectors below it and the scalars τ — and the least-squares solve.
/// </summary>
internal sealed class DynQr
{
    private readonly DynMatrix _qr;
    private readonly double[] _tau;

    private DynQr(DynMatrix qr, double[] tau)
    {
        _qr = qr;
        _tau = tau;
    }

    /// <summary><c>DynQr::new</c>: fails with <see cref="LinalgError.Singular"/> when a sub-column's squared norm is below ε.</summary>
    public static bool TryNew(DynMatrix a, out DynQr qr, out LinalgError error)
    {
        if (a.NRows < a.NCols) throw new ArgumentException("QR decomposition requires M >= N", nameof(a));
        DynMatrix m = a.Clone();
        var tau = new double[Math.Min(m.NRows, m.NCols)];
        error = QrInPlace(m, tau);
        qr = error == LinalgError.None ? new DynQr(m, tau) : null!;
        return error == LinalgError.None;
    }

    /// <summary><c>qr_in_place</c> for real matrices.</summary>
    internal static LinalgError QrInPlace(DynMatrix a, Span<double> tau)
    {
        int n = a.NCols;
        int k = Math.Min(a.NRows, n);
        for (int col = 0; col < k; col++)
        {
            Span<double> subCol = a.Column(col, col);
            double normSq = 0.0;
            for (int i = 0; i < subCol.Length; i++) normSq += subCol[i] * subCol[i];
            if (normSq < RustMath.F64Epsilon) return LinalgError.Singular;

            double norm = Math.Sqrt(normSq);
            double acc = a[col, col];
            double alpha = Math.Abs(acc);
            double sigma = alpha < RustMath.F64Epsilon ? norm : norm * (acc / alpha);

            double v0 = acc + sigma;
            a[col, col] = v0;
            double tauVal = v0 / sigma;
            tau[col] = tauVal;

            Span<double> v = a.Column(col, col + 1);
            for (int i = 0; i < v.Length; i++) v[i] /= v0;

            for (int j = col + 1; j < n; j++)
            {
                Span<double> aj = a.Column(j, col + 1);
                double dot = (a[col, j] + SimdF64.DotC(v, aj)) * tauVal;
                for (int i = 0; i < aj.Length; i++) aj[i] -= dot * v[i];
                a[col, j] -= dot;
            }

            a[col, col] = 0.0 - sigma;
        }
        return LinalgError.None;
    }

    /// <summary><c>solve</c>: <c>apply_qh_inplace</c> (b ← Qᵀb), then back substitution on R.</summary>
    public double[] Solve(ReadOnlySpan<double> b)
    {
        int m = _qr.NRows;
        int n = _qr.NCols;
        if (b.Length != m) throw new ArgumentException("rhs length mismatch", nameof(b));
        double[] qtb = b.ToArray();
        for (int col = 0; col < n; col++)
        {
            double tauVal = _tau[col];
            Span<double> v = _qr.Column(col, col + 1);
            Span<double> rest = qtb.AsSpan(col + 1);
            double dot = (qtb[col] + SimdF64.DotC(v, rest)) * tauVal;
            qtb[col] -= dot;
            for (int i = 0; i < rest.Length; i++) rest[i] -= dot * v[i];
        }

        var x = new double[n];
        for (int i = n - 1; i >= 0; i--)
        {
            double sum = qtb[i];
            for (int j = i + 1; j < n; j++) sum -= _qr[i, j] * x[j];
            x[i] = sum / _qr[i, i];
        }
        return x;
    }
}
