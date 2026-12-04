using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.CentroidExtraction;

/// <summary>
/// Gate: <see cref="CentroidExtractor.MaxDegreeOfParallelism"/> changes nothing in the output. Random
/// frames (odd and tiny sizes, NaN/±∞ pixels, dense star fields) run through every path and option
/// family on a sequential extractor and on parallel ones (2, 3, more workers than processors, int.MaxValue,
/// −1), SIMD and scalar, each reused across every frame, and must be bit-identical. The parallel
/// stages are also checked to have run.
/// </summary>
public sealed class ParallelEquivalenceTests
{
    private static readonly float[] Specials = [float.NaN, float.PositiveInfinity, float.NegativeInfinity, -0f, 1e30f];

    private static readonly CentroidExtractionConfig[] Ccl =
    [
        new(),
        new() { MatchedFilterSigma = null },
        new() { LocalBgBlockSize = null },
        new() { LocalBgBlockSize = null, MatchedFilterSigma = 2.0f },
        new() { LocalBgBlockSize = 8, MatchedFilterSigma = 0.8f },
        new() { Deblend = DeblendMode.Reject, SaturationLevel = 900f, BorderMargin = 3, MaxCentroids = 25 },
        new() { MinPixels = 1, MaxElongation = null, MaxSharpness = null },
    ];

    private static readonly FastCentroidConfig[] Fast =
    [
        new(),
        new() { BgGrid = 16, MinPixels = 1 },
        new() { BgGrid = 7, MaxElongation = 3f, SaturationLevel = 900f, BorderMargin = 2, MaxCentroids = 10 },
    ];

    public static TheoryData<int, bool> Degrees()
    {
        var d = new TheoryData<int, bool>();
        foreach (int dop in new[] { 2, 3, Environment.ProcessorCount + 3, int.MaxValue, -1 })
        {
            d.Add(dop, false);
            d.Add(dop, true);
        }
        return d;
    }

