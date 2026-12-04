namespace Tetra3Sharp.LinearAlgebra;

/// <summary>numeris <c>CholeskyDecomposition&lt;f64&gt;</c>: the lower-triangular factor of <c>A = L·Lᵀ</c>.</summary>
internal sealed class CholeskyDecomposition
{
    private readonly DenseMatrix _l;

    private CholeskyDecomposition(DenseMatrix l) => _l = l;

    /// <summary><c>CholeskyDecomposition::new</c>: fails with <see cref="DecompositionError.NotPositiveDefinite"/> on a diagonal ≤ 0.</summary>
    public static bool TryNew(DenseMatrix a, out CholeskyDecomposition chol, out DecompositionError error)
    {
        if (!a.IsSquare) throw new ArgumentException("Cholesky decomposition requires a square matrix", nameof(a));
        DenseMatrix l = a.Clone();
        error = CholeskyInPlace(l);
        chol = error == DecompositionError.None ? new CholeskyDecomposition(l) : null!;
        return error == DecompositionError.None;
    }

    /// <summary>
    /// <c>cholesky_in_place</c>: column by column, subtract <c>l[j, k]·col_k</c> from rows j.. of
    /// column j, take the square root of the diagonal and scale the rows below it by its reciprocal.
    /// The upper triangle is left unchanged. A NaN diagonal passes the check, as in numeris.
    /// </summary>
    internal static DecompositionError CholeskyInPlace(DenseMatrix a)
    {
        int n = a.NRows;
        for (int j = 0; j < n; j++)
        {
            Span<double> colJ = a.Column(j, j);
            for (int k = 0; k < j; k++)
            {
                double ljk = a[j, k];
                Span<double> colK = a.Column(k, j);
                for (int i = 0; i < colJ.Length; i++) colJ[i] -= ljk * colK[i];
            }

            double diag = a[j, j];
            if (diag <= 0.0) return DecompositionError.NotPositiveDefinite;
            double ljj = Math.Sqrt(diag);
            a[j, j] = ljj;
            double invLjj = 1.0 / ljj;
            Span<double> below = a.Column(j, j + 1);
            for (int i = 0; i < below.Length; i++) below[i] *= invLjj;
        }
        return DecompositionError.None;
    }

    /// <summary><c>solve</c>: <c>forward_substitute</c> (<c>Ly = b</c>) then <c>back_substitute_lt</c> (<c>Lᵀx = y</c>).</summary>
    public double[] Solve(ReadOnlySpan<double> b)
    {
        int n = _l.NRows;
        if (b.Length != n) throw new ArgumentException("rhs length mismatch", nameof(b));
        var y = new double[n];
        for (int i = 0; i < n; i++)
        {
            double sum = b[i];
            for (int j = 0; j < i; j++) sum -= _l[i, j] * y[j];
            y[i] = sum / _l[i, i];
        }
        var x = new double[n];
        for (int i = n - 1; i >= 0; i--)
        {
            double sum = y[i];
            for (int j = i + 1; j < n; j++) sum -= _l[j, i] * x[j];
            x[i] = sum / _l[i, i];
        }
        return x;
    }
}
