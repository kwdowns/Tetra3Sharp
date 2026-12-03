// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/ccl.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Tetra3Sharp.Numerics;

using Tetra3Sharp.Catalogs;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Format;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>The default connected-component-labeling path (Rust <c>ccl::extract_from_gray</c>).</summary>
public sealed partial class CentroidExtractor
{
    /// <summary>
    /// The Gaussian kernel spans 2·⌈3σ⌉+1 taps, so an absurd σ is a huge allocation, not a blur.
    /// </summary>
    private const float MaxMatchedFilterSigma = 64.0f;

    /// <summary>Annulus margin around a blob's bounding box for its local background.</summary>
    private const int AnnulusMargin = 5;

    /// <summary>
    /// The CCL pipeline over a row-major f32 image (<c>gray_input</c>, length <c>w·h</c>, already
    /// checked). Leaves the sorted, truncated centroids in <see cref="_sorted"/>.
    /// </summary>
    private CentroidExtractionStatus RunCcl(ReadOnlySpan<float> grayInput, int width, int height, CentroidExtractionConfig config, out CentroidExtractionStats stats)
    {
        stats = default;
        int w = width;
        int h = height;

        // ── Step 0: validate geometry and config ──
        if (w < 2 || h < 2)
        {
            return Fail($"image must be at least 2x2, got {width}x{height}");
        }
        if (config.LocalBgBlockSize == 0u)
        {
            return Fail("local_bg_block_size must be >= 1 (or None)");
        }
        if (!float.IsFinite(config.SigmaThreshold))
        {
            return Fail($"sigma_threshold must be finite, got {RustFloat(config.SigmaThreshold)}");
        }
        if (config.MatchedFilterSigma is float ms && float.IsFinite(ms) && ms > MaxMatchedFilterSigma)
        {
            return Fail($"matched_filter_sigma must be <= {RustFloat(MaxMatchedFilterSigma)} px, got {RustFloat(ms)}");
        }
        float? filterSigma = config.MatchedFilterSigma is float s0 && float.IsFinite(s0) && s0 > 0f ? s0 : null;
        if (!EnsureCapacity(w, h))
        {
            return Fail($"frame {w}x{h} exceeds the extractor's {MaxWidth}x{MaxHeight} buffers");
        }

        int n = w * h;
        Span<float> work = _work.AsSpan(0, n);

        // ── Steps 1-2: background model, residuals, and noise stats ──
        // `gray` is the measurement image; with `clamp` its readers take max(v, 0) (it is the
        // unclamped residual that doubles as the matched filter's input).
        ReadOnlySpan<float> gray;
        bool clamp;
        float bgMean;
        float bgSigma;

        if (config.LocalBgBlockSize is uint blockSize)
        {
            int bs = (int)Math.Min(blockSize, int.MaxValue);
            // Stride bs/16 (vs the fast path's bs/8); the build-time σ is ignored.
            _bg.Build(grayInput, w, h, bs, Math.Max(bs / 16, 1), _workers);

            // The residual subsample and its estimator run in the work buffer, which the fused
            // residual pass then overwrites (the subsample has at most w·h values).
            int nRes = IsParallel
                ? SubsampleResidualsParallel(grayInput, w, h, _bg, _work)
                : SubsampleResiduals(grayInput, w, h, _bg, work);
            (bgMean, bgSigma) = EstimateBackgroundFinite(work[..nRes], config);

            // Fused residual pass: the bilinear surface goes into the output row, then the
            // residuals replace it in place. Non-finite pixels are background (residual 0).
            if (IsParallel)
            {
                ResidualPassParallel(grayInput, w, h, filterSigma.HasValue, _work);
            }
            else
            {
                int nx = _bg.Nx;
                BackgroundGrid.EnsureSize(ref _rowBlend, nx);
                Span<float> rowBlend = _rowBlend.AsSpan(0, nx);
                for (int y = 0; y < h; y++)
                {
                    ResidualRow(grayInput.Slice(y * w, w), work.Slice(y * w, w), rowBlend, y, filterSigma.HasValue);
                }
            }
            gray = work;
            clamp = filterSigma.HasValue;
        }
        else
        {
            (bgMean, bgSigma) = EstimateBackground(grayInput, work, config);
            // Same non-finite policy as the local-background branch; the copy is only made when
            // the image actually contains such pixels.
            bool allFinite = UseSimd ? AllFiniteSimd(grayInput) : AllFinite(grayInput);
            if (allFinite)
            {
                gray = grayInput;
            }
            else
            {
                for (int i = 0; i < n; i++)
                {
                    float p = grayInput[i];
                    work[i] = float.IsFinite(p) ? p : bgMean;
                }
                gray = work;
            }
            clamp = false;
        }

        // ── Step 3: optional matched filter for thresholding only ──
        float maskThreshold;
        ReadOnlySpan<float> threshSrc;
        if (filterSigma is float sigma)
        {
            Span<float> filtered = _filtered.AsSpan(0, n);
            _blur.Blur(gray, w, h, sigma, filtered, _workers);
            float suppression = GaussianNoiseSuppression(sigma);
            maskThreshold = bgMean + (config.SigmaThreshold * bgSigma * suppression);
            threshSrc = filtered;
        }
        else
        {
            maskThreshold = bgMean + (config.SigmaThreshold * bgSigma);
            threshSrc = gray;
        }

        // ── Step 4: threshold into a bit mask, sweep into runs and regions ──
        int wordsPerRow = (w + 63) / 64;
        Span<ulong> mask = _mask.AsSpan(0, wordsPerRow * h);
        if (IsParallel)
        {
            PackAboveParallel(threshSrc, w, h, wordsPerRow, maskThreshold);
            SweepParallel(w, h, wordsPerRow);
        }
        else
        {
            for (int r = 0; r < h; r++)
            {
                if (UseSimd)
                {
                    Runs.PackAboveRowSimd(threshSrc.Slice(r * w, w), maskThreshold, mask.Slice(r * wordsPerRow, wordsPerRow));
                }
                else
                {
                    Runs.PackAboveRow(threshSrc.Slice(r * w, w), maskThreshold, mask.Slice(r * wordsPerRow, wordsPerRow));
                }
            }
            Runs.SweepRunsMask(w, h, wordsPerRow, mask, _regions);
        }

        // ── Step 5: compute centroids ── (origin at the geometric image centre)
        float cx = (float)(width - 1) / 2.0f;
        float cy = (float)(height - 1) / 2.0f;
        _regions.GroupByRegion();
        int nCentroids = 0;
        if (IsParallel)
        {
            nCentroids = RegionsParallel(gray, clamp, grayInput, wordsPerRow, w, h, cx, cy, config);
        }
        else
        {
            var ctx = new BlobContext(gray, clamp, grayInput, mask, wordsPerRow, w, h, cx, cy, config);
            for (int k = 0; k < _regions.NRegions; k++)
            {
                if (RegionCentroid(in ctx, k, _blob, out Centroid c))
                {
                    AppendCentroid(ref nCentroids, c);
                }
            }
        }
        int numBlobsRaw = _regions.NRegions;

        int count = SortAndTruncateByMass(nCentroids, config.MaxCentroids);
        stats = new CentroidExtractionStats(width, height, bgMean, bgSigma, maskThreshold, numBlobsRaw, count);
        return CentroidExtractionStatus.Ok;
    }

