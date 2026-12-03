// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.CentroidExtraction;
using Xunit;

namespace Tetra3Sharp.Tests.CentroidExtraction;

/// <summary>
/// The grey conversion of the image entries (Rust <c>to_grayscale_f32_into</c> tests, plus
/// hand-derived values for the <c>image</c> crate's u8 luma rule and the f32 formula).
/// </summary>
public sealed class ImageConversionTests
{
    /// <summary><c>test_to_grayscale_f32_luma8_direct_arms_match_to_luma8</c>: LumaA8 drops alpha.</summary>
    [Fact]
    public void LumaAlpha8_DropsAlpha_MatchesLuma8()
    {
        const int w = 37, h = 11;
        byte[] raw = new byte[w * h];
        for (int i = 0; i < raw.Length; i++) raw[i] = (byte)(i * 7919 % 256);
        byte[] rawA = new byte[w * h * 2];
        for (int i = 0; i < raw.Length; i++)
        {
            rawA[2 * i] = raw[i];
            rawA[(2 * i) + 1] = (byte)(i % 251);
        }
        float[] luma = new float[w * h];
        for (int i = 0; i < raw.Length; i++) luma[i] = raw[i];
        float[] lumaA = new float[w * h];
        CentroidExtractor.ToGrey(rawA, ColorLayout.LumaAlpha, lumaA);
        Assert.Equal(luma, lumaA);

        // And the whole pipeline agrees with the u8 luma entry.
        var cfg = new CentroidExtractionConfig { LocalBgBlockSize = 8 };
        ExtractionResult a = CentroidExtractor.ExtractCentroids(raw, w, h, cfg);
        ExtractionResult b = CentroidExtractor.ExtractCentroids(rawA, w, h, ColorLayout.LumaAlpha, cfg);
        Assert.True(CentroidOracleTests.BitIdentical(a, b));
    }

    /// <summary>
    /// Hand-derived from image 0.25.10: channels·(1/255), weights ≈ (0.2126478, 0.7151792, 0.0721730),
    /// then ×255 rounded half away from zero.
    /// </summary>
    [Theory]
    [InlineData(0, 0, 0, 0f)]
    [InlineData(255, 255, 255, 255f)]
    [InlineData(1, 1, 1, 1f)]
    [InlineData(0, 1, 0, 1f)]          // 0.715 rounds up (the old integer rule truncated to 0)
    [InlineData(0, 2, 0, 1f)]          // 1.430
    [InlineData(1, 0, 0, 0f)]          // 0.213
    [InlineData(0, 0, 7, 1f)]          // 0.505
    [InlineData(255, 0, 0, 54f)]       // 54.225
    [InlineData(0, 0, 255, 18f)]       // 18.404
    [InlineData(0, 255, 0, 182f)]      // 182.371
    [InlineData(100, 150, 200, 143f)]  // 21.265 + 107.277 + 14.435 = 142.976 (old rule: 142)
    public void Rgb8_Image0_25_10Luma(byte r, byte g, byte b, float expected)
    {
        float[] got = new float[2];
        CentroidExtractor.ToGrey([r, g, b, r, g, b], ColorLayout.Rgb, got);
        Assert.Equal(expected, got[0]);
        CentroidExtractor.ToGrey([r, g, b, 7, r, g, b, 200], ColorLayout.Rgba, got);
        Assert.Equal(expected, got[1]);
        Assert.Equal((byte)expected, ImageLuma8.Luma(r, g, b, fused: false));
        Assert.Equal((byte)expected, ImageLuma8.Luma(r, g, b, fused: true));
    }

    [Fact]
    public void Rgb8_MoxcmsCoefficients()
    {
        // The Y row of the BT.709 / D65 RGB-to-XYZ matrix; image's own test bounds them by 1e-4.
        Assert.Equal(0x3E59C05Bu, BitConverter.SingleToUInt32Bits(ImageLuma8.Kr));
        Assert.Equal(0x3F3715FCu, BitConverter.SingleToUInt32Bits(ImageLuma8.Kg));
        Assert.Equal(0x3D93CF75u, BitConverter.SingleToUInt32Bits(ImageLuma8.Kb));
        Assert.True(Math.Abs(ImageLuma8.Kr - 0.2126) < 1e-4 && Math.Abs(ImageLuma8.Kg - 0.7152) < 1e-4 && Math.Abs(ImageLuma8.Kb - 0.0722) < 1e-4);
        Assert.Equal(BitConverter.SingleToUInt32Bits(1f / 255f), BitConverter.SingleToUInt32Bits(ImageLuma8.Reciprocal255));
    }

