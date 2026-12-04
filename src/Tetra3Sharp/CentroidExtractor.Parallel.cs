using Tetra3Sharp.CentroidExtraction;

namespace Tetra3Sharp;

/// <summary>
/// The multi-threaded stages (Rust's <c>parallel</c> feature, <c>centroid_extraction::par</c>).
/// </summary>
/// <remarks>
/// <para>Parallel stages, as in tetra3: the background grid (by block row), the CCL noise subsample
/// (by sampled row, each row into a fixed slot, compacted in order), the CCL residual pass, the
/// matched filter (by row band; numeris splits by column), the detection bit mask (by row), the run
/// sweep (by row band, stitched in order) and the CCL per-region stage (results in per-region
/// slots, appended in region order). The fast path's region emission stays sequential, as in Rust.
/// Every reduction runs sequentially in index order, so the output is bit-identical for every
/// degree of parallelism.</para>
/// <para>C# differences: rayon work-steals over many small tasks; here each stage splits its range
/// into one contiguous part per worker (regions are dealt round-robin), each part with its own
/// scratch kept by the extractor.</para>
/// </remarks>
public sealed partial class CentroidExtractor
{
    private int _workers = 1;
    private Worker[] _workerScratch = [];
    private BlobScratch[] _blobScratch = [];
    private RunRegions[] _bands = [];
    private int[] _bandFirstLen = [];
    private int[] _rowCounts = [];
    private bool[] _regionOk = [];
    private Centroid[] _regionCentroid = [];

    /// <summary>
    /// Threads one extraction may use: 1 (the default) runs every stage sequentially on the calling
    /// thread, without allocating after warm-up; −1 uses every processor. Larger values are accepted
    /// and capped at <see cref="Environment.ProcessorCount"/>. Above 1 the per-pixel stages run on the
    /// thread pool, which allocates a little per call. The result is bit-identical for every value.
    /// An exception thrown on a worker reaches the caller as itself, not as an
    /// <see cref="AggregateException"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is 0 or below −1.</exception>
    public int MaxDegreeOfParallelism
    {
        get => _maxDop;
        set
        {
            _workers = ParallelParts.Workers(value, nameof(value));
            _maxDop = value;
        }
    }

    private int _maxDop = 1;

    private bool IsParallel => _workers > 1;

    /// <summary>Test hook: sweep bands and per-region scratch sets the parallel stages have created.</summary>
    internal (int Bands, int BlobScratch, int Workers) ParallelSlots => (_bands.Length, _blobScratch.Length, _workerScratch.Length);

    /// <summary>
    /// <see cref="SubsampleResiduals"/> by sampled row: row k writes its residuals at
    /// <c>k·⌈w/stride⌉</c> of <paramref name="output"/> (at most that many per row), and the rows are
    /// then compacted in order, giving the sequential sequence.
    /// </summary>
    private unsafe int SubsampleResidualsParallel(ReadOnlySpan<float> pixels, int w, int h, BackgroundGrid bg, float[] output)
    {
        int stride = bg.Stride;
        int nx = bg.Nx;
        int nRows = (h + stride - 1) / stride;
        int per = (w + stride - 1) / stride;
        BackgroundGrid.EnsureSize(ref _rowCounts, nRows);
        int parts = ParallelParts.Parts(nRows, _workers);
        ParallelParts.EnsureSlots(ref _workerScratch, parts);
        int len = pixels.Length;
        fixed (float* p = pixels)
        {
            nint pp = (nint)p;
            ParallelParts.For(parts, i =>
            {
                Worker ws = _workerScratch[i];
                BackgroundGrid.EnsureSize(ref ws.RowBlend, nx);
                Span<float> rowBlend = ws.RowBlend.AsSpan(0, nx);
                var px = new ReadOnlySpan<float>((float*)pp, len);
                (int k0, int k1) = ParallelParts.Chunk(nRows, parts, i);
                for (int k = k0; k < k1; k++)
                {
                    int y = k * stride;
                    bg.BlendRow(bg.RowParams(y), rowBlend);
                    ReadOnlySpan<float> row = px.Slice(y * w, w);
                    int baseIdx = k * per;
                    int count = 0;
                    int x = k % stride;
                    while (x < w)
                    {
                        float r = row[x] - bg.ValueInRow(rowBlend, x);
                        if (float.IsFinite(r)) output[baseIdx + count++] = r;
                        x += stride;
                    }
                    _rowCounts[k] = count;
                }
            });
        }
        int total = 0;
        for (int k = 0; k < nRows; k++)
        {
            int c = _rowCounts[k];
            Array.Copy(output, k * per, output, total, c);
            total += c;
        }
        return total;
    }