    /// <summary>
    /// The fused residual pass for image row <paramref name="y"/>: the bilinear surface goes into
    /// <paramref name="ur"/>, then the residuals replace it in place (<paramref name="filtered"/>:
    /// unclamped, for the matched filter; otherwise clamped at 0). Non-finite pixels give 0.
    /// </summary>
    private void ResidualRow(ReadOnlySpan<float> src, Span<float> ur, Span<float> rowBlend, int y, bool filtered)
    {
        int w = src.Length;
        _bg.BlendRow(_bg.RowParams(y), rowBlend);
        _bg.BlendColumns(rowBlend, ur);
        if (UseSimd)
        {
            ResidualRowSimd(src, ur, clampAtZero: !filtered);
        }
        else if (filtered)
        {
            for (int c = 0; c < w; c++)
            {
                float p = src[c];
                ur[c] = float.IsFinite(p) ? p - ur[c] : 0.0f;
            }
        }
        else
        {
            for (int c = 0; c < w; c++)
            {
                float p = src[c];
                ur[c] = float.IsFinite(p) ? RustMath.Max(p - ur[c], 0.0f) : 0.0f;
            }
        }
    }

    /// <summary>
    /// The fused residual pass for one row, four columns per <c>Vector128</c>: <paramref name="ur"/>
    /// holds the background surface on entry and <c>finite(p) ? p − bg : 0</c> on exit (with
    /// <paramref name="clampAtZero"/>, <c>finite(p) ? max(p − bg, 0) : 0</c>). Finite is
    /// <c>|p| &lt; +∞</c>; <c>f32::max(d, 0)</c> is <c>d &gt; 0 ? d : +0</c> for every d (NaN, −0
    /// and ±∞ included), so masking the difference gives the scalar bits.
    /// </summary>
    internal static void ResidualRowSimd(ReadOnlySpan<float> src, Span<float> ur, bool clampAtZero)
    {
        int w = src.Length;
        if (ur.Length < w) throw new ArgumentException("residual row is shorter than the source row", nameof(ur));
        ref float s0 = ref MemoryMarshal.GetReference(src);
        ref float u0 = ref MemoryMarshal.GetReference(ur);
        Vector128<float> inf = Vector128.Create(float.PositiveInfinity);
        int c = 0;
        for (; c + 4 <= w; c += 4)
        {
            Vector128<float> p = Vector128.LoadUnsafe(ref s0, (nuint)c);
            Vector128<float> d = Vector128.Subtract(p, Vector128.LoadUnsafe(ref u0, (nuint)c));
            Vector128<float> keep = Vector128.LessThan(Vector128.Abs(p), inf);
            if (clampAtZero) keep &= Vector128.GreaterThan(d, Vector128<float>.Zero);
            (d & keep).StoreUnsafe(ref u0, (nuint)c);
        }
        for (; c < w; c++)
        {
            float p = src[c];
            ur[c] = float.IsFinite(p) ? (clampAtZero ? RustMath.Max(p - ur[c], 0.0f) : p - ur[c]) : 0.0f;
        }
    }