    [Fact]
    public void Rgb8_ClampFromF32_RoundsHalfAwayAndSaturates()
    {
        Assert.Equal(1, ImageLuma8.ClampFromF32(0.5f / 255f + 1e-9f));
        Assert.Equal(3, ImageLuma8.ClampFromF32(2.5f / 255f));
        Assert.Equal(0, ImageLuma8.ClampFromF32(-1f));
        Assert.Equal(0, ImageLuma8.ClampFromF32(float.NaN));
        Assert.Equal(255, ImageLuma8.ClampFromF32(2f));
    }

    [Fact]
    public void Rgb8_FusedAndSeparateForms_DifferByAtMostOneLevel()
    {
        // Rust fuses the multiply-accumulate on aarch64 only; over every colour the two forms stay
        // within one grey level of each other.
        int differ = 0;
        for (int r = 0; r < 256; r += 3)
        {
            for (int g = 0; g < 256; g++)
            {
                for (int b = 0; b < 256; b++)
                {
                    int a = ImageLuma8.Luma((byte)r, (byte)g, (byte)b, fused: false);
                    int f = ImageLuma8.Luma((byte)r, (byte)g, (byte)b, fused: true);
                    Assert.True(Math.Abs(a - f) <= 1);
                    if (a != f) differ++;
                }
            }
        }
        Assert.Equal(System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64, ImageLuma8.Fused);
        Assert.True(differ < 1000, $"{differ} colours differ");
    }

    [Fact]
    public void Rgb16AndF32_UseRoundedProductsLeftToRight()
    {
        ushort[] px = [65535, 1, 40000, 9, 12345, 54321, 7, 3];
        float[] got16 = new float[2];
        CentroidExtractor.ToGrey(px, ColorLayout.Rgba, got16);
        for (int i = 0; i < 2; i++)
        {
            float r = px[4 * i], g = px[(4 * i) + 1], b = px[(4 * i) + 2];
            float p0 = 0.2126f * r;
            float p1 = 0.7152f * g;
            float p2 = 0.0722f * b;
            float want = (p0 + p1) + p2;
            Assert.Equal(BitConverter.SingleToUInt32Bits(want), BitConverter.SingleToUInt32Bits(got16[i]));
        }
        float[] f = [0.1f, 1e30f, -3.5f, 1e-30f, 2f, 3f];
        float[] gotF = new float[2];
        CentroidExtractor.ToGrey(f, ColorLayout.Rgb, gotF);
        Assert.Equal(BitConverter.SingleToUInt32Bits((0.2126f * 0.1f) + (0.7152f * 1e30f) + (0.0722f * -3.5f)), BitConverter.SingleToUInt32Bits(gotF[0]));
        Assert.Equal(BitConverter.SingleToUInt32Bits((0.2126f * 1e-30f) + (0.7152f * 2f) + (0.0722f * 3f)), BitConverter.SingleToUInt32Bits(gotF[1]));
    }

    [Fact]
    public void F64_RoundsToNearestF32()
    {
        // 1 + 2^-24 is a tie: rounds to even (1.0); 1 + 3·2^-25 rounds up.
        Assert.Equal(1.0f, (float)(1.0 + Math.Pow(2, -24)));
        Assert.Equal(BitConverter.SingleToUInt32Bits(1.0f) + 1, BitConverter.SingleToUInt32Bits((float)(1.0 + (3 * Math.Pow(2, -25)))));

        // The f64 entry equals the f32 entry on the cast image.
        const int w = 96, h = 80;
        float[] scene = Scene(w, h, 3);
        double[] img = new double[w * h];
        float[] cast = new float[w * h];
        for (int i = 0; i < img.Length; i++)
        {
            img[i] = scene[i] + ((i % 5) * Math.Pow(2, -30));
            cast[i] = (float)img[i];
        }
        var cfg = new CentroidExtractionConfig();
        ExtractionResult a = CentroidExtractor.ExtractCentroids(img, w, h, cfg);
        ExtractionResult b = CentroidExtractor.ExtractCentroids(cast, w, h, cfg);
        Assert.True(a.Centroids.Length >= 3);
        Assert.True(CentroidOracleTests.BitIdentical(a, b));
    }

    /// <summary>The <c>ImageLuma16</c> half of <c>test_extractor_reuse_is_bit_identical</c>.</summary>
    [Fact]
    public void Luma16_ReusedExtractor_IsBitIdenticalAcrossSizes()
    {
        var cfg = new CentroidExtractionConfig();
        var extractor = new CentroidExtractor(160, 120);
        foreach ((int w, int h) in new[] { (160, 120), (96, 80), (160, 120) })
        {
            float[] pixels = Scene(w, h, 7);
            ushort[] img = new ushort[w * h];
            for (int i = 0; i < img.Length; i++) img[i] = (ushort)pixels[i];
            ExtractionResult fresh = CentroidExtractor.ExtractCentroids(img, w, h, cfg);
            Assert.True(fresh.Centroids.Length >= 3, $"{w}x{h}: {fresh.Centroids.Length} stars");
            ExtractionResult reused = extractor.Extract(img, w, h, w, cfg);
            Assert.True(CentroidOracleTests.BitIdentical(fresh, reused));
        }
    }