    /// <summary>The fused residual pass (<see cref="ResidualRow"/>) by row.</summary>
    private unsafe void ResidualPassParallel(ReadOnlySpan<float> grayInput, int w, int h, bool filtered, float[] work)
    {
        int nx = _bg.Nx;
        int parts = ParallelParts.Parts(h, _workers);
        ParallelParts.EnsureSlots(ref _workerScratch, parts);
        int len = grayInput.Length;
        fixed (float* p = grayInput)
        {
            nint pp = (nint)p;
            ParallelParts.For(parts, i =>
            {
                Worker ws = _workerScratch[i];
                BackgroundGrid.EnsureSize(ref ws.RowBlend, nx);
                var src = new ReadOnlySpan<float>((float*)pp, len);
                (int y0, int y1) = ParallelParts.Chunk(h, parts, i);
                for (int y = y0; y < y1; y++)
                {
                    ResidualRow(src.Slice(y * w, w), work.AsSpan(y * w, w), ws.RowBlend.AsSpan(0, nx), y, filtered);
                }
            });
        }
    }

    /// <summary>The CCL threshold pass by row: bit mask of <c>threshSrc &gt; maskThreshold</c>.</summary>
    private unsafe void PackAboveParallel(ReadOnlySpan<float> threshSrc, int w, int h, int wordsPerRow, float maskThreshold)
    {
        int parts = ParallelParts.Parts(h, _workers);
        int len = threshSrc.Length;
        bool simd = UseSimd;
        ulong[] mask = _mask;
        fixed (float* p = threshSrc)
        {
            nint pp = (nint)p;
            ParallelParts.For(parts, i =>
            {
                var src = new ReadOnlySpan<float>((float*)pp, len);
                (int y0, int y1) = ParallelParts.Chunk(h, parts, i);
                for (int r = y0; r < y1; r++)
                {
                    if (simd)
                    {
                        Runs.PackAboveRowSimd(src.Slice(r * w, w), maskThreshold, mask.AsSpan(r * wordsPerRow, wordsPerRow));
                    }
                    else
                    {
                        Runs.PackAboveRow(src.Slice(r * w, w), maskThreshold, mask.AsSpan(r * wordsPerRow, wordsPerRow));
                    }
                }
            });
        }
    }

    /// <summary>The fast path's threshold pass by row (background surface + kσ per column, then the lit mask).</summary>
    private unsafe void PackLitParallel(ReadOnlySpan<float> pixels, int w, int h, int wordsPerRow, float kSigma)
    {
        BackgroundGrid bg = _bg;
        int nx = bg.Nx;
        int parts = ParallelParts.Parts(h, _workers);
        ParallelParts.EnsureSlots(ref _workerScratch, parts);
        int len = pixels.Length;
        bool simd = UseSimd;
        ulong[] mask = _mask;
        fixed (float* p = pixels)
        {
            nint pp = (nint)p;
            ParallelParts.For(parts, i =>
            {
                Worker ws = _workerScratch[i];
                BackgroundGrid.EnsureSize(ref ws.RowBlend, nx);
                BackgroundGrid.EnsureSize(ref ws.Thr, w);
                Span<float> gridRow = ws.RowBlend.AsSpan(0, nx);
                Span<float> thr = ws.Thr.AsSpan(0, w);
                var px = new ReadOnlySpan<float>((float*)pp, len);
                (int y0, int y1) = ParallelParts.Chunk(h, parts, i);
                for (int r = y0; r < y1; r++)
                {
                    bg.BlendRow(bg.RowParams(r), gridRow);
                    bg.ThresholdRow(gridRow, kSigma, thr);
                    if (simd)
                    {
                        Runs.PackLitRowSimd(px.Slice(r * w, w), thr, mask.AsSpan(r * wordsPerRow, wordsPerRow));
                    }
                    else
                    {
                        Runs.PackLitRow(px.Slice(r * w, w), thr, mask.AsSpan(r * wordsPerRow, wordsPerRow));
                    }
                }
            });
        }
    }

