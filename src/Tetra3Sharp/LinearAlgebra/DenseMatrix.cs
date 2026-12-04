namespace Tetra3Sharp.LinearAlgebra;

/// <summary>
/// A heap-allocated, dynamically sized f64 matrix stored
/// column-major (element <c>(row, col)</c> at <c>col * nrows + row</c>), with the operations
/// the distortion fitters use: zeros, element access, transpose, the product (through
/// <see cref="FixedOrderKernels.Matmul"/>, in a fixed summation order) and the LU / Cholesky / QR solves.
/// </summary>
/// <remarks>
/// Decompositions and solves are <c>Try</c> methods with a
/// <see cref="DecompositionError"/> out parameter. DenseVector is a plain <c>double[]</c>
/// (see <see cref="DenseVector"/>).
/// </remarks>
internal sealed class DenseMatrix
{
    private readonly double[] _data;

    private DenseMatrix(int nrows, int ncols, double[] data)
    {
        NRows = nrows;
        NCols = ncols;
        _data = data;
    }

    /// <summary>Number of rows.</summary>
    public int NRows { get; }

    /// <summary>Number of columns.</summary>
    public int NCols { get; }

    /// <summary>The column-major storage.</summary>
    public Span<double> Data => _data;

    /// <summary><c>is_square</c>.</summary>
    public bool IsSquare => NRows == NCols;

    /// <summary>Element <c>(row, col)</c>.</summary>
    public ref double this[int row, int col] => ref _data[(col * NRows) + row];

    /// <summary>An <paramref name="nrows"/>×<paramref name="ncols"/> zero matrix.</summary>
    public static DenseMatrix Zeros(int nrows, int ncols)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(nrows);
        ArgumentOutOfRangeException.ThrowIfNegative(ncols);
        return new DenseMatrix(nrows, ncols, new double[checked(nrows * ncols)]);
    }

    /// <summary>A matrix from <paramref name="rowMajor"/>, read row by row.</summary>
    public static DenseMatrix FromRows(int nrows, int ncols, ReadOnlySpan<double> rowMajor)
    {
        if (rowMajor.Length != nrows * ncols) throw new ArgumentException("data length must equal nrows * ncols", nameof(rowMajor));
        DenseMatrix m = Zeros(nrows, ncols);
        for (int i = 0; i < nrows; i++)
        {
            for (int j = 0; j < ncols; j++) m[i, j] = rowMajor[(i * ncols) + j];
        }
        return m;
    }

    /// <summary><c>clone</c>.</summary>
    public DenseMatrix Clone() => new(NRows, NCols, (double[])_data.Clone());

    /// <summary>Column <paramref name="col"/> from row <paramref name="rowStart"/> down (<c>col_as_slice</c>).</summary>
    public Span<double> Column(int col, int rowStart) => _data.AsSpan((col * NRows) + rowStart, NRows - rowStart);

    /// <summary><c>transpose</c>.</summary>
    public DenseMatrix Transpose()
    {
        DenseMatrix t = Zeros(NCols, NRows);
        for (int j = 0; j < NRows; j++)
        {
            for (int i = 0; i < NCols; i++) t[i, j] = this[j, i];
        }
        return t;
    }

    /// <summary>The (M×N)·(N×P) product, summed in the order of <see cref="FixedOrderKernels.Matmul"/>.</summary>
    public static DenseMatrix operator *(DenseMatrix a, DenseMatrix b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.NCols != b.NRows) throw new ArgumentException($"dimension mismatch: {a.NRows}x{a.NCols} * {b.NRows}x{b.NCols}");
        DenseMatrix c = Zeros(a.NRows, b.NCols);
        FixedOrderKernels.Matmul(a._data, b._data, c._data, a.NRows, a.NCols, b.NCols);
        return c;
    }

    /// <summary><c>lu()</c>: LU decomposition with partial pivoting.</summary>
    public bool TryLu(out LuDecomposition lu, out DecompositionError error) => LuDecomposition.TryNew(this, out lu, out error);

    /// <summary><c>cholesky()</c>: <c>A = L·Lᵀ</c>.</summary>
    public bool TryCholesky(out CholeskyDecomposition chol, out DecompositionError error) => CholeskyDecomposition.TryNew(this, out chol, out error);

    /// <summary><c>qr()</c>: Householder QR.</summary>
    public bool TryQr(out QrDecomposition qr, out DecompositionError error) => QrDecomposition.TryNew(this, out qr, out error);

    /// <summary><c>solve(b)</c>: <c>Ax = b</c> through LU.</summary>
    public bool TrySolve(ReadOnlySpan<double> b, out double[] x, out DecompositionError error)
    {
        if (!TryLu(out LuDecomposition lu, out error))
        {
            x = [];
            return false;
        }
        x = lu.Solve(b);
        return true;
    }

    /// <summary><c>solve_qr(b)</c>: the least-squares solution of <c>Ax = b</c> through QR.</summary>
    public bool TrySolveQr(ReadOnlySpan<double> b, out double[] x, out DecompositionError error)
    {
        if (!TryQr(out QrDecomposition qr, out error))
        {
            x = [];
            return false;
        }
        x = qr.Solve(b);
        return true;
    }
}
