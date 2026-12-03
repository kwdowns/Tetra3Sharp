using System.Runtime.Intrinsics;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.CentroidExtraction;

/// <summary>
/// Gate: the <c>Vector128</c> per-pixel passes are bit-identical to the
/// scalar port. Each pass is compared buffer for buffer (blur output, residual rows, background
/// blends and thresholds, packed mask words), so a wrong value that flips no mask bit still fails;
/// then 200 random images (sizes that are not multiples of the vector width, NaN/±∞/−0/huge
/// pixels, every path and option family, f32 and u8 at a padded stride) go end to end through a
/// scalar and a SIMD extractor.
/// </summary>
public sealed class SimdEquivalenceTests
{
    private static readonly float[] Specials =
    [
        float.NaN, float.PositiveInfinity, float.NegativeInfinity, -0f, 0f, 1e30f, -1e30f, float.MaxValue, -float.MaxValue, 1e-40f,
    ];

    private readonly ITestOutputHelper _out;

    public SimdEquivalenceTests(ITestOutputHelper output) => _out = output;

    private static void RequireSimd() =>
        Assert.SkipUnless(Vector128.IsHardwareAccelerated, "Vector128 is not hardware-accelerated here");

    /// <summary>Sky + noise + a few Gaussian stars; with <paramref name="specialRate"/> &gt; 0 some pixels are replaced by specials.</summary>
    private static float[] RandomImage(Rng rng, int w, int h, int stars, float specialRate)
    {
        float bg = 20f + (200f * rng.Unit());
        float noise = 1f + (10f * rng.Unit());
        float grad = 40f * (rng.Unit() - 0.5f);
        var px = new float[w * h];
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
            {
                px[(r * w) + c] = bg + (grad * c / Math.Max(w, 1)) + (noise * rng.Gauss());
            }
        }
        for (int s = 0; s < stars; s++)
        {
            StarScenes.AddGaussian(px, w, h, rng.Unit() * (w - 1), rng.Unit() * (h - 1), 50f + (3000f * rng.Unit() * rng.Unit()), 0.8f + (2f * rng.Unit()));
        }
        if (specialRate > 0f)
        {
            for (int i = 0; i < px.Length; i++)
            {
                if (rng.Unit() < specialRate) px[i] = Specials[(int)(rng.NextU64() % (ulong)Specials.Length)];
            }
        }
        return px;
    }

    private static void AssertBits(ReadOnlySpan<float> want, ReadOnlySpan<float> got, string what)
    {
        Assert.Equal(want.Length, got.Length);
        for (int i = 0; i < want.Length; i++)
        {
            int a = Bits(want[i]);
            int b = Bits(got[i]);
            if (a != b) Assert.Fail($"{what}: element {i} scalar {want[i]:R} (0x{a:X8}) vs SIMD {got[i]:R} (0x{b:X8})");
        }
    }

    public static TheoryData<int, int, float> BlurCases()
    {
        var d = new TheoryData<int, int, float>();
        (int W, int H)[] sizes = [(1, 1), (2, 2), (3, 40), (5, 5), (7, 2), (13, 3), (63, 9), (65, 17), (130, 1), (999, 13)];
        float[] sigmas = [0.6f, 1.0f, 1.5f, 2.0f, 3.0f, 7.5f];
        foreach ((int w, int h) in sizes)
        {
            foreach (float s in sigmas) d.Add(w, h, s);
        }
        return d;
    }

    [Theory]
    [MemberData(nameof(BlurCases))]
    public void Blur_SimdMatchesScalar(int w, int h, float sigma)
    {
        RequireSimd();
        var rng = new Rng(0xB1C0_0000UL + (ulong)(w * 1000) + (ulong)h + (ulong)(sigma * 10));
        var scalar = new GaussianBlur();
        var simd = new GaussianBlur(simd: true);
        Assert.False(scalar.Simd);
        Assert.True(simd.Simd);
        foreach (float rate in new[] { 0f, 0.02f })
        {
            float[] src = RandomImage(rng, w, h, stars: 3, rate);
            var a = new float[w * h];
            var b = new float[w * h];
            b.AsSpan().Fill(float.NaN); // stale contents must not matter
            scalar.Blur(src, w, h, sigma, a);
            simd.Blur(src, w, h, sigma, b);
            AssertBits(a, b, $"blur {w}x{h} sigma {sigma} specials {rate}");
        }
    }

    [Fact]
    public void PackRows_SimdMatchesScalar()
    {
        RequireSimd();
        var rng = new Rng(0x9AC4_0001UL);
        int[] lengths = [1, 2, 3, 4, 5, 7, 8, 63, 64, 65, 127, 128, 129, 200, 999];
        foreach (int n in lengths)
        {
            for (int trial = 0; trial < 20; trial++)
            {
                var row = new float[n];
                var thr = new float[n];
                for (int i = 0; i < n; i++)
                {
                    row[i] = rng.Unit() < 0.1f ? Specials[(int)(rng.NextU64() % (ulong)Specials.Length)] : 100f * rng.Unit();
                    thr[i] = rng.Unit() < 0.05f ? Specials[(int)(rng.NextU64() % (ulong)Specials.Length)] : 100f * rng.Unit();
                    if (rng.Unit() < 0.05f) row[i] = thr[i]; // equality is not lit
                }
                int words = (n + 63) / 64;
                var a = new ulong[words];
                var b = new ulong[words];
                b.AsSpan().Fill(ulong.MaxValue);
                Runs.PackLitRow(row, thr, a);
                Runs.PackLitRowSimd(row, thr, b);
                Assert.Equal(a, b);
                float single = trial % 5 == 0 ? Specials[trial % Specials.Length] : 50f * rng.Unit();
                b.AsSpan().Fill(ulong.MaxValue);
                Runs.PackAboveRow(row, single, a);
                Runs.PackAboveRowSimd(row, single, b);
                Assert.Equal(a, b);
            }
        }
    }

    [Fact]
    public void ResidualRows_SimdMatchScalar()
    {
        RequireSimd();
        var rng = new Rng(0x2E51_D0A1UL);
        int[] lengths = [1, 3, 4, 5, 9, 64, 65, 257, 999];
        foreach (int n in lengths)
        {
            for (int trial = 0; trial < 40; trial++)
            {
                var src = new float[n];
                var bg = new float[n];
                for (int i = 0; i < n; i++)
                {
                    src[i] = rng.Unit() < 0.1f ? Specials[(int)(rng.NextU64() % (ulong)Specials.Length)] : 100f * rng.Unit();
                    bg[i] = rng.Unit() < 0.05f ? Specials[(int)(rng.NextU64() % (ulong)Specials.Length)] : 100f * rng.Unit();
                    if (rng.Unit() < 0.1f) bg[i] = src[i]; // exact zeros
                }
                foreach (bool clamp in new[] { false, true })
                {
                    // The step-7 loops of RunCcl, verbatim.
                    float[] want = (float[])bg.Clone();
                    for (int c = 0; c < n; c++)
                    {
                        float p = src[c];
                        want[c] = clamp
                            ? (float.IsFinite(p) ? RustMath.Max(p - want[c], 0.0f) : 0.0f)
                            : (float.IsFinite(p) ? p - want[c] : 0.0f);
                    }
                    float[] got = (float[])bg.Clone();
                    CentroidExtractor.ResidualRowSimd(src, got, clamp);
                    AssertBits(want, got, $"residual n={n} clamp={clamp}");
                }
            }
        }
    }

    [Fact]
    public void BackgroundBlends_SimdMatchScalar()
    {
        RequireSimd();
        var rng = new Rng(0xB6B1_E4D5UL);
        (int W, int H)[] sizes = [(2, 2), (5, 3), (63, 41), (65, 66), (130, 70), (999, 37)];
        int[] blocks = [1, 2, 3, 7, 48, 64, 2000];
        foreach ((int w, int h) in sizes)
        {
            foreach (int block in blocks)
            {
                float[] px = RandomImage(rng, w, h, stars: 4, specialRate: 0.01f);
                var scalar = new BackgroundGrid();
                var simd = new BackgroundGrid { Simd = true };
                int stride = Math.Max(block / 8, 1);
                float s0 = scalar.Build(px, w, h, block, stride);
                float s1 = simd.Build(px, w, h, block, stride);
                Assert.Equal(BitConverter.SingleToInt32Bits(s0), BitConverter.SingleToInt32Bits(s1));
                int nx = scalar.Nx;
                var rbA = new float[nx];
                var rbB = new float[nx];
                var outA = new float[w];
                var outB = new float[w];
                float kSigma = 5f * s0;
                for (int y = 0; y < h; y++)
                {
                    scalar.BlendRow(scalar.RowParams(y), rbA);
                    simd.BlendRow(simd.RowParams(y), rbB);
                    AssertBits(rbA, rbB, $"blend row {w}x{h} block {block} y {y}");
                    scalar.BlendColumns(rbA, outA);
                    simd.BlendColumns(rbB, outB);
                    AssertBits(outA, outB, $"blend columns {w}x{h} block {block} y {y}");
                    // The column blend must also equal the per-pixel ValueAt (the moments' background).
                    GridRowParams rp = scalar.RowParams(y);
                    for (int c = 0; c < w; c++) Assert.Equal(BitConverter.SingleToInt32Bits(scalar.ValueAt(c, rp)), BitConverter.SingleToInt32Bits(outB[c]));
                    scalar.ThresholdRow(rbA, kSigma, outA);
                    simd.ThresholdRow(rbB, kSigma, outB);
                    AssertBits(outA, outB, $"threshold row {w}x{h} block {block} y {y}");
                }
            }
        }
    }

    private static readonly CentroidExtractionConfig[] CclConfigs =
    [
        new(),
        new() { MatchedFilterSigma = null },
        new() { LocalBgBlockSize = null },
        new() { LocalBgBlockSize = null, MatchedFilterSigma = null },
        new() { LocalBgBlockSize = 3, MatchedFilterSigma = 0.6f },
        new() { LocalBgBlockSize = 48, MatchedFilterSigma = 3.0f, MinPixels = 1 },
        new() { LocalBgBlockSize = 1, MatchedFilterSigma = 1.0f },
        new() { MatchedFilterSigma = 2.0f, Deblend = DeblendMode.Reject, SaturationLevel = 250f, BorderMargin = 2 },
        new() { SigmaThreshold = 2.5f, MaxElongation = null, MaxSharpness = null, MaxCentroids = 7 },
    ];

    private static readonly FastCentroidConfig[] FastConfigs =
    [
        new(),
        new() { BgGrid = 3 },
        new() { BgGrid = 1, SigmaThreshold = 8f },
        new() { BgGrid = 48, MinPixels = 1, MaxElongation = 3f, SaturationLevel = 250f },
        new() { BgGrid = 200, SigmaThreshold = 3f, MaxSharpness = null, BorderMargin = 1, MaxCentroids = 5 },
    ];

    [Fact]
    public void RandomImages_SimdExtractorMatchesScalar()
    {
        RequireSimd();
        const int Images = 200;
        var rng = new Rng(0x5133_D200UL);
        int[] oddWidths = [2, 3, 5, 63, 65, 999];
        var scalar = CentroidExtractor.Scalar(1000, 260);
        var simd = new CentroidExtractor(1000, 260);
        Assert.False(scalar.UseSimd);
        Assert.True(simd.UseSimd);

        int compared = 0, centroids = 0, withSpecials = 0;
        var failures = new List<string>();
        for (int i = 0; i < Images; i++)
        {
            int w = i % 4 == 0 ? oddWidths[(i / 4) % oddWidths.Length] : 2 + (int)(rng.NextU64() % 300);
            int h = 2 + (int)(rng.NextU64() % (w > 500 ? 60UL : 258UL));
            float rate = i % 3 == 0 ? 0.003f : 0f;
            if (rate > 0f) withSpecials++;
            float[] px = RandomImage(rng, w, h, stars: 1 + (int)(rng.NextU64() % 40), rate);

            // u8 copy at a padded stride (specials saturate on the cast, as in a real frame).
            int stride = w + 1 + (i % 7);
            var luma = new byte[(stride * h) + 5];
            for (int r = 0; r < h; r++)
            {
                for (int c = 0; c < w; c++) luma[(r * stride) + c] = (byte)Math.Clamp(float.IsNaN(px[(r * w) + c]) ? 0f : px[(r * w) + c], 0f, 255f);
            }

            CentroidExtractionConfig ccl = CclConfigs[i % CclConfigs.Length];
            FastCentroidConfig fast = FastConfigs[i % FastConfigs.Length];
            Check($"{i} {w}x{h} ccl[{i % CclConfigs.Length}] f32", scalar.ExtractFromRaw(px, w, h, ccl), simd.ExtractFromRaw(px, w, h, ccl));
            Check($"{i} {w}x{h} ccl[{i % CclConfigs.Length}] u8", scalar.Extract(luma, w, h, stride, ccl), simd.Extract(luma, w, h, stride, ccl));
            Check($"{i} {w}x{h} fast[{i % FastConfigs.Length}] f32", scalar.ExtractFast(px, w, h, fast), simd.ExtractFast(px, w, h, fast));
            Check($"{i} {w}x{h} fast[{i % FastConfigs.Length}] u8", scalar.ExtractFast(luma, w, h, stride, fast), simd.ExtractFast(luma, w, h, stride, fast));
        }

        void Check(string what, CentroidExtractionResult a, CentroidExtractionResult b)
        {
            compared++;
            centroids += a.Centroids.Length;
            if (!Same(a, b)) failures.Add(what);
        }

        _out.WriteLine($"{Images} images ({withSpecials} with NaN/inf/-0/huge pixels), {compared} extractions, {centroids} scalar centroids, {failures.Count} mismatches");
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(30)));
        Assert.True(centroids > 2000, $"only {centroids} centroids: the comparison is too weak");
    }

    /// <summary>
    /// Bit equality of everything an extraction reports. Floats are compared by their bits, except that
    /// any NaN equals any NaN (see <see cref="Bits"/>); <see cref="Centroid"/> and <see cref="Mat2f"/>
    /// equality would call NaN unequal to itself.
    /// </summary>
    private static bool Same(CentroidExtractionResult a, CentroidExtractionResult b)
    {
        if (a.Centroids.Length != b.Centroids.Length || a.NumBlobsRaw != b.NumBlobsRaw || a.ImageWidth != b.ImageWidth || a.ImageHeight != b.ImageHeight) return false;
        if (Bits(a.BackgroundMean) != Bits(b.BackgroundMean) || Bits(a.BackgroundSigma) != Bits(b.BackgroundSigma) || Bits(a.Threshold) != Bits(b.Threshold)) return false;
        for (int i = 0; i < a.Centroids.Length; i++)
        {
            Centroid x = a.Centroids[i], y = b.Centroids[i];
            if (Bits(x.X) != Bits(y.X) || Bits(x.Y) != Bits(y.Y)) return false;
            if (x.Mass.HasValue != y.Mass.HasValue || Bits(x.Mass ?? 0f) != Bits(y.Mass ?? 0f)) return false;
            if (x.Cov.HasValue != y.Cov.HasValue) return false;
            if (x.Cov is Mat2f p && y.Cov is Mat2f q && !(Bits(p.M00) == Bits(q.M00) && Bits(p.M01) == Bits(q.M01) && Bits(p.M10) == Bits(q.M10) && Bits(p.M11) == Bits(q.M11))) return false;
        }
        return true;
    }

    /// <summary>
    /// The float's bits, with every NaN mapped to one value. Which NaN an operation returns (sign and
    /// payload) depends on the CPU: some arm64 runners give the scalar path the input's negative NaN and
    /// the vector path the default positive NaN.
    /// </summary>
    private static int Bits(float v) => float.IsNaN(v) ? 0x7FC00000 : BitConverter.SingleToInt32Bits(v);
}
