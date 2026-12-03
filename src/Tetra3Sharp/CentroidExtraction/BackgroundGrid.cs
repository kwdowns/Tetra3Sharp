// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>
/// Coarse block-median background grid shared by both extraction paths. Medians come from a
/// phase-staggered stride subsample; interpolation is bilinear between block centres and
/// linearly extrapolates beyond the outermost centres. Rebuilt in place each frame; buffers only grow.
/// </summary>
internal sealed class BackgroundGrid
{
    private float[] _grid = [];
    private float[] _levelScratch = [];
    private float[] _samples = [];
    private int[] _sampleCounts = [];
    private double[] _blockSq = [];
    private long[] _blockN = [];
    private WorkerScratch[] _workerScratch = [];

    // ColPlan: per-column weights and grid columns, plus segments of constant (bx0, bx1).
    private float[] _fx = [];
    private float[] _omfx = [];
    private int[] _bx0 = [];
    private int[] _bx1 = [];
    private (int C0, int C1, int Bx0, int Bx1)[] _segs = [];
    private int _segCount;

    public int Nx { get; private set; }

    public int Ny { get; private set; }

    public int Block { get; private set; }

    public int Stride { get; private set; }

    /// <summary>The block medians, row-major <c>grid[by·nx + bx]</c>.</summary>
    public ReadOnlySpan<float> Grid => _grid.AsSpan(0, Nx * Ny);

    /// <summary>
    /// Build the grid over the row-major <paramref name="w"/>×<paramref name="h"/> image and return
    /// the global noise σ (RMS of below-median subsample residuals about their block median).
    /// </summary>
    public float Build(ReadOnlySpan<float> pixels, int w, int h, int block, int stride) => Build(pixels, w, h, block, stride, 1);

    /// <summary>
    /// <see cref="Build(ReadOnlySpan{float}, int, int, int, int)"/> with the block rows spread over up to
    /// <paramref name="workers"/> threads (Rust <c>par::map_indices</c> over block rows). Each block's
    /// median and partial sums land in their own slot and σ is reduced in block order afterwards, so
    /// the result is the same for every worker count.
    /// </summary>
    public float Build(ReadOnlySpan<float> pixels, int w, int h, int block, int stride, int workers)
    {
        int nx = (int)(((long)w + block - 1) / block);
        int ny = (int)(((long)h + block - 1) / block);
        Nx = nx;
        Ny = ny;
        Block = block;
        Stride = stride;
        EnsureSize(ref _grid, nx * ny);
        EnsureSize(ref _blockSq, nx * ny);
        EnsureSize(ref _blockN, nx * ny);

        long capL = ((long)(block / stride) + 1) * ((block / stride) + 1);
        int cap = (int)Math.Min(capL, int.MaxValue / Math.Max(nx, 1));

        if (workers > 1 && ny > 1)
        {
            BuildRowsParallel(pixels, w, h, cap, Par.Parts(ny, workers));
        }
        else
        {
            EnsureSize(ref _samples, nx * cap);
            EnsureSize(ref _sampleCounts, nx);
            for (int by = 0; by < ny; by++) BlockRow(pixels, w, h, by, cap, _samples, _sampleCounts);
        }

        // Reduce in (by, bx) order: the same additions as a single sweep.
        double sqSum = 0.0;
        long nSum = 0;
        for (int i = 0; i < nx * ny; i++)
        {
            sqSum += _blockSq[i];
            nSum += _blockN[i];
        }
        float sigma = nSum > 0 ? (float)Math.Sqrt(sqSum / nSum) : 0f;
        BuildColPlan(nx, block, w);
        return sigma;
    }

    private unsafe void BuildRowsParallel(ReadOnlySpan<float> pixels, int w, int h, int cap, int parts)
    {
        Par.EnsureSlots(ref _workerScratch, parts);
        int ny = Ny;
        int len = pixels.Length;
        fixed (float* p = pixels)
        {
            nint pp = (nint)p;
            Par.For(parts, i =>
            {
                WorkerScratch ws = _workerScratch[i];
                EnsureSize(ref ws.Samples, Nx * cap);
                EnsureSize(ref ws.Counts, Nx);
                var px = new ReadOnlySpan<float>((float*)pp, len);
                (int b0, int b1) = Par.Chunk(ny, parts, i);
                for (int by = b0; by < b1; by++) BlockRow(px, w, h, by, cap, ws.Samples, ws.Counts);
            });
        }
    }

