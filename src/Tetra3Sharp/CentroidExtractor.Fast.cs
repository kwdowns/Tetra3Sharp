// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/fast.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;

using Tetra3Sharp.Catalogs;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Format;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>The fast single-pass star-tracker path (Rust <c>extract_centroids_fast</c>).</summary>
public sealed partial class CentroidExtractor
{
    /// <summary>
    /// Coarse subsampled background grid, one thresholding pass into the packed bit mask, a run
    /// sweep, and moments over the run lists. <paramref name="pixels"/> has length <c>w·h</c>
    /// (checked). Leaves the sorted, truncated centroids in <see cref="_sorted"/>.
    /// </summary>
    private CentroidExtractionStatus RunFast(ReadOnlySpan<float> pixels, int width, int height, FastCentroidConfig config, out CentroidExtractionStats stats)
    {
        stats = default;
        int w = width;
        int h = height;
        if (!(float.IsFinite(config.SigmaThreshold) && config.SigmaThreshold > 0.0f))
        {
            return Fail($"sigma_threshold must be finite and positive, got {RustFloat(config.SigmaThreshold)}");
        }
        if (config.BgGrid == 0)
        {
            return Fail("bg_grid must be >= 1");
        }
        if (w < 2 || h < 2)
        {
            return Fail("image must be at least 2x2");
        }
        if (!EnsureCapacity(w, h))
        {
            return Fail($"frame {w}x{h} exceeds the extractor's {MaxWidth}x{MaxHeight} buffers");
        }

        // ── Pre-pass: coarse background grid + global noise σ (subsampled) ──
        int block = (int)Math.Min(config.BgGrid, int.MaxValue);
        BackgroundGrid bg = _bg;
        float sigma = bg.Build(pixels, w, h, block, Math.Max(block / 8, 1), _workers);
        int nx = bg.Nx;
        float k = config.SigmaThreshold;
        float kSigma = k * sigma;

        // ── Threshold pass: packed detection bit mask ──
        int wordsPerRow = (w + 63) / 64;
        Span<ulong> mask = _mask.AsSpan(0, wordsPerRow * h);
        if (IsParallel)
        {
            PackLitParallel(pixels, w, h, wordsPerRow, kSigma);
            SweepParallel(w, h, wordsPerRow);
        }
        else
        {
            BackgroundGrid.EnsureSize(ref _rowBlend, nx);
            Span<float> gridRow = _rowBlend.AsSpan(0, nx);
            Span<float> thr = _thr.AsSpan(0, w);
            for (int r = 0; r < h; r++)
            {
                bg.BlendRow(bg.RowParams(r), gridRow);
                bg.ThresholdRow(gridRow, kSigma, thr);
                if (UseSimd)
                {
                    Runs.PackLitRowSimd(pixels.Slice(r * w, w), thr, mask.Slice(r * wordsPerRow, wordsPerRow));
                }
                else
                {
                    Runs.PackLitRow(pixels.Slice(r * w, w), thr, mask.Slice(r * wordsPerRow, wordsPerRow));
                }
            }

            // ── Run-length sweep over the mask via the shared core ──
            Runs.SweepRunsMask(w, h, wordsPerRow, mask, _regions);
        }
        _regions.GroupByRegion();

        // ── Emit one centroid per region ── (origin at the geometric image centre)
        float cx = (float)(width - 1) / 2.0f;
        float cy = (float)(height - 1) / 2.0f;
        int nCentroids = 0;
        int numBlobsRaw = _regions.NRegions;
        ReadOnlySpan<Run> runs = _regions.Runs;
        for (int kreg = 0; kreg < _regions.NRegions; kreg++)
        {
            ReadOnlySpan<uint> regionRuns = _regions.RegionRuns(kreg);
            RegionExtent extent = _regions.Extent(regionRuns);
            int npix = extent.NPix;
            if (npix < config.MinPixels || npix > config.MaxPixels) continue;
            if (!extent.ClearOfBorder(config.BorderMargin, w, h)) continue;

            // Intensity-weighted moments over the run list, background re-interpolated per run.
            double sumW = 0.0, sumWx = 0.0, sumWy = 0.0, sumWxx = 0.0, sumWyy = 0.0, sumWxy = 0.0;
            float peakVal = float.NegativeInfinity;
            int peakX = 0;
            int peakY = 0;
            foreach (uint ri in regionRuns)
            {
                Run run = runs[(int)ri];
                int r = (int)run.Row;
                GridRowParams rp = bg.RowParams(r);
                int rowOff = r * w;
                for (int c = (int)run.C0; c <= (int)run.C1; c++)
                {
                    float p = pixels[rowOff + c];
                    double weight = RustMath.Max(p - bg.ValueAt(c, rp), 0.0f);
                    double cf = c;
                    double rf = r;
                    sumW += weight;
                    sumWx += weight * cf;
                    sumWy += weight * rf;
                    sumWxx += weight * cf * cf;
                    sumWyy += weight * rf * rf;
                    sumWxy += weight * cf * rf;
                    if (p > peakVal)
                    {
                        peakVal = p;
                        peakX = c;
                        peakY = r;
                    }
                }
            }
            if (sumW <= 0.0) continue;

            double fx = sumWx / sumW;
            double fy = sumWy / sumW;

            // Intensity-weighted central second moments (the statistic the CCL path reports as cov).
            double cxx = (sumWxx / sumW) - (fx * fx);
            double cyy = (sumWyy / sumW) - (fy * fy);
            double cxy = (sumWxy / sumW) - (fx * fy);
            if (config.MaxElongation is float maxElong && ExtractionMath.ElongationFromCov(cxx, cyy, cxy) > maxElong) continue;

            int pc = peakX;
            int pr = peakY;
            double peakBg = bg.ValueAt(pc, bg.RowParams(pr));
            unsafe
            {
                fixed (float* px = pixels)
                {
                    var sampler = new FastSampler(px, pixels.Length, w, pc, pr, peakBg);

                    bool saturated = config.SaturationLevel is float sat && peakVal >= sat;
                    if (ExtractionMath.FinishRegion(
                        npix, pc, pr, w, h, fx, fy, cxx, cyy, cxy, sumW, saturated,
                        config.MaxSharpness, cx, cy, ref sampler, out Centroid centroid))
                    {
                        AppendCentroid(ref nCentroids, centroid);
                    }
                }
            }
        }

        int count = SortAndTruncateByMass(nCentroids, config.MaxCentroids);
        float bgMean = bg.Level();
        stats = new CentroidExtractionStats(width, height, bgMean, sigma, bgMean + (k * sigma), numBlobsRaw, count);
        return CentroidExtractionStatus.Ok;
    }

    /// <summary>3×3 samples around the fast-path peak: <c>pixels[..] as f64 − bg(peak)</c> (constant background).</summary>
    /// <remarks>Holds a pointer to the pinned image (a plain struct, valid as a generic argument on every runtime).</remarks>
    private readonly unsafe struct FastSampler : IPeakSampler
    {
        private readonly float* _pixels;
        private readonly int _length;
        private readonly int _w;
        private readonly int _pc;
        private readonly int _pr;
        private readonly double _peakBg;

        public FastSampler(float* pixels, int length, int w, int pc, int pr, double peakBg)
        {
            _pixels = pixels;
            _length = length;
            _w = w;
            _pc = pc;
            _pr = pr;
            _peakBg = peakBg;
        }

        public double V(int dy, int dx) => new ReadOnlySpan<float>(_pixels, _length)[((_pr + dy) * _w) + _pc + dx] - _peakBg;
    }
}