    private static bool AllFinite(ReadOnlySpan<float> pixels)
    {
        for (int i = 0; i < pixels.Length; i++)
        {
            if (!float.IsFinite(pixels[i])) return false;
        }
        return true;
    }

    /// <summary><see cref="AllFinite"/> four values per vector (<c>|p| &lt; +∞</c>); a pure predicate.</summary>
    private static bool AllFiniteSimd(ReadOnlySpan<float> pixels)
    {
        ref float p0 = ref MemoryMarshal.GetReference(pixels);
        Vector128<float> inf = Vector128.Create(float.PositiveInfinity);
        int i = 0;
        for (; i + 4 <= pixels.Length; i += 4)
        {
            if (!Vector128.LessThanAll(Vector128.Abs(Vector128.LoadUnsafe(ref p0, (nuint)i)), inf)) return false;
        }
        for (; i < pixels.Length; i++)
        {
            if (!float.IsFinite(pixels[i])) return false;
        }
        return true;
    }

    /// <summary>
    /// Finite residuals against the bilinear surface at the block subsample lattice: sampled rows
    /// <c>y = k·stride</c>, column phase <c>k % stride</c>, row-major. Writes into
    /// <paramref name="output"/> and returns the count.
    /// </summary>
    internal int SubsampleResiduals(ReadOnlySpan<float> pixels, int w, int h, BackgroundGrid bg, Span<float> output)
    {
        int stride = bg.Stride;
        int nx = bg.Nx;
        int nRows = (h + stride - 1) / stride;
        BackgroundGrid.EnsureSize(ref _rowBlend, nx);
        Span<float> rowBlend = _rowBlend.AsSpan(0, nx);
        int count = 0;
        for (int k = 0; k < nRows; k++)
        {
            int y = k * stride;
            bg.BlendRow(bg.RowParams(y), rowBlend);
            ReadOnlySpan<float> row = pixels.Slice(y * w, w);
            int x = k % stride;
            while (x < w)
            {
                // A non-finite pixel gives a non-finite residual; this one test drops both.
                float r = row[x] - bg.ValueInRow(rowBlend, x);
                if (float.IsFinite(r)) output[count++] = r;
                x += stride;
            }
        }
        return count;
    }

    /// <summary>
    /// White-noise standard-deviation suppression factor <c>Σk²/(Σk)²</c> of the separable 2-D
    /// Gaussian blur, computed in f64 with the kernel replicated as numeris builds it.
    /// </summary>
    internal static float GaussianNoiseSuppression(float sigma)
    {
        long radius = (long)MathF.Ceiling(3.0f * sigma);
        double invTwoSigmaSq = 1.0 / (2.0 * (double)sigma * (double)sigma);
        double sum = 0.0;
        double sumSq = 0.0;
        for (long i = -radius; i <= radius; i++)
        {
            double wgt = Math.Exp(-(double)(i * i) * invTwoSigmaSq);
            sum += wgt;
            sumSq += wgt * wgt;
        }
        return (float)(sumSq / (sum * sum));
    }