    /// <summary>
    /// Rust <c>sweep_runs_mask_banded</c> with the bands on worker threads: one band of rows per
    /// worker, stitched in band order into <see cref="_regions"/>. Same regions, ids and order as the
    /// single sweep.
    /// </summary>
    private void SweepParallel(int w, int h, int wordsPerRow)
    {
        int parts = ParallelParts.Parts(h, _workers);
        int bandRows = (h + parts - 1) / parts;
        int nBands = (h + bandRows - 1) / bandRows;
        if (_bands.Length < nBands)
        {
            int old = _bands.Length;
            Array.Resize(ref _bands, nBands);
            for (int b = old; b < nBands; b++) _bands[b] = new RunRegions();
        }
        BackgroundGrid.EnsureSize(ref _bandFirstLen, nBands);
        ulong[] mask = _mask;
        int maskLen = wordsPerRow * h;
        ParallelParts.For(nBands, b =>
        {
            int y0 = b * bandRows;
            int y1 = Math.Min(y0 + bandRows, h);
            _bandFirstLen[b] = Runs.SweepBand(w, h, wordsPerRow, mask.AsSpan(0, maskLen), y0, y1, _bands[b]);
        });
        _regions.Reset();
        int prevLastStart = 0;
        int prevLastEnd = 0;
        for (int b = 0; b < nBands; b++)
        {
            _regions.AppendBand(_bands[b], _bandFirstLen[b], ref prevLastStart, ref prevLastEnd);
        }
        _regions.Finish();
    }

    /// <summary>
    /// The CCL per-region stage (Rust <c>par::map_indices_init</c>): regions dealt round-robin to the
    /// workers, each with its own <see cref="BlobScratch"/>, results in per-region slots, then
    /// appended in region order. Returns the centroid count.
    /// </summary>
    private unsafe int RegionsParallel(ReadOnlySpan<float> gray, bool clamp, ReadOnlySpan<float> raw, int wordsPerRow, int w, int h, float cx, float cy, CentroidExtractionConfig config)
    {
        int n = _regions.NRegions;
        BackgroundGrid.EnsureSize(ref _regionOk, n);
        BackgroundGrid.EnsureSize(ref _regionCentroid, n);
        int parts = ParallelParts.Parts(n, _workers);
        ParallelParts.EnsureSlots(ref _blobScratch, parts);
        int grayLen = gray.Length;
        int rawLen = raw.Length;
        ulong[] mask = _mask;
        int maskLen = wordsPerRow * h;
        fixed (float* pg = gray)
        fixed (float* pr = raw)
        {
            nint g0 = (nint)pg;
            nint r0 = (nint)pr;
            ParallelParts.For(parts, i =>
            {
                var ctx = new BlobContext(
                    new ReadOnlySpan<float>((float*)g0, grayLen), clamp, new ReadOnlySpan<float>((float*)r0, rawLen),
                    mask.AsSpan(0, maskLen), wordsPerRow, w, h, cx, cy, config);
                BlobScratch s = _blobScratch[i];
                for (int k = i; k < n; k += parts)
                {
                    _regionOk[k] = RegionCentroid(in ctx, k, s, out _regionCentroid[k]);
                }
            });
        }
        int nCentroids = 0;
        for (int k = 0; k < n; k++)
        {
            if (_regionOk[k]) AppendCentroid(ref nCentroids, _regionCentroid[k]);
        }
        return nCentroids;
    }

    /// <summary>Row buffers of one parallel worker.</summary>
    private sealed class Worker
    {
        public float[] RowBlend = new float[64];
        public float[] Thr = [];
    }

    /// <summary>Per-region scratch of the CCL path (Rust <c>BlobScratch</c>): annulus values and deblend maxima.</summary>
    private sealed class BlobScratch
    {
        public float[] Annulus = new float[AnnulusCapacity];
        public Maximum[] Maxima = new Maximum[MaximaCapacity];
        public Maximum[] MaximaScratch = new Maximum[MaximaCapacity];
        public (int C, int R)[] Kept = new (int C, int R)[2];
    }
}
