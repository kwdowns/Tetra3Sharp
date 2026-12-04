namespace Tetra3Sharp.LinearAlgebra;

/// <summary>numeris <c>LuDecomposition&lt;f64&gt;</c>: packed L/U factors with partial pivoting (LAPACK dgetf2 order).</summary>
internal sealed class LuDecomposition
{
    private readonly DenseMatrix _lu;
    private readonly int[] _perm;

    private LuDecomposition(DenseMatrix lu, int[] perm)
    {
        _lu = lu;
        _perm = perm;
    }

    /// <summary><c>LuDecomposition::new</c>: fails with <see cref="DecompositionError.Singular"/> when a pivot is below ε.</summary>
    public static bool TryNew(DenseMatrix a, out LuDecomposition lu, out DecompositionError error)
    {
        if (!a.IsSquare) throw new ArgumentException("LU decomposition requires a square matrix", nameof(a));
        DenseMatrix m = a.Clone();
        var perm = new int[m.NRows];
        error = LuInPlace(m, perm);
        lu = error == DecompositionError.None ? new LuDecomposition(m, perm) : null!;
        return error == DecompositionError.None;
    }

    /// <summary><c>lu_in_place</c>: partial pivoting on the largest |a[row, col]|, then the scaled sub-column and the rank-1 AXPY update.</summary>
    internal static DecompositionError LuInPlace(DenseMatrix a, Span<int> perm)
    {
        int n = a.NRows;
        for (int i = 0; i < n; i++) perm[i] = i;
        for (int col = 0; col < n; col++)
        {
            int maxRow = col;
            double maxVal = Math.Abs(a[col, col]);
            for (int row = col + 1; row < n; row++)
            {
                double val = Math.Abs(a[row, col]);
                if (val > maxVal)
                {
                    maxVal = val;
                    maxRow = row;
                }
            }
            if (maxVal < FloatMath.DoubleEpsilon) return DecompositionError.Singular;

            if (maxRow != col)
            {
                (perm[col], perm[maxRow]) = (perm[maxRow], perm[col]);
                for (int j = 0; j < n; j++) (a[col, j], a[maxRow, j]) = (a[maxRow, j], a[col, j]);
            }

            double invPivot = 1.0 / a[col, col];
            Span<double> sub = a.Column(col, col + 1);
            for (int i = 0; i < sub.Length; i++) sub[i] *= invPivot;

            for (int j = col + 1; j < n; j++)
            {
                double acj = a[col, j];
                Span<double> right = a.Column(j, col + 1);
                for (int i = 0; i < right.Length; i++) right[i] -= acj * sub[i];
            }
        }
        return DecompositionError.None;
    }

    /// <summary><c>solve</c> (<c>lu_solve</c>): <c>Ly = Pb</c> forward, then <c>Ux = y</c> back.</summary>
    public double[] Solve(ReadOnlySpan<double> b)
    {
        int n = _lu.NRows;
        if (b.Length != n) throw new ArgumentException("rhs length mismatch", nameof(b));
        var x = new double[n];
        for (int i = 0; i < n; i++)
        {
            double sum = b[_perm[i]];
            for (int j = 0; j < i; j++) sum -= _lu[i, j] * x[j];
            x[i] = sum;
        }
        for (int i = n - 1; i >= 0; i--)
        {
            double sum = x[i];
            for (int j = i + 1; j < n; j++) sum -= _lu[i, j] * x[j];
            x[i] = sum / _lu[i, i];
        }
        return x;
    }
}