    /// <summary>
    /// Estimate background level and noise over every finite pixel (Rust <c>estimate_background</c>),
    /// copying them into <paramref name="scratch"/> (at least the image size).
    /// </summary>
    internal static (float Mean, float Sigma) EstimateBackground(ReadOnlySpan<float> gray, Span<float> scratch, CentroidExtractionConfig config)
    {
        int count = 0;
        for (int i = 0; i < gray.Length; i++)
        {
            float v = gray[i];
            if (float.IsFinite(v)) scratch[count++] = v;
        }
        return EstimateBackgroundFinite(scratch[..count], config);
    }

    /// <summary>
    /// Median level and lower-half sigma-clipped noise of finite <paramref name="values"/>, which
    /// are reordered and compacted in place (Rust <c>estimate_background_finite</c>).
    /// </summary>
    internal static (float Mean, float Sigma) EstimateBackgroundFinite(Span<float> values, CentroidExtractionConfig config)
    {
        if (values.IsEmpty) return (0f, 0f);

        float median = ExtractionMath.MedianF32(values);

        // retain(v <= median), keeping the (permuted) order.
        int len = 0;
        for (int i = 0; i < values.Length; i++)
        {
            float v = values[i];
            if (v <= median) values[len++] = v;
        }
        Span<float> lowHalf = values[..len];

        float sigma = 0.0f;
        bool haveVarSum = false;
        double varSum = 0.0;
        for (int it = 0; it < config.SigmaClipIterations; it++)
        {
            if (lowHalf.IsEmpty) break;
            double sum;
            if (haveVarSum)
            {
                sum = varSum;
            }
            else
            {
                sum = 0.0;
                for (int i = 0; i < lowHalf.Length; i++) sum += Sq(lowHalf[i], median);
            }
            sigma = (float)Math.Sqrt(sum / lowHalf.Length);
            if (sigma < 1e-10f) break;
            float lo = median - (config.SigmaClipFactor * sigma);
            int before = lowHalf.Length;
            double keptSum = 0.0;
            int kept = 0;
            for (int i = 0; i < lowHalf.Length; i++)
            {
                float v = lowHalf[i];
                if (v >= lo)
                {
                    keptSum += Sq(v, median);
                    lowHalf[kept++] = v;
                }
            }
            lowHalf = lowHalf[..kept];
            if (lowHalf.Length == before) break; // converged
            varSum = keptSum;
            haveVarSum = true;
        }

        return (median, sigma);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double Sq(float v, float median)
    {
        double d = v - median;
        return d * d;
    }

    /// <summary>
    /// Gather into the front of <paramref name="output"/>, in raster order, the values of the window
    /// rows <c>r0..r1</c> × columns <c>c0..c1</c> whose mask bit is clear; returns how many. Every
    /// window value is written to the next slot and the slot advances only for unlit pixels, so
    /// <paramref name="output"/> must hold the whole window.
    /// </summary>
    internal static int GatherUnlit(ReadOnlySpan<float> gray, ReadOnlySpan<ulong> mask, int wordsPerRow, int w, int r0, int r1, int c0, int c1, Span<float> output)
    {
        int n = 0;
        for (int r = r0; r < r1; r++)
        {
            ReadOnlySpan<float> row = gray.Slice((r * w) + c0, c1 - c0);
            ReadOnlySpan<ulong> bits = mask.Slice(r * wordsPerRow, wordsPerRow);
            // Walk the row in pieces that each lie within one mask word.
            int c = c0;
            int i = 0;
            while (c < c1)
            {
                int take = Math.Min(64 - (c % 64), c1 - c);
                ulong word = bits[c / 64] >> (c % 64);
                for (int j = 0; j < take; j++)
                {
                    output[n] = row[i + j];
                    n += (int)(~word & 1UL);
                    word >>= 1;
                }
                i += take;
                c += take;
            }
        }
        return n;
    }

    /// <summary>The centroid of region <paramref name="k"/>, or false when a filter rejects it.</summary>
    private bool RegionCentroid(in BlobContext ctx, int k, BlobScratch s, out Centroid centroid)
    {
        centroid = default;
        CentroidExtractionConfig config = ctx.Config;
        int w = ctx.W;
        int h = ctx.H;
        ReadOnlySpan<uint> regionRuns = _regions.RegionRuns(k);
        RegionExtent extent = _regions.Extent(regionRuns);
        int pixelCount = extent.NPix;
        if (pixelCount < config.MinPixels || pixelCount > config.MaxPixels) return false;
        if (!extent.ClearOfBorder(config.BorderMargin, w, h)) return false;

        ReadOnlySpan<float> gray = ctx.Gray;
        bool clamp = ctx.Clamp;
        int minRow = extent.MinRow, maxRow = extent.MaxRow, minCol = extent.MinCol, maxCol = extent.MaxCol;

        // Reference pixel = bbox top-left, to keep moments numerically stable.
        int refCol = minCol;
        int refRow = minRow;

        // --- Per-blob local background from the annulus (unlit pixels of the expanded bbox) ---
        int r0 = Math.Max(minRow - AnnulusMargin, 0);
        int r1 = Math.Min(maxRow + AnnulusMargin + 1, h);
        int c0 = Math.Max(minCol - AnnulusMargin, 0);
        int c1 = Math.Min(maxCol + AnnulusMargin + 1, w);
        int window = (r1 - r0) * (c1 - c0);
        BackgroundGrid.EnsureSize(ref s.Annulus, window);
        int nAnnulus = GatherUnlit(gray, ctx.Mask, ctx.WordsPerRow, w, r0, r1, c0, c1, s.Annulus);
        Span<float> annulusVals = s.Annulus.AsSpan(0, nAnnulus);
        if (clamp)
        {
            for (int i = 0; i < annulusVals.Length; i++) annulusVals[i] = RustMath.Max(annulusVals[i], 0.0f);
        }

        // Median of annulus (residual local background in the bg-subtracted image).
        double localBg = ExtractionMath.MedianF32(annulusVals);

        // --- Single moment pass, tracking the peak in the same sweep ---
        double sumX = 0.0, sumY = 0.0, sumXx = 0.0, sumYy = 0.0, sumXy = 0.0, sumI = 0.0;
        float peakVal = float.NegativeInfinity;
        int peakCol = refCol;
        int peakRow = refRow;
        ReadOnlySpan<Run> runs = _regions.Runs;
        foreach (uint ri in regionRuns)
        {
            Run run = runs[(int)ri];
            int r = (int)run.Row;
            int rowOff = r * w;
            for (int c = (int)run.C0; c <= (int)run.C1; c++)
            {
                float raw = Px(gray, clamp, rowOff + c);
                if (raw > peakVal)
                {
                    peakVal = raw;
                    peakCol = c;
                    peakRow = r;
                }
                double intensity = RustMath.Max(raw - localBg, 0.0);
                double dx = (double)c - refCol;
                double dy = (double)r - refRow;
                sumX += dx * intensity;
                sumY += dy * intensity;
                sumXx += dx * dx * intensity;
                sumYy += dy * dy * intensity;
                sumXy += dx * dy * intensity;
                sumI += intensity;
            }
        }

        if (sumI <= 0.0) return false;

        double dxBar = sumX / sumI;
        double dyBar = sumY / sumI;
        double xbar = refCol + dxBar;
        double ybar = refRow + dyBar;
        double cxx = (sumXx / sumI) - (dxBar * dxBar);
        double cyy = (sumYy / sumI) - (dyBar * dyBar);
        double cxy = (sumXy / sumI) - (dxBar * dyBar);

        // Elongation filter on the same intensity-weighted moments reported as `cov`.
        if (config.MaxElongation is float maxElong && ExtractionMath.ElongationFromCov(cxx, cyy, cxy) > maxElong) return false;

        // Saturation is judged on the RAW sensor value at the peak.
        float rawPeak = ctx.Raw[(peakRow * w) + peakCol];
        bool saturated = config.SaturationLevel is float sat && rawPeak >= sat;

        // --- Minimal deblending (see DeblendMode) ---
        if (config.Deblend == DeblendMode.Reject && !saturated)
        {
            double thresh = localBg + (0.3 * (peakVal - localBg));
            int nMax = 0;
            foreach (uint ri in regionRuns)
            {
                Run run = runs[(int)ri];
                int r = (int)run.Row;
                int rowOff = r * w;
                for (int c = (int)run.C0; c <= (int)run.C1; c++)
                {
                    float v = Px(gray, clamp, rowOff + c);
                    if (v <= thresh) continue;
                    bool isMax = true;
                    for (int dr = -1; dr <= 1 && isMax; dr++)
                    {
                        for (int dc = -1; dc <= 1; dc++)
                        {
                            if (dr == 0 && dc == 0) continue;
                            int rr = r + dr;
                            int cc = c + dc;
                            if (rr < 0 || cc < 0 || rr >= h || cc >= w) continue;
                            if (Px(gray, clamp, (rr * w) + cc) >= v)
                            {
                                isMax = false;
                                break;
                            }
                        }
                    }
                    if (isMax)
                    {
                        if (nMax == s.Maxima.Length)
                        {
                            Array.Resize(ref s.Maxima, s.Maxima.Length * 2);
                        }
                        s.Maxima[nMax++] = new Maximum(v, c, r);
                    }
                }
            }
            BackgroundGrid.EnsureSize(ref s.MaximaScratch, nMax);
            Span<Maximum> maxima = s.Maxima.AsSpan(0, nMax);
            StableSort.Sort(maxima, s.MaximaScratch, default(MaximumDesc));
            int nKept = 0;
            for (int m = 0; m < maxima.Length; m++)
            {
                int c = maxima[m].C;
                int r = maxima[m].R;
                bool distinct = true;
                for (int q = 0; q < nKept; q++)
                {
                    double dx = (double)c - s.Kept[q].C;
                    double dy = (double)r - s.Kept[q].R;
                    if (!((dx * dx) + (dy * dy) > 4.0))
                    {
                        distinct = false;
                        break;
                    }
                }
                if (distinct)
                {
                    s.Kept[nKept++] = (c, r);
                    if (nKept > 1) return false;
                }
            }
        }

        unsafe
        {
            fixed (float* g = gray)
            {
                var sampler = new CclSampler(g, gray.Length, clamp, w, peakCol, peakRow, localBg);
                return ExtractionMath.FinishRegion(
                    pixelCount, peakCol, peakRow, w, h, xbar, ybar, cxx, cyy, cxy, sumI, saturated,
                    config.MaxSharpness, ctx.Cx, ctx.Cy, ref sampler, out centroid);
            }
        }
    }

    /// <summary>The measurement image's value at flat index <paramref name="i"/> (clamped at 0 on read when <paramref name="clamp"/>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Px(ReadOnlySpan<float> gray, bool clamp, int i)
    {
        float v = gray[i];
        return clamp ? RustMath.Max(v, 0.0f) : v;
    }

    /// <summary>Read-only inputs shared by every region of one extraction.</summary>
    private readonly ref struct BlobContext
    {
        public readonly ReadOnlySpan<float> Gray;
        public readonly bool Clamp;
        public readonly ReadOnlySpan<float> Raw;
        public readonly ReadOnlySpan<ulong> Mask;
        public readonly int WordsPerRow;
        public readonly int W;
        public readonly int H;
        public readonly float Cx;
        public readonly float Cy;
        public readonly CentroidExtractionConfig Config;

        public BlobContext(ReadOnlySpan<float> gray, bool clamp, ReadOnlySpan<float> raw, ReadOnlySpan<ulong> mask, int wordsPerRow, int w, int h, float cx, float cy, CentroidExtractionConfig config)
        {
            Gray = gray;
            Clamp = clamp;
            Raw = raw;
            Mask = mask;
            WordsPerRow = wordsPerRow;
            W = w;
            H = h;
            Cx = cx;
            Cy = cy;
            Config = config;
        }
    }

    /// <summary>3×3 background-subtracted samples around the CCL peak: <c>px(..) as f64 − local_bg</c>.</summary>
    /// <remarks>Holds a pointer to the pinned image (a plain struct, valid as a generic argument on every runtime).</remarks>
    private readonly unsafe struct CclSampler : IPeakSampler
    {
        private readonly float* _gray;
        private readonly int _length;
        private readonly bool _clamp;
        private readonly int _w;
        private readonly int _pc;
        private readonly int _pr;
        private readonly double _localBg;

        public CclSampler(float* gray, int length, bool clamp, int w, int pc, int pr, double localBg)
        {
            _gray = gray;
            _length = length;
            _clamp = clamp;
            _w = w;
            _pc = pc;
            _pr = pr;
            _localBg = localBg;
        }

        public double V(int dy, int dx) => Px(new ReadOnlySpan<float>(_gray, _length), _clamp, ((_pr + dy) * _w) + _pc + dx) - _localBg;
    }

    /// <summary>A deblend candidate maximum <c>(v, c, r)</c>.</summary>
    internal readonly record struct Maximum(float V, int C, int R);

    /// <summary>Descending by value with <c>partial_cmp(..).unwrap_or(Equal)</c> (ties keep raster order in a stable sort).</summary>
    private readonly struct MaximumDesc : IComparer<Maximum>
    {
        public int Compare(Maximum x, Maximum y) => default(PartialOrderF32Desc).Compare(x.V, y.V);
    }
}
