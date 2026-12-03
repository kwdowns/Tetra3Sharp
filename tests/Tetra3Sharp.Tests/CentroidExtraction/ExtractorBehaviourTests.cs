using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.CentroidExtraction;

/// <summary>
/// Behaviour of the C# extractor beyond the Rust tests: the numeris blur order against a
/// whole-image two-pass reference, the caller-span and capacity contracts, and zero allocation
/// per frame after warm-up.
/// </summary>
public sealed class ExtractorBehaviourTests
{
    /// <summary>
    /// The numeris two-pass order with a materialised intermediate: pass 1 along x with clamped
    /// taps in kernel order; pass 2 along y with in-bounds taps first, then 0..k_lo, then k_hi..klen.
    /// </summary>
    private static float[] ReferenceBlur(float[] src, int w, int h, float[] kernel)
    {
        int klen = kernel.Length, half = klen / 2;
        var tmp = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float sum = 0f;
                for (int k = 0; k < klen; k++) sum += kernel[k] * src[(y * w) + Math.Clamp(x + k - half, 0, w - 1)];
                tmp[(y * w) + x] = sum;
            }
        }
        var dst = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            int kLo = Math.Min(Math.Max(half - y, 0), klen);
            int kHi = Math.Min(h + half - y, klen);
            for (int x = 0; x < w; x++)
            {
                float sum = 0f;
                for (int k = kLo; k < kHi; k++) sum += kernel[k] * tmp[((y + k - half) * w) + x];
                for (int k = 0; k < kLo; k++) sum += kernel[k] * tmp[x];
                for (int k = kHi; k < klen; k++) sum += kernel[k] * tmp[((h - 1) * w) + x];
                dst[(y * w) + x] = sum;
            }
        }
        return dst;
    }

    [Theory]
    [InlineData(37, 23, 1.5f)]
    [InlineData(4, 3, 1.5f)]
    [InlineData(130, 12, 2.0f)]
    [InlineData(2, 64, 0.6f)]
    public void Blur_MatchesTwoPassReference(int w, int h, float sigma)
    {
        ulong s = 0x9e37_79b9_7f4a_7c15UL;
        var src = new float[w * h];
        for (int i = 0; i < src.Length; i++)
        {
            s ^= s << 13;
            s ^= s >> 7;
            s ^= s << 17;
            src[i] = ((s % 2000) * 0.37f) - 100f;
        }
        Assert.True(GaussianBlur.TryGaussianKernel(sigma, out float[] kernel));
        float[] want = ReferenceBlur(src, w, h, kernel);
        var got = new float[w * h];
        var blur = new GaussianBlur();
        blur.Blur(src, w, h, sigma, got);
        for (int i = 0; i < got.Length; i++) Assert.Equal(BitConverter.SingleToInt32Bits(want[i]), BitConverter.SingleToInt32Bits(got[i]));
    }

    [Fact]
    public void Kernel_Sigma15_HasElevenSymmetricNormalisedTaps()
    {
        Assert.True(GaussianBlur.TryGaussianKernel(1.5f, out float[] k));
        Assert.Equal(11, k.Length);
        double sum = 0;
        for (int i = 0; i < k.Length; i++)
        {
            Assert.Equal(k[i], k[k.Length - 1 - i]);
            sum += k[i];
        }
        Assert.InRange(sum, 1 - 1e-6, 1 + 1e-6);
        Assert.False(GaussianBlur.TryGaussianKernel(0f, out _));
        Assert.False(GaussianBlur.TryGaussianKernel(float.NaN, out _));
    }

    private static float[] Scene() => StarScenes.RenderStars(256, 200, 100f, 20f, 8f, 1.5f,
        [(40.3f, 50.2f, 900f), (200.7f, 60.1f, 1500f), (120.5f, 150.5f, 700f), (60f, 170f, 400f), (230f, 180f, 1100f)]);

    [Fact]
    public void ShortOutputSpan_GetsTheBrightest_AndStatsCountTheRest()
    {
        float[] px = Scene();
        var ex = new CentroidExtractor(256, 200);
        CentroidExtractionResult all = ex.ExtractFromRaw(px, 256, 200, new CentroidExtractionConfig());
        Assert.Equal(5, all.Centroids.Length);
        var two = new Centroid[2];
        Assert.Equal(CentroidExtractionStatus.Ok, ex.ExtractFromRaw(px, 256, 200, new CentroidExtractionConfig(), two, out CentroidExtractionStats st));
        Assert.Equal(5, st.Count);
        Assert.Equal(all.Centroids[0], two[0]);
        Assert.Equal(all.Centroids[1], two[1]);
    }

    [Fact]
    public void FrameLargerThanBuffers_IsInvalidInput()
    {
        var ex = new CentroidExtractor(128, 128);
        float[] px = new float[200 * 100];
        Assert.Equal(CentroidExtractionStatus.InvalidInput, ex.ExtractFromRaw(px, 200, 100, new CentroidExtractionConfig(), [], out _));
        Assert.Contains("exceeds", ex.LastError, StringComparison.Ordinal);
        Assert.Equal(CentroidExtractionStatus.InvalidInput, ex.ExtractFast(px, 200, 100, new FastCentroidConfig(), [], out _));
        byte[] luma = new byte[100];
        Assert.Equal(CentroidExtractionStatus.InvalidInput, ex.Extract(luma, 10, 10, 9, new CentroidExtractionConfig(), [], out _));
        Assert.Equal(CentroidExtractionStatus.InvalidInput, ex.Extract(luma, 10, 11, 10, new CentroidExtractionConfig(), [], out _));

        // A well-formed u8 frame larger than the buffers: rejected on the capacity check.
        byte[] big = new byte[200 * 100];
        Assert.Equal(CentroidExtractionStatus.InvalidInput, ex.Extract(big, 200, 100, 200, new CentroidExtractionConfig(), [], out _));
        Assert.Contains("exceeds", ex.LastError, StringComparison.Ordinal);
        Assert.Equal(CentroidExtractionStatus.InvalidInput, ex.ExtractFast(big, 200, 100, 200, new FastCentroidConfig(), [], out _));
        Assert.Contains("exceeds", ex.LastError, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WarmExtractor_DenserNewFrame_AllocatesNothing(bool simd)
    {
        // Warm on a sparse frame, then measure a different, much denser one (more stars, blobs,
        // runs and centroids than the warm-up): construction-time sizing must cover it.
        float[] sparse = Scene();
        var stars = new List<(float X, float Y, float Flux)>();
        for (int i = 0; i < 120; i++) stars.Add((8f + ((i * 37) % 240), 8f + ((i * 53) % 184), 300f + (i % 7 * 150f)));
        float[] dense = StarScenes.RenderStars(256, 200, 100f, 20f, 8f, 1.5f, [.. stars]);
        var ex = new CentroidExtractor(256, 200, simd);
        Assert.Equal(simd && System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated, ex.UseSimd);
        var output = new Centroid[64];
        var ccl = new CentroidExtractionConfig();
        var cclS2 = new CentroidExtractionConfig { MatchedFilterSigma = 2.0f };
        var fast = new FastCentroidConfig();

        int bad = 0;
        void Run(float[] px)
        {
            if (ex.ExtractFromRaw(px, 256, 200, ccl, output, out _) != CentroidExtractionStatus.Ok) bad++;
            if (ex.ExtractFromRaw(px, 256, 200, cclS2, output, out _) != CentroidExtractionStatus.Ok) bad++;
            if (ex.ExtractFast(px, 256, 200, fast, output, out _) != CentroidExtractionStatus.Ok) bad++;
        }

        Run(sparse); // warm-up (config-dependent background grids), on the sparse frame only
        long before = GC.GetAllocatedBytesForCurrentThread();
        Run(dense);
        Run(sparse); // alternating sigma 1.5 / 2.0 must not reallocate the kernel either
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, bad);
        Assert.Equal(0, allocated);
        Assert.True(ex.ExtractFromRaw(dense, 256, 200, ccl).Centroids.Length > 40);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WarmExtractor_AllocatesNothingPerFrame(bool simd)
    {
        float[] px = Scene();
        byte[] luma = new byte[px.Length];
        for (int i = 0; i < px.Length; i++) luma[i] = (byte)Math.Clamp(px[i], 0f, 255f);
        var ex = new CentroidExtractor(256, 200, simd);
        Assert.Equal(simd && System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated, ex.UseSimd);
        var output = new Centroid[64];
        CentroidExtractionConfig[] ccl =
        [
            new(),
            new() { MatchedFilterSigma = null },
            new() { LocalBgBlockSize = null },
            new() { Deblend = DeblendMode.Reject, SaturationLevel = 250f, BorderMargin = 3 },
        ];
        var fast = new FastCentroidConfig();

        // Plain checks inside the measured region (Assert.Equal itself may allocate).
        int bad = 0;
        void Frame()
        {
            foreach (CentroidExtractionConfig cfg in ccl)
            {
                if (ex.ExtractFromRaw(px, 256, 200, cfg, output, out _) != CentroidExtractionStatus.Ok) bad++;
                if (ex.Extract(luma, 256, 200, 256, cfg, output, out _) != CentroidExtractionStatus.Ok) bad++;
            }
            if (ex.ExtractFast(px, 256, 200, fast, output, out _) != CentroidExtractionStatus.Ok) bad++;
            if (ex.ExtractFast(luma, 256, 200, 256, fast, output, out _) != CentroidExtractionStatus.Ok) bad++;
        }

        Frame(); // warm-up sizes the grow-only buffers
        long before = GC.GetAllocatedBytesForCurrentThread();
        Frame();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, bad);
        Assert.Equal(0, allocated);
    }
}