    [Fact]
    public void WarmExtractor_EveryImageType_AllocatesNothing()
    {
        const int w = 128, h = 96, stride = w + 3;
        float[] scene = Scene(w, h, 11);
        ushort[] u16 = new ushort[stride * h];
        short[] i16 = new short[stride * h];
        float[] f32 = new float[stride * h];
        double[] f64 = new double[stride * h];
        byte[] rgba8 = new byte[(w * 4) * h];
        ushort[] rgb16 = new ushort[(w * 3) * h];
        float[] la32 = new float[(w * 2) * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float v = scene[(y * w) + x];
                int j = (y * stride) + x;
                u16[j] = (ushort)(v * 40);
                i16[j] = (short)(v - 300);
                f32[j] = v;
                f64[j] = v;
                int p = (y * w) + x;
                rgba8[4 * p] = rgba8[(4 * p) + 1] = rgba8[(4 * p) + 2] = (byte)Math.Min(v, 255f);
                rgb16[3 * p] = rgb16[(3 * p) + 1] = rgb16[(3 * p) + 2] = (ushort)(v * 40);
                la32[2 * p] = v;
            }
        }
        var ex = new CentroidExtractor(w, h);
        var output = new Centroid[32];
        var ccl = new CentroidExtractionConfig();
        var fast = new FastCentroidConfig();
        int bad = 0;
        void Frame()
        {
            if (ex.Extract(u16, w, h, stride, ccl, output, out _) != CentroidExtractionStatus.Ok) bad++;
            if (ex.Extract(i16, w, h, stride, ccl, output, out _) != CentroidExtractionStatus.Ok) bad++;
            if (ex.Extract(f32, w, h, stride, ccl, output, out _) != CentroidExtractionStatus.Ok) bad++;
            if (ex.Extract(f64, w, h, stride, ccl, output, out _) != CentroidExtractionStatus.Ok) bad++;
            if (ex.Extract(rgba8, w, h, w * 4, ColorLayout.Rgba, ccl, output, out _) != CentroidExtractionStatus.Ok) bad++;
            if (ex.Extract(rgb16, w, h, w * 3, ColorLayout.Rgb, ccl, output, out _) != CentroidExtractionStatus.Ok) bad++;
            if (ex.Extract(la32, w, h, w * 2, ColorLayout.LumaAlpha, ccl, output, out _) != CentroidExtractionStatus.Ok) bad++;
            if (ex.ExtractFast(u16, w, h, stride, fast, output, out _) != CentroidExtractionStatus.Ok) bad++;
            if (ex.ExtractFast(f64, w, h, stride, fast, output, out _) != CentroidExtractionStatus.Ok) bad++;
            if (ex.ExtractFast(rgba8, w, h, w * 4, ColorLayout.Rgba, fast, output, out _) != CentroidExtractionStatus.Ok) bad++;
        }
        Frame();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Frame();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, bad);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void BadGeometry_IsInvalidInput()
    {
        var ex = new CentroidExtractor(16, 16);
        var cfg = new CentroidExtractionConfig();
        ushort[] px = new ushort[16 * 16 * 3];
        Assert.Equal(CentroidExtractionStatus.InvalidInput, ex.Extract(px, 16, 16, 47, ColorLayout.Rgb, cfg, [], out _));
        Assert.Contains("stride 47", ex.LastError, StringComparison.Ordinal);
        Assert.Equal(CentroidExtractionStatus.InvalidInput, ex.Extract(px.AsSpan(1), 16, 16, 48, ColorLayout.Rgb, cfg, [], out _));
        Assert.Contains("shorter", ex.LastError, StringComparison.Ordinal);
        Assert.Equal(CentroidExtractionStatus.InvalidInput, ex.Extract(px, 16, 16, 48, (ColorLayout)3 + 7, cfg, [], out _));
        Assert.Equal(CentroidExtractionStatus.InvalidInput, ex.Extract(new short[17 * 17], 17, 17, 17, cfg, [], out _));
        Assert.Equal(CentroidExtractionStatus.InvalidInput, ex.ExtractFast(new double[4], -1, 4, 1, new FastCentroidConfig(), [], out _));
        Assert.Throws<Tetra3Exception>(() => CentroidExtractor.ExtractCentroids(new float[10], 4, 4, ColorLayout.Rgb, cfg));
    }

    /// <summary>The Rust test's <c>scene</c>: 50 + xorshift noise % 7 plus twelve Gaussian stars.</summary>
    private static float[] Scene(int w, int h, uint seed)
    {
        float[] pixels = new float[w * h];
        Array.Fill(pixels, 50.0f);
        uint state = unchecked((seed * 2_654_435_761u) + 1);
        uint Next()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state;
        }
        for (int i = 0; i < pixels.Length; i++) pixels[i] += Next() % 7;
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
}
