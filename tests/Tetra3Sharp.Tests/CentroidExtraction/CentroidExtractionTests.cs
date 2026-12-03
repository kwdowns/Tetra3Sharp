// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;
using static Tetra3Sharp.CentroidExtraction.CentroidExtractionFunctions;

namespace Tetra3Sharp.Tests.CentroidExtraction;

/// <summary>
/// The unit tests of <c>centroid_extraction/mod.rs</c>. <c>test_to_grayscale_f32_luma8_direct_arms_match_to_luma8</c>
/// is not ported (the <c>image</c> crate path is not); the image half of
/// <c>test_extractor_reuse_is_bit_identical</c> runs through the u8 luma entry instead.
/// </summary>
public sealed class CentroidExtractionTests
{
    private static readonly CentroidExtractionConfig Default = new();

    [Fact]
    public void TestCclRejectsDegenerateGeometry()
    {
        // Zero-size and 1-wide images used to panic rather than return an error.
        Assert.Throws<PlateSolveException>(() => ExtractCentroidsFromRaw([], 0, 0, Default));
        Assert.Throws<PlateSolveException>(() => ExtractCentroidsFromRaw([1.0f], 1, 1, Default));
    }

    /// <summary>
    /// A reused extractor must give exactly the free functions' output, including after a larger
    /// frame left stale data in its buffers and with the matched filter both on and off.
    /// </summary>
    [Fact]
    public void TestExtractorReuseIsBitIdentical()
    {
        static float[] Scene(int w, int h, uint seed)
        {
            float[] pixels = StarScenes.Flat(w, h, 50.0f);
            uint state = unchecked((seed * 2_654_435_761u) + 1);
            uint Next()
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                return state;
            }
            for (int i = 0; i < pixels.Length; i++) pixels[i] += Next() % 7; // a little quantized noise
            for (int k = 0; k < 12; k++)
            {
                float sx = 8.0f + (Next() % (uint)(w - 16));
                float sy = 8.0f + (Next() % (uint)(h - 16));
                float amp = 300.0f + (100.0f * (k % 5));
                for (int row = 0; row < h; row++)
                {
                    for (int col = 0; col < w; col++)
                    {
                        float dx = col - sx;
                        float dy = row - sy;
                        pixels[(row * w) + col] += amp * MathF.Exp(-((dx * dx) + (dy * dy)) / (2.0f * 1.5f * 1.5f));
                    }
                }
            }
            return pixels;
        }

        CentroidExtractionConfig filtered = Default;
        CentroidExtractionConfig unfiltered = Default with { MatchedFilterSigma = null };
        CentroidExtractionConfig globalBg = Default with { LocalBgBlockSize = null };
        // (w, h, config) sequence: big → small → big, filter on/off, local/global bg.
        (int W, int H, CentroidExtractionConfig Cfg)[] frames =
        [
            (160, 120, filtered),
            (96, 80, filtered),
            (96, 80, unfiltered),
            (160, 120, globalBg),
            (130, 70, filtered),
            (96, 80, filtered),
        ];
        var extractor = new CentroidExtractor(160, 120);
        for (int i = 0; i < frames.Length; i++)
        {
            (int w, int h, CentroidExtractionConfig cfg) = frames[i];
            float[] pixels = Scene(w, h, (uint)i + 1);
            CentroidExtractionResult fresh = ExtractCentroidsFromRaw(pixels, w, h, cfg);
            Assert.True(fresh.Centroids.Length >= 3, $"frame {i}: {fresh.Centroids.Length} stars");
            CentroidExtractionResult reused = extractor.ExtractFromRaw(pixels, w, h, cfg);
            AssertSame(fresh, reused);
        }

