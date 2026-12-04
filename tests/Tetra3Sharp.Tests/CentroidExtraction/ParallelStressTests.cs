using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.CentroidExtraction;

/// <summary>
/// The parallel option on hostile inputs: huge degrees on a full-size frame with ~170 000 regions
/// stay within a sane allocation bound, and the grow-on-overflow paths (more than 1024 runs per
/// band, an annulus window above 16 384 pixels, more than 256 deblend maxima) give the sequential
/// result.
/// </summary>
// Process-wide allocation counts: no other test may run alongside.
[Collection(GlobalStateTests.Name)]
public sealed class ParallelStressTests
{
    private const long AllocationBound = 400L << 20; // 400 MB (the unclamped split retained ~12 GB)

    /// <summary>Even columns lit on two rows of every three: 640 × 267 two-pixel regions over noise.</summary>
    private static float[] DenseFrame(int w, int h)
    {
        var px = new float[w * h];
        uint s = 2463534242;
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
            {
                s ^= s << 13;
                s ^= s >> 17;
                s ^= s << 5;
                float v = 100f + (s % 7);
                if (c % 2 == 0 && r % 3 != 2) v += 900f;
                px[(r * w) + c] = v;
            }
        }
        return px;
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(-1)]
    public void HugeDegree_DenseFullFrame_IsBoundedAndIdentical(int dop)
    {
        const int w = 1280, h = 800;
        float[] px = DenseFrame(w, h);
        var cfg = new CentroidExtractionConfig { LocalBgBlockSize = null, MatchedFilterSigma = null, MinPixels = 1 };
        ExtractionResult seq = new CentroidExtractor(w, h).ExtractFromRaw(px, w, h, cfg);
        Assert.True(seq.NumBlobsRaw > 150_000, $"{seq.NumBlobsRaw} regions");

        var par = new CentroidExtractor(w, h) { MaxDegreeOfParallelism = dop };
        long before = GC.GetTotalAllocatedBytes(precise: true);
        ExtractionResult got = par.ExtractFromRaw(px, w, h, cfg);
        long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
        Assert.True(CentroidOracleTests.BitIdentical(seq, got));
        Assert.True(allocated < AllocationBound, $"{allocated >> 20} MB allocated");
        Assert.True(par.ParallelSlots.BlobScratch <= Environment.ProcessorCount);
        Assert.True(par.ParallelSlots.Bands <= Environment.ProcessorCount);

        // The fast path and a wide matched filter at the same degree.
        var fast = new FastCentroidConfig { MinPixels = 1, BgGrid = 32 };
        before = GC.GetTotalAllocatedBytes(precise: true);
        ExtractionResult fastPar = par.ExtractFast(px, w, h, fast);
        var wide = new CentroidExtractionConfig { MatchedFilterSigma = 8f };
        ExtractionResult widePar = par.ExtractFromRaw(px, w, h, wide);
        allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
        Assert.True(allocated < AllocationBound, $"{allocated >> 20} MB allocated");
        Assert.True(CentroidOracleTests.BitIdentical(new CentroidExtractor(w, h).ExtractFast(px, w, h, fast), fastPar));
        Assert.True(CentroidOracleTests.BitIdentical(new CentroidExtractor(w, h).ExtractFromRaw(px, w, h, wide), widePar));
    }

    [Fact]
    public void GrowPaths_UnderParallelism_MatchSequential()
    {
        const int w = 400, h = 300;
        var px = new float[w * h];
        Array.Fill(px, 100f);
        // A 140 px disk (annulus window ≈ 150² > 16 384) with a flat top.
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
            {
                double dx = c - 90.5, dy = r - 90.5;
                if ((dx * dx) + (dy * dy) < 70 * 70) px[(r * w) + c] = 1500f;
            }
        }
        // A 60 × 60 plateau with a peak every other pixel (900 local maxima > 256).
        for (int r = 200; r < 260; r++)
        {
            for (int c = 250; c < 310; c++) px[(r * w) + c] = 1000f + (r % 2 == 0 && c % 2 == 0 ? 200f : 0f);
        }
        // 38 rows of 200 single-pixel runs each: any sweep band of 6 or more rows holds over 1024 runs.
        for (int r = 262; r < h; r++)
        {
            for (int c = 0; c < w; c += 2) px[(r * w) + c] = 900f;
        }
        CentroidExtractionConfig[] configs =
        [
            new() { MaxPixels = 100_000, MinPixels = 1, MaxElongation = null, MaxSharpness = null },
            new() { MaxPixels = 100_000, MinPixels = 1, Deblend = DeblendMode.Reject, LocalBgBlockSize = null, MatchedFilterSigma = null },
        ];
        foreach (CentroidExtractionConfig cfg in configs)
        {
            ExtractionResult seq = new CentroidExtractor(w, h).ExtractFromRaw(px, w, h, cfg);
            foreach (int dop in new[] { 2, 3, int.MaxValue })
            {
                var par = new CentroidExtractor(w, h) { MaxDegreeOfParallelism = dop };
                Assert.True(CentroidOracleTests.BitIdentical(seq, par.ExtractFromRaw(px, w, h, cfg)), $"dop {dop}");
                Assert.True(CentroidOracleTests.BitIdentical(seq, par.ExtractFromRaw(px, w, h, cfg)), $"dop {dop}, reused");
            }
        }
    }

    [Fact]
    public void Workers_AreClampedToTheProcessorCount()
    {
        Assert.Equal(Environment.ProcessorCount, ParallelParts.Workers(int.MaxValue));
        Assert.Equal(Environment.ProcessorCount, ParallelParts.Workers(-1));
        Assert.Equal(1, ParallelParts.Workers(1));
        Assert.Equal(1, ParallelParts.Parts(1000, int.MaxValue, 1000));
        Assert.Equal(Math.Min(Environment.ProcessorCount, 4), ParallelParts.Parts(4, int.MaxValue));
        var ex = new CentroidExtractor(16, 16) { MaxDegreeOfParallelism = int.MaxValue };
        Assert.Equal(int.MaxValue, ex.MaxDegreeOfParallelism);
    }

    [Fact]
    public void WorkerException_ReachesCallerUnwrapped()
    {
        Assert.Throws<InvalidOperationException>(() => ParallelParts.For(4, i =>
        {
            if (i == 2) throw new InvalidOperationException("worker 2");
        }));
        Assert.Throws<InsufficientExecutionStackException>(() => ParallelParts.For(1, _ => throw new InsufficientExecutionStackException()));
    }
}
