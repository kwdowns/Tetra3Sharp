// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/ccl.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.CentroidExtraction;
using Xunit;

namespace Tetra3Sharp.Tests.CentroidExtraction;

public sealed class CclTests
{
    [Fact]
    public void TestGatherUnlitMatchesBranchyGather()
    {
        const int w = 150, h = 40;
        int wordsPerRow = (w + 63) / 64;
        ulong state = 0x9e37_79b9_7f4a_7c15UL;
        ulong Next()
        {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
            return state;
        }
        float[] gray = new float[w * h];
        for (int i = 0; i < gray.Length; i++) gray[i] = (Next() % 1000) * 0.25f;
        foreach (ulong density in new ulong[] { 0, 4, 32, 60, 64 })
        {
            ulong[] mask = new ulong[wordsPerRow * h];
            for (int r = 0; r < h; r++)
            {
                for (int c = 0; c < w; c++)
                {
                    if (Next() % 64 < density) mask[(r * wordsPerRow) + (c / 64)] |= 1UL << (c % 64);
                }
                // Garbage padding bits must not matter (never indexed).
                mask[(r * wordsPerRow) + wordsPerRow - 1] |= ulong.MaxValue << (w % 64);
            }
            (int R0, int R1, int C0, int C1)[] windows =
            [
                (0, h, 0, w),
                (0, 1, 0, 1),
                (3, 17, 60, 70),
                (10, 11, 0, 150),
                (5, 30, 63, 65),
                (20, 40, 127, 150),
            ];
            // Stale contents are ignored; the buffer is reused across the windows of one density.
            float[] got = new float[w * h];
            Array.Fill(got, 1.0f);
            foreach ((int r0, int r1, int c0, int c1) in windows)
            {
                var expect = new List<float>();
                for (int r = r0; r < r1; r++)
                {
                    for (int c = c0; c < c1; c++)
                    {
                        if (((mask[(r * wordsPerRow) + (c / 64)] >> (c % 64)) & 1) == 0) expect.Add(gray[(r * w) + c]);
                    }
                }
                int n = CentroidExtractor.GatherUnlit(gray, mask, wordsPerRow, w, r0, r1, c0, c1, got);
                Assert.Equal(expect.ToArray(), got.AsSpan(0, n).ToArray());
            }
        }
    }
}