        // The u8 luma path (in place of Rust's Luma16 image path) shares the input buffer across
        // sizes too, at a padded stride, and equals the f32 path on the converted values.
        foreach ((int w, int h) in new[] { (160, 120), (96, 80), (160, 120) })
        {
            float[] pixels = Scene(w, h, 7);
            int stride = w + 5;
            byte[] luma = new byte[stride * h];
            float[] asFloat = new float[w * h];
            for (int r = 0; r < h; r++)
            {
                for (int c = 0; c < w; c++)
                {
                    byte v = (byte)Math.Min(pixels[(r * w) + c], 255f);
                    luma[(r * stride) + c] = v;
                    asFloat[(r * w) + c] = v;
                }
            }
            CentroidExtractionResult fresh = new CentroidExtractor(w, h).Extract(luma, w, h, stride, filtered);
            CentroidExtractionResult reused = extractor.Extract(luma, w, h, stride, filtered);
            AssertSame(fresh, reused);
            AssertSame(fresh, ExtractCentroidsFromRaw(asFloat, w, h, filtered));
        }
    }

    internal static void AssertSame(CentroidExtractionResult a, CentroidExtractionResult b)
    {
        Assert.Equal(a.Centroids.Length, b.Centroids.Length);
        for (int i = 0; i < a.Centroids.Length; i++)
        {
            Centroid x = a.Centroids[i], y = b.Centroids[i];
            Assert.Equal(BitConverter.SingleToInt32Bits(x.X), BitConverter.SingleToInt32Bits(y.X));
            Assert.Equal(BitConverter.SingleToInt32Bits(x.Y), BitConverter.SingleToInt32Bits(y.Y));
            Assert.Equal(x.Mass.HasValue, y.Mass.HasValue);
            Assert.Equal(BitConverter.SingleToInt32Bits(x.Mass ?? 0f), BitConverter.SingleToInt32Bits(y.Mass ?? 0f));
            Assert.Equal(x.Cov, y.Cov);
        }
        Assert.Equal(BitConverter.SingleToInt32Bits(a.BackgroundMean), BitConverter.SingleToInt32Bits(b.BackgroundMean));
        Assert.Equal(BitConverter.SingleToInt32Bits(a.BackgroundSigma), BitConverter.SingleToInt32Bits(b.BackgroundSigma));
        Assert.Equal(BitConverter.SingleToInt32Bits(a.Threshold), BitConverter.SingleToInt32Bits(b.Threshold));
        Assert.Equal(a.NumBlobsRaw, b.NumBlobsRaw);
    }

    [Fact]
    public void TestCclRejectsBadConfig()
    {
        float[] pixels = new float[16 * 16];
        Assert.Throws<PlateSolveException>(() => ExtractCentroidsFromRaw(pixels, 16, 16, Default with { LocalBgBlockSize = 0 }));
        Assert.Throws<PlateSolveException>(() => ExtractCentroidsFromRaw(pixels, 16, 16, Default with { SigmaThreshold = float.NaN }));
    }

    [Fact]
    public void TestBackgroundEstimation()
    {
        // Uniform image: background should be ~100, sigma ~0.
        float[] pixels = StarScenes.Flat(100, 100, 100.0f);
        (float mean, float sigma) = CentroidExtractor.EstimateBackground(pixels, new float[pixels.Length], Default);
        Assert.True(Math.Abs(mean - 100.0f) < 1.0f);
        Assert.True(sigma < 1.0f);
    }

    [Fact]
    public void TestExtractFromRawSingleStar()
    {
        const int width = 64, height = 64;
        float[] pixels = StarScenes.Flat(width, height, 10.0f);
        // Place a bright Gaussian-ish star near centre.
        StarScenes.AddGaussian(pixels, width, height, 32.0f, 32.0f, 1000.0f, 2.0f);
        CentroidExtractionConfig config = Default with { SigmaThreshold = 3.0f, MinPixels = 2 };
        CentroidExtractionResult result = ExtractCentroidsFromRaw(pixels, width, height, config);
        Assert.Single(result.Centroids);
        Centroid c = result.Centroids[0];
        Assert.True(Math.Abs(c.X) < 1.0f, $"Expected x near 0, got {c.X}");
        Assert.True(Math.Abs(c.Y) < 1.0f, $"Expected y near 0, got {c.Y}");
        Assert.True(c.Mass!.Value > 0.0f);
    }

    [Fact]
    public void TestFastPathRejectsTrailsAndGiantRegions()
    {
        // A giant bright disc (> max_pixels) and a thin streak must not outrank the real star.
        // bg_grid is the frame size so the coarse background cannot absorb the disc.
        const int width = 256, height = 256;
        float[] pixels = StarScenes.RenderStars(width, height, 100.0f, 0.0f, 4.0f, 1.5f, [(190.0f, 190.0f, 800.0f)]);
        // Flat disc, radius 60 → ~11.3k px, over the default max_pixels.
        for (int row = 0; row < height; row++)
        {
            for (int col = 0; col < width; col++)
            {
                float dx = col - 80.0f, dy = row - 80.0f;
                if ((dx * dx) + (dy * dy) < 60.0f * 60.0f) pixels[(row * 256) + col] += 500.0f;
            }
        }
        // Thin bright streak: 60 px long, 1 px tall, clear of both the disc and the star.
        for (int col = 20; col < 80; col++) pixels[(230 * 256) + col] += 500.0f;

        var baseCfg = new FastCentroidConfig { SigmaThreshold = 5.0f, BgGrid = 256 };
        // Default max_pixels rejects the disc; the streak needs elongation.
        CentroidExtractionResult res = ExtractCentroidsFast(pixels, width, height, baseCfg);
        Assert.True(res.Centroids.Length == 2, "star + streak expected");
        Assert.True(res.Centroids.All(c => Math.Abs(c.X - (80.0f - 127.5f)) > 10.0f), "disc should be rejected by max_pixels");

        FastCentroidConfig gated = baseCfg with { MaxElongation = 3.0f, MinPixels = 5 };
        res = ExtractCentroidsFast(pixels, width, height, gated);
        Assert.True(res.Centroids.Length == 1, "only the real star should survive");
        Assert.True(Math.Abs(res.Centroids[0].X - (190.0f - 127.5f)) < 1.0f && Math.Abs(res.Centroids[0].Y - (190.0f - 127.5f)) < 1.0f);
        Assert.True(res.Centroids[0].Cov.HasValue, "fast path now reports cov");
    }

    [Fact]
    public void TestLogParabolaSubpixelAccuracy()
    {
        // A Gaussian PSF is exactly quadratic in log intensity, so the refined position of a
        // bright, point-sampled Gaussian star is accurate at every sub-pixel phase.
        const int width = 64, height = 64;
        foreach ((float px, float py) in new[] { (30.0f, 31.0f), (30.25f, 31.25f), (30.5f, 31.4f), (29.75f, 30.6f) })
        {
            float[] pixels = StarScenes.RenderStars(width, height, 100.0f, 0.0f, 2.0f, 1.3f, [(px, py, 5000.0f)]);
            CentroidExtractionConfig cfg = Default with { SigmaThreshold = 5.0f, LocalBgBlockSize = null, MatchedFilterSigma = null };
            CentroidExtractionResult res = ExtractCentroidsFromRaw(pixels, width, height, cfg);
            Assert.True(res.Centroids.Length == 1, $"phase ({px}, {py})");
            Centroid c = res.Centroids[0];
            float ex = c.X - (px - 31.5f), ey = c.Y - (py - 31.5f);
            Assert.True(Math.Abs(ex) < 0.02f && Math.Abs(ey) < 0.02f, $"phase ({px}, {py}): error ({ex:F4}, {ey:F4}) px");
        }
    }

    [Fact]
    public void TestBorderMargin()
    {
        // A star half-off the frame edge centroids to a biased interior position; border_margin
        // drops it while keeping the interior star.
        const int width = 64, height = 64;
        float[] pixels = StarScenes.RenderStars(width, height, 100.0f, 0.0f, 2.0f, 1.5f, [(1.0f, 30.0f, 1000.0f), (40.0f, 30.0f, 1000.0f)]);
        CentroidExtractionConfig baseCfg = Default with { SigmaThreshold = 5.0f, LocalBgBlockSize = null };
        CentroidExtractionResult all = ExtractCentroidsFromRaw(pixels, width, height, baseCfg);
        Assert.True(all.Centroids.Length == 2, "margin off: both detected");

        CentroidExtractionResult res = ExtractCentroidsFromRaw(pixels, width, height, baseCfg with { BorderMargin = 4 });
        Assert.True(res.Centroids.Length == 1, "edge-truncated star dropped");
        Assert.True(Math.Abs(res.Centroids[0].X - (40.0f - 31.5f)) < 0.5f);

        // Fast path honours the same knob.
        res = ExtractCentroidsFast(pixels, width, height, new FastCentroidConfig { SigmaThreshold = 5.0f, BorderMargin = 4 });
        Assert.True(res.Centroids.Length == 1, "fast path drops the edge star");
    }

    [Fact]
    public void TestDeblendReject()
    {
        // A blended pair (4 px apart) merges into one blob; Off keeps the merged centroid, Reject
        // drops it while keeping the isolated star. A saturated flat-top star is exempt.
        const int width = 96, height = 96;
        float[] pixels = StarScenes.RenderStars(width, height, 100.0f, 0.0f, 4.0f, 1.3f,
            [(30.0f, 30.0f, 2000.0f), (34.0f, 30.0f, 1500.0f), (70.0f, 70.0f, 2000.0f)]);
        CentroidExtractionConfig baseCfg = Default with { SigmaThreshold = 5.0f, LocalBgBlockSize = null };
        CentroidExtractionResult merged = ExtractCentroidsFromRaw(pixels, width, height, baseCfg);
        Assert.True(merged.Centroids.Length == 2, "pair merges into one blob");

        CentroidExtractionResult res = ExtractCentroidsFromRaw(pixels, width, height, baseCfg with { Deblend = DeblendMode.Reject });
        Assert.True(res.Centroids.Length == 1, "blended blob rejected");
        Assert.True(Math.Abs(res.Centroids[0].X - (70.0f - 47.5f)) < 0.5f, "isolated star survives");

        // Saturated exemption: clip the pair's peaks flat and mark the level.
        for (int i = 0; i < pixels.Length; i++) pixels[i] = MathF.Min(pixels[i], 600.0f);
        CentroidExtractionConfig sat = baseCfg with { Deblend = DeblendMode.Reject, SaturationLevel = 600.0f };
        res = ExtractCentroidsFromRaw(pixels, width, height, sat);
        Assert.True(res.Centroids.Length == 2, "saturated blobs exempt from deblend rejection");
    }

    [Fact]
    public void TestDeblendRejectSaturationLocalBg()
    {
        // Saturation must be judged on the RAW sensor value, not the background-subtracted residual.
        const int width = 96, height = 96;
        const float bg = 100.0f, clip = 600.0f;
        float[] pixels = StarScenes.RenderStars(width, height, bg, 0.0f, 4.0f, 1.3f,
            [(30.0f, 30.0f, 2000.0f), (34.0f, 30.0f, 1500.0f), (70.0f, 70.0f, 2000.0f)]);
        for (int i = 0; i < pixels.Length; i++) pixels[i] = MathF.Min(pixels[i], clip);
        Assert.True(clip - bg < clip);

        CentroidExtractionConfig sat = Default with
        {
            Deblend = DeblendMode.Reject,
            SaturationLevel = clip,
            LocalBgBlockSize = 16,
            SigmaThreshold = 5.0f,
        };
        CentroidExtractionResult res = ExtractCentroidsFromRaw(pixels, width, height, sat);
        Assert.True(res.Centroids.Length == 2, "saturated blobs exempt from deblend rejection on the local-bg path");
    }

    [Fact]
    public void TestCentroidAccuracyEnsemble()
    {
        // Ensemble centroid RMSE vs truth for noisy stars at deterministic pseudo-random
        // sub-pixel phases, at two PSF widths (σ 0.9 undersampled, σ 1.5 defocused).
        const int width = 96, height = 96;
        foreach ((float sigmaPx, float amp, float bound) in new[] { (0.9f, 3000.0f, 0.03f), (1.5f, 3000.0f, 0.03f), (1.5f, 300.0f, 0.12f) })
        {
            double se = 0.0;
            int n = 0;
            for (ulong trial = 0; trial < 40; trial++)
            {
                // splitmix64-derived sub-pixel phase
                ulong z = SplitMix64.HashNoFinalShift(trial);
                float px = 47.0f + (((float)(z >> 40) / 16_777_216.0f) - 0.5f);
                float py = 47.0f + (((float)((z >> 16) & 0xFF_FFFF) / 16_777_216.0f) - 0.5f);
                float[] pixels = StarScenes.RenderStars(width, height, 100.0f, 0.0f, 20.0f, sigmaPx, [(px, py, amp)]);
                CentroidExtractionConfig cfg = Default with { SigmaThreshold = 5.0f, LocalBgBlockSize = null };
                CentroidExtractionResult res = ExtractCentroidsFromRaw(pixels, width, height, cfg);
                Assert.True(res.Centroids.Length == 1, $"σ={sigmaPx} amp={amp} trial={trial}");
                Centroid c = res.Centroids[0];
                double ex = c.X - (px - 47.5f), ey = c.Y - (py - 47.5f);
                se += (ex * ex) + (ey * ey);
                n++;
            }
            double rmse = Math.Sqrt(se / (2 * n));
            Assert.True(rmse < bound, $"σ={sigmaPx} amp={amp}: RMSE {rmse:F4} px exceeds {bound}");
        }
    }

    [Fact]
    public void TestBackgroundExtrapolatesAtBorders()
    {
        // Steep gradient on a frame only 2 background blocks wide: linear extrapolation beyond the
        // outer block centres must model the border band away.
        const int width = 128, height = 128;
        float[] pixels = StarScenes.RenderStars(width, height, 100.0f, 30.0f, 20.0f, 1.5f, []);
        CentroidExtractionResult res = ExtractCentroidsFromRaw(pixels, width, height, Default with { SigmaThreshold = 5.0f });
        Assert.True(res.Centroids.Length == 0, "gradient border band produced detections");
    }

    [Fact]
    public void TestMatchedFilterDepthGain()
    {
        // A star too faint for the unfiltered 5σ cut is recovered with the matched filter on, at
        // the same sigma_threshold.
        const int width = 64, height = 64;
        float[] pixels = StarScenes.RenderStars(width, height, 100.0f, 0.0f, 20.0f, 1.5f, [(30.0f, 30.0f, 20.0f)]);
        CentroidExtractionConfig baseCfg = Default with { SigmaThreshold = 5.0f, LocalBgBlockSize = null, MatchedFilterSigma = null };
        CentroidExtractionResult unfiltered = ExtractCentroidsFromRaw(pixels, width, height, baseCfg);
        Assert.True(unfiltered.Centroids.Length == 0, "star should sit below the unfiltered cut");

        CentroidExtractionResult filtered = ExtractCentroidsFromRaw(pixels, width, height, baseCfg with { MatchedFilterSigma = 1.5f });
        Assert.True(filtered.Centroids.Length == 1, "matched filter should recover the faint star");
        Assert.True(Math.Abs(filtered.Centroids[0].X - (30.0f - 31.5f)) < 1.0f);
        Assert.True(Math.Abs(filtered.Centroids[0].Y - (30.0f - 31.5f)) < 1.0f);
    }

    [Fact]
    public void TestMatchedFilterNoNoiseFalsePositives()
    {
        // Pure noise + gradient with the (default-on) filter and local background: the
        // compensated threshold must keep false positives at zero.
        const int width = 256, height = 256;
        float[] pixels = StarScenes.RenderStars(width, height, 100.0f, 10.0f, 20.0f, 1.5f, []);
        CentroidExtractionResult res = ExtractCentroidsFromRaw(pixels, width, height, Default with { SigmaThreshold = 5.0f });
        Assert.True(res.Centroids.Length == 0, "noise-only frame produced detections");
    }

    private readonly struct HotSampler : IPeakSampler
    {
        public double V(int dy, int dx) => dy == 0 && dx == 0 ? 100.0 : 0.0;
    }

    private readonly struct FlatSampler : IPeakSampler
    {
        public double V(int dy, int dx) => 50.0;
    }

    private readonly struct CornerSampler : IPeakSampler
    {
        public double V(int dy, int dx) => dy == 0 && dx == 0 ? 90.0 : 30.0;
    }

    private readonly struct NegativeSampler : IPeakSampler
    {
        public double V(int dy, int dx) => -1.0;
    }

    [Fact]
    public void TestPeakSharpnessValues()
    {
        // Lone hot pixel: all 8 neighbours zero → sharpness exactly 1.
        var hot = default(HotSampler);
        Assert.True(ExtractionMath.PeakSharpness(1, 1, 3, 3, ref hot, out double s));
        Assert.Equal(1.0, s);
        // Flat plateau: neighbours equal the peak → sharpness 0.
        var flat = default(FlatSampler);
        Assert.True(ExtractionMath.PeakSharpness(1, 1, 3, 3, ref flat, out s));
        Assert.Equal(0.0, s);
        // Corner peak: only the 3 in-bounds neighbours are averaged.
        var corner = default(CornerSampler);
        Assert.True(ExtractionMath.PeakSharpness(0, 0, 3, 3, ref corner, out s));
        Assert.Equal((90.0 - 30.0) / 90.0, s);
        // Non-positive peak: undefined.
        var neg = default(NegativeSampler);
        Assert.False(ExtractionMath.PeakSharpness(1, 1, 3, 3, ref neg, out _));
    }

    [Fact]
    public void TestSharpnessGateRejectsHotPixel()
    {
        // A real star plus a single hot pixel: the matched filter smears the hot pixel into a blob
        // that passes min_pixels, but its sharpness on the unfiltered image trips the gate.
        const int width = 64, height = 64;
        float[] pixels = StarScenes.RenderStars(width, height, 10.0f, 0.0f, 2.0f, 1.5f, [(20.0f, 20.0f, 800.0f)]);
        pixels[(44 * 64) + 44] += 1200.0f;

        CentroidExtractionConfig baseCfg = Default with
        {
            SigmaThreshold = 4.0f,
            MinPixels = 3,
            MatchedFilterSigma = 1.5f,
            LocalBgBlockSize = null,
            MaxSharpness = 0.9f,
        };
        CentroidExtractionResult gated = ExtractCentroidsFromRaw(pixels, width, height, baseCfg);
        Assert.True(gated.Centroids.Length == 1, "hot pixel should be rejected by the sharpness gate");
        Assert.True(Math.Abs(gated.Centroids[0].X - (20.0f - 31.5f)) < 1.0f);

        CentroidExtractionResult all = ExtractCentroidsFromRaw(pixels, width, height, baseCfg with { MaxSharpness = null });
        Assert.True(all.Centroids.Length == 2, "gate disabled: hot pixel should be detected");
    }

    [Fact]
    public void TestFastPathSharpnessGate()
    {
        // Single hot pixel with min_pixels = 1: only the sharpness gate can reject it.
        const int width = 64, height = 64;
        float[] pixels = StarScenes.RenderStars(width, height, 10.0f, 0.0f, 2.0f, 1.5f, [(20.0f, 20.0f, 800.0f)]);
        pixels[(44 * 64) + 44] += 1200.0f;

        var baseCfg = new FastCentroidConfig { SigmaThreshold = 4.0f, MinPixels = 1, MaxSharpness = 0.9f };
        CentroidExtractionResult gated = ExtractCentroidsFast(pixels, width, height, baseCfg);
        Assert.True(gated.Centroids.Length == 1, "hot pixel should be rejected");

        CentroidExtractionResult all = ExtractCentroidsFast(pixels, width, height, baseCfg with { MaxSharpness = null });
        Assert.True(all.Centroids.Length == 2, "gate disabled: hot pixel detected");
    }

    [Fact]
    public void TestSaturationGuardKeepsCom()
    {
        // A clipped (flat-top) star: with saturation_level set the refinement is skipped and the
        // CoM position kept; the symmetric clipped PSF still centroids onto the true position.
        const int width = 64, height = 64;
        float[] raw = StarScenes.RenderStars(width, height, 10.0f, 0.0f, 1.0f, 2.0f, [(30.0f, 33.0f, 20000.0f)]);
        float[] clipped = new float[raw.Length];
        for (int i = 0; i < raw.Length; i++) clipped[i] = MathF.Min(raw[i], 1000.0f);

        CentroidExtractionConfig config = Default with { SigmaThreshold = 4.0f, SaturationLevel = 1000.0f, LocalBgBlockSize = null };
        CentroidExtractionResult res = ExtractCentroidsFromRaw(clipped, width, height, config);
        Assert.Single(res.Centroids);
        Centroid c = res.Centroids[0];
        Assert.True(Math.Abs(c.X - (30.0f - 31.5f)) < 0.3f && Math.Abs(c.Y - (33.0f - 31.5f)) < 0.3f, $"saturated star CoM off: ({c.X}, {c.Y})");
    }

    /// <summary>A +inf or NaN pixel must not become a centroid on either path.</summary>
    [Fact]
    public void TestNonFinitePixelsDoNotBecomeCentroids()
    {
        const int w = 256, h = 256;
        (float, float, float)[] stars = [(60.0f, 70.0f, 3000.0f), (180.0f, 50.0f, 2500.0f), (120.0f, 200.0f, 2000.0f), (210.0f, 190.0f, 1500.0f)];
        float[] clean = StarScenes.RenderStars(w, h, 100.0f, 0.0f, 2.0f, 1.5f, stars);
        float[] dirty = (float[])clean.Clone();
        dirty[(10 * w) + 10] = float.PositiveInfinity;
        dirty[(60 * w) + 100] = float.NaN;
        dirty[(150 * w) + 30] = float.NegativeInfinity;

        void Check(string name, CentroidExtractionResult cleanRes, CentroidExtractionResult dirtyRes)
        {
            Assert.True(cleanRes.Centroids.Length == stars.Length, $"{name}: baseline star count");
            Assert.True(dirtyRes.Centroids.Length == cleanRes.Centroids.Length, $"{name}: non-finite pixels changed the star count");
            foreach (Centroid c in dirtyRes.Centroids)
            {
                Assert.True(float.IsFinite(c.X) && float.IsFinite(c.Y) && c.Mass is float m && float.IsFinite(m), $"{name}: non-finite centroid {c}");
            }
        }

        Check("ccl", ExtractCentroidsFromRaw(clean, w, h, Default), ExtractCentroidsFromRaw(dirty, w, h, Default));
        CentroidExtractionConfig globalCfg = Default with { LocalBgBlockSize = null };
        Check("ccl-global-bg", ExtractCentroidsFromRaw(clean, w, h, globalCfg), ExtractCentroidsFromRaw(dirty, w, h, globalCfg));
        var fastCfg = new FastCentroidConfig();
        Check("fast", ExtractCentroidsFast(clean, w, h, fastCfg), ExtractCentroidsFast(dirty, w, h, fastCfg));
    }

    [Fact]
    public void TestFastExtractRecoversStarsOverGradient()
    {
        const int width = 128, height = 128;
        const float sigmaPx = 1.6f;
        // Sub-pixel true positions; a strong left-to-right gradient, plus realistic noise.
        (float X, float Y, float Amp)[] stars = [(30.3f, 30.0f, 900.0f), (90.0f, 50.7f, 1300.0f), (60.5f, 100.2f, 600.0f)];
        float[] pixels = StarScenes.RenderStars(width, height, 50.0f, 400.0f, 8.0f, sigmaPx, stars);

        CentroidExtractionResult result = ExtractCentroidsFast(pixels, width, height, new FastCentroidConfig { SigmaThreshold = 5.0f, BgGrid = 32 });
        Assert.True(result.Centroids.Length == 3, $"expected 3 stars, got {result.Centroids.Length}");
        // Brightest-first ordering.
        Assert.True(result.Centroids[0].Mass!.Value >= result.Centroids[1].Mass!.Value);

        // Each true star must have a detection within ~0.6 px.
        float cx = (width - 1) / 2.0f;
        float cy = (height - 1) / 2.0f;
        foreach ((float sx, float sy, _) in stars)
        {
            float tx = sx - cx, ty = sy - cy;
            float best = float.PositiveInfinity;
            foreach (Centroid c in result.Centroids)
            {
                best = MathF.Min(best, MathF.Sqrt(((c.X - tx) * (c.X - tx)) + ((c.Y - ty) * (c.Y - ty))));
            }
            Assert.True(best < 0.6f, $"star ({sx}, {sy}) nearest detection {best:F3} px away");
        }
    }

    [Fact]
    public void TestFastExtractMergesTouchingPixelsAndCaps()
    {
        const int width = 128, height = 128;
        // Two stars 1 px apart form one connected region; a far star is its own region → 2 total.
        float[] pixels = StarScenes.RenderStars(width, height, 30.0f, 0.0f, 6.0f, 1.5f,
            [(64.0f, 64.0f, 1000.0f), (65.0f, 64.0f, 950.0f), (20.0f, 20.0f, 800.0f)]);
        CentroidExtractionResult result = ExtractCentroidsFast(pixels, width, height, new FastCentroidConfig { SigmaThreshold = 5.0f, MaxCentroids = 5 });
        Assert.True(result.Centroids.Length == 2, $"blended pair should merge to 1 + 1 separate = 2, got {result.Centroids.Length}");
    }

    [Fact]
    public void TestFastExtractRejectsBadParams()
    {
        float[] pixels = new float[64 * 64];
        Assert.Throws<PlateSolveException>(() => ExtractCentroidsFast(pixels, 64, 64, new FastCentroidConfig { SigmaThreshold = 0.0f }));
        Assert.Throws<PlateSolveException>(() => ExtractCentroidsFast(pixels, 64, 64, new FastCentroidConfig { BgGrid = 0 }));
        // Length mismatch.
        Assert.Throws<PlateSolveException>(() => ExtractCentroidsFast(pixels, 64, 63, new FastCentroidConfig()));
    }

    private static float[] ThreeStars(int width, int height)
    {
        float[] pixels = StarScenes.Flat(width, height, 10.0f);
        foreach ((float sx, float sy, float b) in new[] { (30.0f, 30.0f, 800.0f), (90.0f, 50.0f, 1200.0f), (60.0f, 100.0f, 500.0f) })
        {
            StarScenes.AddGaussian(pixels, width, height, sx, sy, b, 2.0f);
        }
        return pixels;
    }

    [Fact]
    public void TestExtractFromRawMultipleStars()
    {
        float[] pixels = ThreeStars(128, 128);
        CentroidExtractionResult result = ExtractCentroidsFromRaw(pixels, 128, 128, Default with { SigmaThreshold = 3.0f, MinPixels = 2 });
        Assert.True(result.Centroids.Length == 3, $"Expected 3 stars, got {result.Centroids.Length}");
        // Centroids should be sorted by brightness (descending).
        Assert.True(result.Centroids[0].Mass!.Value >= result.Centroids[1].Mass!.Value);
        Assert.True(result.Centroids[1].Mass!.Value >= result.Centroids[2].Mass!.Value);
    }

    [Fact]
    public void TestMaxCentroidsLimit()
    {
        float[] pixels = ThreeStars(128, 128);
        CentroidExtractionResult result = ExtractCentroidsFromRaw(pixels, 128, 128, Default with { SigmaThreshold = 3.0f, MinPixels = 2, MaxCentroids = 2 });
        Assert.Equal(2, result.Centroids.Length);
    }

    [Fact]
    public void TestQuadraticRefinement()
    {
        // A Gaussian star at a known sub-pixel offset on a uniform background.
        const int width = 64, height = 64;
        const float trueX = 32.3f, trueY = 32.7f;
        float[] pixels = StarScenes.Flat(width, height, 100.0f);
        StarScenes.AddGaussian(pixels, width, height, trueX, trueY, 2000.0f, 2.0f);
        CentroidExtractionResult result = ExtractCentroidsFromRaw(pixels, width, height, Default with { SigmaThreshold = 3.0f, MinPixels = 3 });
        Assert.True(result.Centroids.Length == 1, $"Expected 1 star, got {result.Centroids.Length}");

        // Centroid is in centred coords (origin at image centre).
        Centroid c = result.Centroids[0];
        float absX = c.X + ((width - 1) / 2.0f);
        float absY = c.Y + ((height - 1) / 2.0f);
        Assert.True(Math.Abs(absX - trueX) < 0.15f, $"X error too large: centroid={absX:F4}, true={trueX}");
        Assert.True(Math.Abs(absY - trueY) < 0.15f, $"Y error too large: centroid={absY:F4}, true={trueY}");
    }

    [Fact]
    public void TestQuadraticRefinementWithGradientBackground()
    {
        // A star on a gradient background (50 to 150 left to right) tests local background correction.
        const int width = 128, height = 128;
        const float trueX = 64.4f, trueY = 64.6f;
        float[] pixels = new float[width * height];
        for (int row = 0; row < height; row++)
        {
            for (int col = 0; col < width; col++) pixels[(row * width) + col] = 50.0f + (100.0f * ((float)col / width));
        }
        StarScenes.AddGaussian(pixels, width, height, trueX, trueY, 2000.0f, 2.0f);
        CentroidExtractionResult result = ExtractCentroidsFromRaw(pixels, width, height, Default with { SigmaThreshold = 5.0f, MinPixels = 3 });
        Assert.True(result.Centroids.Length > 0, "Should detect at least one star on gradient background");

        float cx = (width - 1) / 2.0f, cy = (height - 1) / 2.0f;
        Centroid best = result.Centroids[0];
        float bestD = float.PositiveInfinity;
        foreach (Centroid c in result.Centroids)
        {
            float d = MathF.Pow(c.X + cx - trueX, 2) + MathF.Pow(c.Y + cy - trueY, 2);
            if (d < bestD)
            {
                bestD = d;
                best = c;
            }
        }
        float absX = best.X + cx, absY = best.Y + cy;
        Assert.True(Math.Abs(absX - trueX) < 0.3f, $"X error too large on gradient bg: centroid={absX:F4}, true={trueX}");
        Assert.True(Math.Abs(absY - trueY) < 0.3f, $"Y error too large on gradient bg: centroid={absY:F4}, true={trueY}");
    }
}