    /// <summary>
    /// Block row <paramref name="by"/>: the phase-staggered subsample of each block into
    /// <paramref name="samples"/> (<paramref name="cap"/> per block), its median into the grid and its
    /// below-median squared deviations and count into the per-block slots.
    /// </summary>
    private void BlockRow(ReadOnlySpan<float> pixels, int w, int h, int by, int cap, float[] samples, int[] sampleCounts)
    {
        int nx = Nx;
        int block = Block;
        int stride = Stride;
        int y0 = by * block;
        int y1 = Math.Min(y0 + block, h);
        Span<int> counts = sampleCounts.AsSpan(0, nx);
        counts.Clear();
        int y = y0;
        int phase = 0;
        while (y < y1)
        {
            ReadOnlySpan<float> row = pixels.Slice(y * w, w);
            for (int bx = 0; bx < nx; bx++)
            {
                int x0 = bx * block;
                int x1 = Math.Min(x0 + block, w);
                int x = x0 + phase;
                int baseIdx = bx * cap;
                int cnt = counts[bx];
                while (x < x1)
                {
                    float v = row[x];
                    if (float.IsFinite(v)) samples[baseIdx + cnt++] = v;
                    x += stride;
                }
                counts[bx] = cnt;
            }
            phase = (phase + 1) % stride;
            y += stride;
        }
        for (int bx = 0; bx < nx; bx++)
        {
            Span<float> vals = samples.AsSpan(bx * cap, counts[bx]);
            float median = ExtractionMath.MidpointF32(vals);
            double sq = 0.0;
            long n = 0;
            for (int i = 0; i < vals.Length; i++)
            {
                float v = vals[i];
                if (v <= median)
                {
                    double d = v - median;
                    sq += d * d;
                    n++;
                }
            }
            _grid[(by * nx) + bx] = median;
            _blockSq[(by * nx) + bx] = sq;
            _blockN[(by * nx) + bx] = n;
        }
    }

    /// <summary>Subsample buffers of one parallel worker.</summary>
    private sealed class WorkerScratch
    {
        public float[] Samples = [];
        public int[] Counts = [];
    }

    /// <summary>Representative background level: the midpoint of the block medians.</summary>
    public float Level()
    {
        int n = Nx * Ny;
        EnsureSize(ref _levelScratch, n);
        Span<float> s = _levelScratch.AsSpan(0, n);
        Grid.CopyTo(s);
        return ExtractionMath.MidpointF32(s);
    }

    /// <summary>Row-constant part of the interpolation for image row <paramref name="y"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public GridRowParams RowParams(int y)
    {
        if (Ny == 1) return new GridRowParams(0, 0, 0f);
        float bf = ((float)y - ((float)Block / 2.0f)) / (float)Block;
        int by0 = (int)Math.Clamp((long)MathF.Floor(bf), 0, Ny - 2);
        return new GridRowParams(by0, by0 + 1, bf - (float)by0);
    }

    /// <summary>Background value at <c>(x, row)</c> given <c>RowParams(row)</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float ValueAt(int x, GridRowParams rp)
    {
        int bx0 = _bx0[x];
        int bx1 = _bx1[x];
        int nx = Nx;
        float g0 = (_grid[(rp.By0 * nx) + bx0] * (1.0f - rp.Fy)) + (_grid[(rp.By1 * nx) + bx0] * rp.Fy);
        float g1 = (_grid[(rp.By0 * nx) + bx1] * (1.0f - rp.Fy)) + (_grid[(rp.By1 * nx) + bx1] * rp.Fy);
        return (g0 * _omfx[x]) + (g1 * _fx[x]);
    }

    /// <summary><see cref="ValueAt"/> with the row half hoisted into <paramref name="rowBlend"/> (same bits).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float ValueInRow(ReadOnlySpan<float> rowBlend, int x) =>
        (rowBlend[_bx0[x]] * _omfx[x]) + (rowBlend[_bx1[x]] * _fx[x]);

    /// <summary>
    /// When true, <see cref="BlendRow"/>, <see cref="BlendColumns"/> and <see cref="ThresholdRow"/>
    /// run four elements per <c>Vector128</c> (element-wise multiply and add in the scalar order,
    /// bit-identical). Set by the owning extractor.
    /// </summary>
    public bool Simd { get; init; }

    /// <summary>Blend one grid row for <paramref name="rp"/> into <paramref name="output"/> (length nx).</summary>
    public void BlendRow(GridRowParams rp, Span<float> output)
    {
        int nx = Nx;
        int bx = 0;
        if (Simd)
        {
            if (output.Length > nx) throw new ArgumentException("output is longer than a grid row", nameof(output));
            ref float g0 = ref _grid[rp.By0 * nx];
            ref float g1 = ref _grid[rp.By1 * nx];
            ref float o0 = ref MemoryMarshal.GetReference(output);
            Vector128<float> omfy = Vector128.Create(1.0f - rp.Fy);
            Vector128<float> fy = Vector128.Create(rp.Fy);
            for (; bx + 4 <= output.Length; bx += 4)
            {
                Vector128<float> v = Vector128.Add(
                    Vector128.Multiply(Vector128.LoadUnsafe(ref g0, (nuint)bx), omfy),
                    Vector128.Multiply(Vector128.LoadUnsafe(ref g1, (nuint)bx), fy));
                v.StoreUnsafe(ref o0, (nuint)bx);
            }
        }
        for (; bx < output.Length; bx++)
        {
            output[bx] = (_grid[(rp.By0 * nx) + bx] * (1.0f - rp.Fy)) + (_grid[(rp.By1 * nx) + bx] * rp.Fy);
        }
    }