    [Theory]
    [MemberData(nameof(Degrees))]
    public void ParallelExtraction_IsBitIdenticalToSequential(int dop, bool simd)
    {
        (int W, int H)[] sizes = [(2, 2), (3, 2), (7, 5), (17, 3), (65, 33), (130, 64), (257, 131)];
        var seq = new CentroidExtractor(257, 131, simd);
        var par = new CentroidExtractor(257, 131, simd) { MaxDegreeOfParallelism = dop };
        Assert.Equal(dop, par.MaxDegreeOfParallelism);
        var rng = new Rng(0x5EED_0000UL + (ulong)(dop + 100) + (simd ? 1000UL : 0UL));
        var failures = new List<string>();
        int compared = 0;
        for (int round = 0; round < 2; round++)
        {
            foreach ((int w, int h) in sizes)
            {
                int stars = (w * h / 400) + 1;
                float[] px = RandomImage(rng, w, h, stars, round == 0 ? 0f : 0.002f);
                byte[] luma = new byte[px.Length];
                for (int i = 0; i < px.Length; i++) luma[i] = (byte)Math.Clamp(float.IsFinite(px[i]) ? px[i] / 4f : 0f, 0f, 255f);
                for (int c = 0; c < Ccl.Length; c++)
                {
                    CentroidExtractionConfig cfg = Ccl[c];
                    Compare($"{w}x{h} r{round} ccl{c} float", x => x.ExtractFromRaw(px, w, h, cfg));
                    Compare($"{w}x{h} r{round} ccl{c} u8", x => x.Extract(luma, w, h, w, cfg));
                }
                for (int c = 0; c < Fast.Length; c++)
                {
                    FastCentroidConfig cfg = Fast[c];
                    Compare($"{w}x{h} r{round} fast{c}", x => x.ExtractFast(px, w, h, cfg));
                }
            }
        }
        Assert.True(compared > 100);
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(30)));

        (int bands, int blobs, int workers) = par.ParallelSlots;
        int expect = Math.Min(Tetra3Sharp.ParallelParts.Workers(dop), 2);
        if (expect < 2) return; // one processor: every degree runs sequentially
        Assert.True(bands >= expect && blobs >= expect && workers >= expect, $"parallel stages did not run: {bands} bands, {blobs} blob scratch, {workers} workers");

        void Compare(string what, Func<CentroidExtractor, ExtractionResult> run)
        {
            (ExtractionResult? a, string? errA) = Outcome(() => run(seq));
            (ExtractionResult? b, string? errB) = Outcome(() => run(par));
            compared++;
            if (errA != errB) failures.Add($"{what}: error '{errB}' vs sequential '{errA}'");
            else if (a is not null && !CentroidOracleTests.BitIdentical(a, b!)) failures.Add($"{what}: differs from the sequential extractor ({b!.Centroids.Length} vs {a.Centroids.Length} centroids)");
        }
    }

    private static (ExtractionResult? Result, string? Error) Outcome(Func<ExtractionResult> run)
    {
        try
        {
            return (run(), null);
        }
        catch (Tetra3Exception e)
        {
            return (null, e.Message);
        }
    }

    [Fact]
    public void ParallelExtraction_MatchesDtypeOracle()
    {
        // The extract_dtypes golden through a parallel extractor (the oracle test covers sequential).
        using System.Text.Json.JsonDocument doc = OracleData.Load("extract_dtypes.json");
        var ex = new CentroidExtractor(256, 192) { MaxDegreeOfParallelism = 4 };
        int n = 0;
        foreach (System.Text.Json.JsonElement f in doc.RootElement.GetProperty("frames").EnumerateArray())
        {
            var frame = new DtypeFrame(f.GetProperty("width").GetInt32(), f.GetProperty("height").GetInt32(),
                f.GetProperty("seed").GetUInt32(), f.GetProperty("stars").GetInt32());
            foreach (System.Text.Json.JsonProperty arm in f.GetProperty("arms").EnumerateObject())
            {
                System.Text.Json.JsonElement def = doc.RootElement.GetProperty("arms").GetProperty(arm.Name);
                System.Text.Json.JsonElement kw = def.GetProperty("kwargs");
                ExtractionResult par = def.GetProperty("function").GetString() == "extract_centroids_fast"
                    ? ex.ExtractFast(frame.U16, frame.Width, frame.Height, frame.Width, CentroidOracleTests.FastConfig(kw))
                    : ex.Extract(frame.U16, frame.Width, frame.Height, frame.Width, CentroidOracleTests.CclConfig(kw));
                System.Text.Json.JsonElement g = arm.Value.GetProperty("u16");
                Assert.Equal(g.GetProperty("n").GetInt32(), par.Centroids.Length);
                for (int i = 0; i < par.Centroids.Length; i++)
                {
                    Assert.Equal(OracleData.F32Bits(g.GetProperty("centroids")[i][0].GetString()!), BitConverter.SingleToUInt32Bits(par.Centroids[i].X));
                    Assert.Equal(OracleData.F32Bits(g.GetProperty("centroids")[i][1].GetString()!), BitConverter.SingleToUInt32Bits(par.Centroids[i].Y));
                    n++;
                }
            }
        }
        Assert.True(n > 20);
    }

    [Fact]
    public void BlurAndGrid_ParallelBuffersMatchSequential()
    {
        var rng = new Rng(77);
        foreach ((int w, int h) in new[] { (1, 1), (5, 2), (63, 9), (130, 41), (301, 77) })
        {
            float[] px = RandomImage(rng, w, h, 5, 0.01f);
            foreach (bool simd in new[] { false, true })
            {
                foreach (float sigma in new[] { 0.6f, 1.5f, 3.0f })
                {
                    float[] a = new float[w * h];
                    float[] b = new float[w * h];
                    new GaussianBlur(simd).Blur(px, w, h, sigma, a);
                    var blur = new GaussianBlur(simd);
                    blur.Blur(px, w, h, sigma, b, 5);
                    blur.Blur(px, w, h, sigma, b, 3); // reuse with another split
                    for (int i = 0; i < a.Length; i++) Assert.Equal(BitConverter.SingleToInt32Bits(a[i]), BitConverter.SingleToInt32Bits(b[i]));
                }
            }
            foreach (int block in new[] { 1, 4, 16, 64 })
            {
                var g1 = new BackgroundGrid();
                var g2 = new BackgroundGrid();
                float s1 = g1.Build(px, w, h, block, Math.Max(block / 8, 1));
                float s2 = g2.Build(px, w, h, block, Math.Max(block / 8, 1), 6);
                Assert.Equal(BitConverter.SingleToInt32Bits(s1), BitConverter.SingleToInt32Bits(s2));
                Assert.True(g1.Grid.SequenceEqual(g2.Grid));
            }
        }
    }

    [Fact]
    public void MaxDegreeOfParallelism_Validates_AndSequentialStaysAllocationFree()
    {
        var ex = new CentroidExtractor(128, 96);
        Assert.Equal(1, ex.MaxDegreeOfParallelism);
        Assert.Throws<ArgumentOutOfRangeException>(() => ex.MaxDegreeOfParallelism = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => ex.MaxDegreeOfParallelism = -2);
        ex.MaxDegreeOfParallelism = -1;
        Assert.Equal(-1, ex.MaxDegreeOfParallelism);

        float[] px = RandomImage(new Rng(5), 128, 96, 30, 0f);
        var output = new Centroid[16];
        var ccl = new CentroidExtractionConfig();
        var fast = new FastCentroidConfig();
        ex.MaxDegreeOfParallelism = 3;
        Assert.Equal(CentroidExtractionStatus.Ok, ex.ExtractFromRaw(px, 128, 96, ccl, output, out _));
        ex.MaxDegreeOfParallelism = 1;
        int bad = 0;
        void Frame()
        {
            if (ex.ExtractFromRaw(px, 128, 96, ccl, output, out _) != CentroidExtractionStatus.Ok) bad++;
            if (ex.ExtractFast(px, 128, 96, fast, output, out _) != CentroidExtractionStatus.Ok) bad++;
        }
        Frame();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Frame();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, bad);
        Assert.Equal(0, allocated);
    }

    private static float[] RandomImage(Rng rng, int w, int h, int stars, float specialRate)
    {
        float bg = 20f + (200f * rng.Unit());
        float noise = 1f + (10f * rng.Unit());
        float grad = 40f * (rng.Unit() - 0.5f);
        var px = new float[w * h];
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++) px[(r * w) + c] = bg + (grad * c / Math.Max(w, 1)) + (noise * rng.Gauss());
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
}
