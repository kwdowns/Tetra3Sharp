// Ported to C# from numeris 0.6.0 (src/dynmatrix/mod.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/dynmatrix/ops.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/dynmatrix/linalg.rs), MIT; modified by Kyle Downs, 2026.

namespace Tetra3Sharp.Numerics;

/// <summary>
/// numeris <c>DynMatrix&lt;f64&gt;</c>: a heap-allocated, dynamically sized matrix stored
/// column-major (element <c>(row, col)</c> at <c>col * nrows + row</c>), with the operations
/// tetra3's distortion fitters use: zeros, element access, transpose, the product (through
/// <see cref="SimdF64.Matmul"/>, in numeris's summation order) and the LU / Cholesky / QR solves.
/// </summary>
/// <remarks>
/// C# differences: numeris's <c>Result&lt;_, LinalgError&gt;</c> becomes a <c>Try</c> method with an
/// <see cref="LinalgError"/> out parameter. DynVector is a plain <c>double[]</c>
/// (see <see cref="DynVector"/>).
/// </remarks>
internal sealed class DynMatrix
{
    private readonly double[] _data;

    private DynMatrix(int nrows, int ncols, double[] data)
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

    /// <summary><c>DynMatrix::zeros(nrows, ncols)</c>.</summary>
    public static DynMatrix Zeros(int nrows, int ncols)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(nrows);
        ArgumentOutOfRangeException.ThrowIfNegative(ncols);
        return new DynMatrix(nrows, ncols, new double[checked(nrows * ncols)]);
    }

    /// <summary><c>DynMatrix::from_rows(nrows, ncols, data)</c>: <paramref name="rowMajor"/> is read row by row.</summary>
    public static DynMatrix FromRows(int nrows, int ncols, ReadOnlySpan<double> rowMajor)
    {
        if (rowMajor.Length != nrows * ncols) throw new ArgumentException("data length must equal nrows * ncols", nameof(rowMajor));
        DynMatrix m = Zeros(nrows, ncols);
        for (int i = 0; i < nrows; i++)
        {
            for (int j = 0; j < ncols; j++) m[i, j] = rowMajor[(i * ncols) + j];
        }
        return m;
    }

    /// <summary><c>clone</c>.</summary>
    public DynMatrix Clone() => new(NRows, NCols, (double[])_data.Clone());

    /// <summary>Column <paramref name="col"/> from row <paramref name="rowStart"/> down (<c>col_as_slice</c>).</summary>
    public Span<double> Column(int col, int rowStart) => _data.AsSpan((col * NRows) + rowStart, NRows - rowStart);

    /// <summary><c>transpose</c>.</summary>
    public DynMatrix Transpose()
    {
        DynMatrix t = Zeros(NCols, NRows);
        for (int j = 0; j < NRows; j++)
        {
            for (int i = 0; i < NCols; i++) t[i, j] = this[j, i];
        }
        return t;
    }

    /// <summary><c>&amp;a * &amp;b</c>: the (M×N)·(N×P) product, summed as numeris's x86-64 matmul kernel does.</summary>
    public static DynMatrix operator *(DynMatrix a, DynMatrix b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.NCols != b.NRows) throw new ArgumentException($"dimension mismatch: {a.NRows}x{a.NCols} * {b.NRows}x{b.NCols}");
        DynMatrix c = Zeros(a.NRows, b.NCols);
        SimdF64.Matmul(a._data, b._data, c._data, a.NRows, a.NCols, b.NCols);
        return c;
    }

    /// <summary><c>lu()</c>: LU decomposition with partial pivoting.</summary>
    public bool TryLu(out DynLu lu, out LinalgError error) => DynLu.TryNew(this, out lu, out error);

    /// <summary><c>cholesky()</c>: <c>A = L·Lᵀ</c>.</summary>
    public bool TryCholesky(out DynCholesky chol, out LinalgError error) => DynCholesky.TryNew(this, out chol, out error);

    /// <summary><c>qr()</c>: Householder QR.</summary>
    public bool TryQr(out DynQr qr, out LinalgError error) => DynQr.TryNew(this, out qr, out error);

    /// <summary><c>solve(b)</c>: <c>Ax = b</c> through LU.</summary>
    public bool TrySolve(ReadOnlySpan<double> b, out double[] x, out LinalgError error)
    {
        if (!TryLu(out DynLu lu, out error))
        {
            x = [];
            return false;
        }
        x = lu.Solve(b);
        return true;
    }

    /// <summary><c>solve_qr(b)</c>: the least-squares solution of <c>Ax = b</c> through QR.</summary>
    public bool TrySolveQr(ReadOnlySpan<double> b, out double[] x, out LinalgError error)
    {
        if (!TryQr(out DynQr qr, out error))
        {
            x = [];
            return false;
        }
        x = qr.Solve(b);
        return true;
    }
}
