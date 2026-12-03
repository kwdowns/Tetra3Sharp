// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/runs.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.CentroidExtraction;
using Xunit;

namespace Tetra3Sharp.Tests.CentroidExtraction;

public sealed class RunsTests
{
    /// <summary>The pixel-by-pixel reference (Rust's test-only <c>sweep_runs</c>).</summary>
    private static RunRegions SweepRuns(int w, int h, Func<int, int, bool> lit)
    {
        var sweep = new RunRegions(16);
        sweep.Reset();
        for (int r = 0; r < h; r++)
        {
            int start = -1;
            for (int c = 0; c < w; c++)
            {
                if (lit(r, c))
                {
                    if (start < 0) start = c;
                }
                else if (start >= 0)
                {
                    sweep.PushRun(r, start, c - 1);
                    start = -1;
                }
            }
            if (start >= 0) sweep.PushRun(r, start, w - 1);
            sweep.EndRow();
        }
        sweep.Finish();
        return sweep;
    }

    private static RunRegions RegionsOf(byte[][] mask) => SweepRuns(mask[0].Length, mask.Length, (r, c) => mask[r][c] != 0);

    /// <summary>Pack a byte mask; padding bits (at or beyond w) and padding words are garbage.</summary>
    private static ulong[] Pack(byte[][] mask, int wordsPerRow)
    {
        int w = mask[0].Length;
        var output = new ulong[wordsPerRow * mask.Length];
        Array.Fill(output, ulong.MaxValue);
        for (int r = 0; r < mask.Length; r++)
        {
            for (int wi = 0; wi < wordsPerRow; wi++)
            {
                ulong word = 0;
                for (int b = 0; b < 64; b++)
                {
                    int c = (wi * 64) + b;
                    bool lit = c < w ? mask[r][c] != 0 : (c + r) % 3 == 0;
                    word |= (lit ? 1UL : 0UL) << b;
                }
                output[(r * wordsPerRow) + wi] = word;
            }
        }
        return output;
    }

    private static RunRegions RegionsOfMask(byte[][] mask)
    {
        int h = mask.Length;
        int w = mask[0].Length;
        int wpr = (w + 63) / 64;
        var rr = new RunRegions(16);
        Runs.SweepRunsMask(w, h, wpr, Pack(mask, wpr), rr);
        return rr;
    }

    private static void AssertSame(RunRegions a, RunRegions b)
    {
        Assert.Equal(a.NRegions, b.NRegions);
        Assert.Equal(a.Runs.ToArray(), b.Runs.ToArray());
        Assert.Equal(a.RegionOfRun.ToArray(), b.RegionOfRun.ToArray());
    }

    private static void CheckBasic(RunRegions rr)
    {
        Assert.Equal(4, rr.NRegions);
        rr.GroupByRegion();
        // Region of the first run (top-left pair) contains 2 runs.
        int first = (int)rr.RegionOfRun[0];
        Assert.Equal(2u, rr.Offsets[first + 1] - rr.Offsets[first]);
        // Total pixels across all runs.
        int total = 0;
        foreach (uint i in rr.Order) total += rr.Runs[(int)i].Len;
        Assert.Equal(7, total);
    }

    private static readonly byte[][] Basic =
    [
        [1, 1, 0, 0, 1],
        [0, 1, 0, 1, 0], // diagonal touch joins col-4/row-0 with col-3/row-1
        [0, 0, 0, 0, 0],
        [1, 0, 0, 0, 1],
    ];

    private static Func<ulong> XorShift64(ulong seed)
    {
        ulong state = seed;
        return () =>
        {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
            return state;
        };
    }

    [Fact]
    public void TestSweepRunsBasic() => CheckBasic(RegionsOf(Basic));

    [Fact]
    public void TestSweepRunsMaskBasic()
    {
        CheckBasic(RegionsOfMask(Basic));
        AssertSame(RegionsOf(Basic), RegionsOfMask(Basic));
    }

    [Fact]
    public void TestSweepRunsFullRowAndEmpty()
    {
        RunRegions rr = RegionsOf([[1, 1, 1], [1, 1, 1]]);
        Assert.Equal(1, rr.NRegions);
        Assert.Equal(2, rr.RunCount);

        rr = RegionsOf([[0, 0], [0, 0]]);
        Assert.Equal(0, rr.NRegions);
        Assert.Equal(0, rr.RunCount);
    }

    [Fact]
    public void TestSweepRunsMaskFullRowAndEmpty()
    {
        RunRegions rr = RegionsOfMask([[1, 1, 1], [1, 1, 1]]);
        Assert.Equal(1, rr.NRegions);
        Assert.Equal(2, rr.RunCount);

        rr = RegionsOfMask([[0, 0], [0, 0]]);
        Assert.Equal(0, rr.NRegions);
        Assert.Equal(0, rr.RunCount);
    }

    [Fact]
    public void TestSweepRunsMaskWordBoundaries()
    {
        // Runs ending exactly at, starting exactly at, and spanning word boundaries; a fully lit
        // word inside a run; runs touching the right image edge both with 64 | w and without.
        foreach (int w in new[] { 64, 65, 127, 128, 129, 200 })
        {
            byte[] row = new byte[w];
            for (int c = 0; c < w; c++)
            {
                bool lit = c == 0
                    || (c >= 60 && c <= 63)
                    || (c >= 64 && c <= 70 && w > 66)
                    || (c >= 120 && c < w)
                    || (c >= 30 && c <= 191 && w == 200);
                row[c] = lit ? (byte)1 : (byte)0;
            }
            byte[] blank = new byte[w];
            byte[][] mask = [row, blank, row];
            AssertSame(RegionsOf(mask), RegionsOfMask(mask));
        }
        // Every pixel lit: one run per row spanning several words.
        byte[] full = new byte[300];
        Array.Fill(full, (byte)1);
        byte[][] m2 = [full, full];
        RunRegions rr = RegionsOfMask(m2);
        AssertSame(RegionsOf(m2), rr);
        Assert.Equal(1, rr.NRegions);
        Assert.Equal(new Run(0, 0, 299), rr.Runs[0]);
    }