    /// <summary>
    /// Column half of the interpolation for a whole row: <c>out[c] = rb[bx0]·(1 − fx) + rb[bx1]·fx</c>,
    /// bit-identical to <see cref="ValueAt"/>. <paramref name="output"/> has the image width.
    /// </summary>
    public void BlendColumns(ReadOnlySpan<float> rowBlend, Span<float> output)
    {
        if (Simd)
        {
            BlendSegmentsSimd(rowBlend, 0f, addK: false, output);
            return;
        }
        for (int s = 0; s < _segCount; s++)
        {
            (int c0, int c1, int bx0, int bx1) = _segs[s];
            float g0 = rowBlend[bx0];
            float g1 = rowBlend[bx1];
            for (int c = c0; c < c1; c++) output[c] = (g0 * _omfx[c]) + (g1 * _fx[c]);
        }
    }

    /// <summary>Detection threshold of every column: <c>out[c] = value_at(c) + kSigma</c>, bit for bit.</summary>
    public void ThresholdRow(ReadOnlySpan<float> rowBlend, float kSigma, Span<float> output)
    {
        if (Simd)
        {
            BlendSegmentsSimd(rowBlend, kSigma, addK: true, output);
            return;
        }
        for (int s = 0; s < _segCount; s++)
        {
            (int c0, int c1, int bx0, int bx1) = _segs[s];
            float g0 = rowBlend[bx0];
            float g1 = rowBlend[bx1];
            for (int c = c0; c < c1; c++) output[c] = ((g0 * _omfx[c]) + (g1 * _fx[c])) + kSigma;
        }
    }

    /// <summary>
    /// <see cref="BlendColumns"/> (or, with <paramref name="addK"/>, <see cref="ThresholdRow"/>) four
    /// columns per vector within each constant-<c>(bx0, bx1)</c> segment, scalar segment tails.
    /// </summary>
    private void BlendSegmentsSimd(ReadOnlySpan<float> rowBlend, float kSigma, bool addK, Span<float> output)
    {
        ref float omfx0 = ref MemoryMarshal.GetArrayDataReference(_omfx);
        ref float fx0 = ref MemoryMarshal.GetArrayDataReference(_fx);
        if (_segCount > 0 && output.Length < _segs[_segCount - 1].C1) throw new ArgumentException("output is shorter than the image width", nameof(output));
        ref float o0 = ref MemoryMarshal.GetReference(output);
        Vector128<float> kv = Vector128.Create(kSigma);
        for (int s = 0; s < _segCount; s++)
        {
            (int c0, int c1, int bx0, int bx1) = _segs[s];
            float g0 = rowBlend[bx0];
            float g1 = rowBlend[bx1];
            Vector128<float> g0v = Vector128.Create(g0);
            Vector128<float> g1v = Vector128.Create(g1);
            int c = c0;
            for (; c + 4 <= c1; c += 4)
            {
                Vector128<float> v = Vector128.Add(
                    Vector128.Multiply(g0v, Vector128.LoadUnsafe(ref omfx0, (nuint)c)),
                    Vector128.Multiply(g1v, Vector128.LoadUnsafe(ref fx0, (nuint)c)));
                if (addK) v = Vector128.Add(v, kv);
                v.StoreUnsafe(ref o0, (nuint)c);
            }
            for (; c < c1; c++)
            {
                float v = (g0 * _omfx[c]) + (g1 * _fx[c]);
                output[c] = addK ? v + kSigma : v;
            }
        }
    }

    /// <summary>Column-constant part of the interpolation for image column <paramref name="x"/>.</summary>
    private static (int Bx0, int Bx1, float F) ColParams(int nx, int block, int x)
    {
        if (nx == 1) return (0, 0, 0f);
        float bf = ((float)x - ((float)block / 2.0f)) / (float)block;
        int bx0 = (int)Math.Clamp((long)MathF.Floor(bf), 0, nx - 2);
        return (bx0, bx0 + 1, bf - (float)bx0);
    }

    private void BuildColPlan(int nx, int block, int w)
    {
        EnsureSize(ref _fx, w);
        EnsureSize(ref _omfx, w);
        EnsureSize(ref _bx0, w);
        EnsureSize(ref _bx1, w);
        EnsureSize(ref _segs, Math.Max(nx, 1) + 1);
        int segCount = 0;
        for (int c = 0; c < w; c++)
        {
            (int bx0, int bx1, float f) = ColParams(nx, block, c);
            _fx[c] = f;
            _omfx[c] = 1.0f - f;
            _bx0[c] = bx0;
            _bx1[c] = bx1;
            if (segCount > 0 && _segs[segCount - 1].Bx0 == bx0 && _segs[segCount - 1].Bx1 == bx1)
            {
                _segs[segCount - 1].C1 = c + 1;
            }
            else
            {
                if (segCount == _segs.Length) Array.Resize(ref _segs, _segs.Length * 2);
                _segs[segCount++] = (c, c + 1, bx0, bx1);
            }
        }
        _segCount = segCount;
    }

    internal static void EnsureSize<T>(ref T[] a, int n)
    {
        if (a.Length < n) a = new T[n];
    }
}