    [Fact]
    public void TestSweepRunsMaskMatchesSweepRunsRandom()
    {
        Func<ulong> next = XorShift64(0x9e37_79b9_7f4a_7c15UL);
        (int W, int H)[] sizes = [(1, 1), (7, 3), (63, 5), (64, 4), (65, 6), (130, 9), (2136, 3), (257, 40)];
        foreach ((int w, int h) in sizes)
        {
            foreach (ulong density in new ulong[] { 1, 8, 32, 60 })
            {
                byte[][] rows = new byte[h][];
                for (int r = 0; r < h; r++)
                {
                    rows[r] = new byte[w];
                    for (int c = 0; c < w; c++) rows[r][c] = next() % 64 < density ? (byte)1 : (byte)0;
                }
                RunRegions a = RegionsOf(rows);
                RunRegions b = RegionsOfMask(rows);
                AssertSame(a, b);
                // Padding words beyond ceil(w/64) are ignored too.
                int wpr = ((w + 63) / 64) + 2;
                ulong[] packed = Pack(rows, wpr);
                var c2 = new RunRegions(16);
                Runs.SweepRunsMask(w, h, wpr, packed, c2);
                AssertSame(a, c2);
                // Banded labeling is identical for every band height.
                foreach (int bandRows in new[] { 1, 2, 3, 7, 16, 64, h, h + 5 })
                {
                    var d = new RunRegions(16);
                    Runs.SweepRunsMaskBanded(w, h, wpr, packed, bandRows, d);
                    AssertSame(a, d);
                }
            }
        }
    }

    [Fact]
    public void TestSweepRunsMaskBandedStitchesBoundaries()
    {
        // A vertical bar through every band, a diagonal staircase (8-connected only through the
        // corner touch at each boundary), and a bar that ends exactly at a boundary.
        const int w = 70, h = 20;
        byte[][] rows = new byte[h][];
        for (int r = 0; r < h; r++)
        {
            rows[r] = new byte[w];
            for (int c = 0; c < w; c++) rows[r][c] = c == 5 || c == 20 + r || (c == 60 && r < 8) ? (byte)1 : (byte)0;
        }
        RunRegions a = RegionsOf(rows);
        Assert.Equal(3, a.NRegions);
        int wpr = (w + 63) / 64;
        ulong[] packed = Pack(rows, wpr);
        foreach (int bandRows in new[] { 1, 2, 4, 8, 9, 20, 32 })
        {
            var d = new RunRegions(16);
            Runs.SweepRunsMaskBanded(w, h, wpr, packed, bandRows, d);
            AssertSame(a, d);
        }
    }

    [Fact]
    public void TestPackLitRowMatchesPredicate()
    {
        const int w = 2136; // not a multiple of 64
        Func<ulong> next = XorShift64(0x2545_f491_4f6c_dd1dUL);
        float[] thr = new float[w];
        float[] row = new float[w];
        for (int c = 0; c < w; c++) thr[c] = c * 0.5f;
        for (int c = 0; c < w; c++) row[c] = (c * 0.5f) + (float)(next() % 5) - 2.0f;
        // Non-finite values must never be lit, whatever the threshold.
        row[3] = float.NaN;
        row[64] = float.PositiveInfinity;
        row[65] = float.NegativeInfinity;
        row[w - 1] = float.PositiveInfinity;
        ulong[] words = new ulong[(w + 63) / 64];
        Array.Fill(words, ulong.MaxValue);
        Runs.PackLitRow(row, thr, words);
        for (int c = 0; c < w; c++)
        {
            bool expect = float.IsFinite(row[c]) && row[c] > thr[c];
            bool got = ((words[c / 64] >> (c % 64)) & 1) == 1;
            Assert.True(got == expect, $"column {c}");
        }
        // Padding bits are zero.
        Assert.Equal(0UL, words[w / 64] >> (w % 64));
    }

    [Fact]
    public void TestPackAboveRowMatchesPredicate()
    {
        const int w = 2136;
        Func<ulong> next = XorShift64(0x2545_f491_4f6c_dd1dUL);
        const float thr = 2.0f;
        float[] row = new float[w];
        for (int c = 0; c < w; c++) row[c] = next() % 5;
        // Plain `>`: NaN never lit, +inf lit, -inf not.
        row[3] = float.NaN;
        row[64] = float.PositiveInfinity;
        row[65] = float.NegativeInfinity;
        row[w - 1] = float.PositiveInfinity;
        ulong[] words = new ulong[(w + 63) / 64];
        Array.Fill(words, ulong.MaxValue);
        Runs.PackAboveRow(row, thr, words);
        for (int c = 0; c < w; c++)
        {
            bool expect = row[c] > thr;
            bool got = ((words[c / 64] >> (c % 64)) & 1) == 1;
            Assert.True(got == expect, $"column {c}");
        }
        Assert.Equal(0UL, words[w / 64] >> (w % 64));
    }
}
