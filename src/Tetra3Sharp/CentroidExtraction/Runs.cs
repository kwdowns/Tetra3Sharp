// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/runs.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>Packed detection bit masks and the run sweeps over them.</summary>
internal static class Runs
{
    /// <summary>
    /// Run-length 8-connected labeling over a packed bit mask: <paramref name="mask"/> holds
    /// <paramref name="wordsPerRow"/> words per image row; column c is lit when bit <c>c % 64</c> of
    /// word <c>c / 64</c> is set. Bits at or beyond <paramref name="w"/> are ignored. Fills
    /// <paramref name="regions"/> (reset first), including <see cref="RunRegions.Finish"/>.
    /// </summary>
    public static void SweepRunsMask(int w, int h, int wordsPerRow, ReadOnlySpan<ulong> mask, RunRegions regions)
    {
        var geom = new MaskGeometry(w, h, wordsPerRow, mask.Length);
        regions.Reset();
        for (int r = 0; r < h; r++)
        {
            geom.PushRow(regions, r, mask.Slice(r * wordsPerRow, wordsPerRow));
            regions.EndRow();
        }
        regions.Finish();
    }

    /// <summary>
    /// <see cref="SweepRunsMask"/> with the rows labeled in independent bands of
    /// <paramref name="bandRows"/> rows and stitched (Rust <c>sweep_runs_mask_banded</c>, sequential
    /// here). Identical result for every band height; kept for the tests.
    /// </summary>
    public static void SweepRunsMaskBanded(int w, int h, int wordsPerRow, ReadOnlySpan<ulong> mask, int bandRows, RunRegions regions)
    {
        var geom = new MaskGeometry(w, h, wordsPerRow, mask.Length);
        bandRows = Math.Max(bandRows, 1);
        int nBands = (h + bandRows - 1) / bandRows;
        regions.Reset();
        int prevLastStart = 0;
        int prevLastEnd = 0;
        var band = new RunRegions();
        for (int b = 0; b < nBands; b++)
        {
            int y0 = b * bandRows;
            int y1 = Math.Min(y0 + bandRows, h);
            band.Reset();
            int firstLen = 0;
            for (int r = y0; r < y1; r++)
            {
                geom.PushRow(band, r, mask.Slice(r * wordsPerRow, wordsPerRow));
                if (r == y0) firstLen = band.RunCount;
                band.EndRow();
            }
            regions.AppendBand(band, firstLen, ref prevLastStart, ref prevLastEnd);
        }
        regions.Finish();
    }

    /// <summary>
    /// Label mask rows <c>[y0, y1)</c> into <paramref name="band"/> (reset first) as one band of
    /// <see cref="SweepRunsMaskBanded"/>; returns the number of runs in the band's first row, for
    /// <see cref="RunRegions.AppendBand"/>.
    /// </summary>
    public static int SweepBand(int w, int h, int wordsPerRow, ReadOnlySpan<ulong> mask, int y0, int y1, RunRegions band)
    {
        var geom = new MaskGeometry(w, h, wordsPerRow, mask.Length);
        band.Reset();
        int firstLen = 0;
        for (int r = y0; r < y1; r++)
        {
            geom.PushRow(band, r, mask.Slice(r * wordsPerRow, wordsPerRow));
            if (r == y0) firstLen = band.RunCount;
            band.EndRow();
        }
        return firstLen;
    }

    /// <summary>
    /// Pack one image row's detection mask: bit <c>c % 64</c> of <c>words[c / 64]</c> is set when
    /// <c>row[c]</c> is finite and exceeds <c>thr[c]</c> (<c>(p &gt; t) &amp; (p &lt; +∞)</c>).
    /// Padding bits at or beyond <c>row.Length</c> are zero.
    /// </summary>
    public static void PackLitRow(ReadOnlySpan<float> row, ReadOnlySpan<float> thr, Span<ulong> words)
    {
        for (int wi = 0; wi < words.Length; wi++)
        {
            int c0 = wi * 64;
            int c1 = Math.Min(c0 + 64, row.Length);
            ulong word = 0;
            for (int c = c0; c < c1; c++)
            {
                float p = row[c];
                bool lit = (p > thr[c]) & (p < float.PositiveInfinity);
                word |= (lit ? 1UL : 0UL) << (c - c0);
            }
            words[wi] = word;
        }
    }

    /// <summary>
    /// Pack one image row against a single threshold: bit set exactly when <c>row[c] &gt; thr</c>
    /// (NaN never lit, +∞ always). Padding bits are zero.
    /// </summary>
    public static void PackAboveRow(ReadOnlySpan<float> row, float thr, Span<ulong> words)
    {
        for (int wi = 0; wi < words.Length; wi++)
        {
            int c0 = wi * 64;
            int c1 = Math.Min(c0 + 64, row.Length);
            ulong word = 0;
            for (int c = c0; c < c1; c++)
            {
                word |= (row[c] > thr ? 1UL : 0UL) << (c - c0);
            }
            words[wi] = word;
        }
    }

    /// <summary>
    /// <see cref="PackLitRow"/> four columns per <c>Vector128</c>: the same two compares per lane,
    /// lane i's sign bit (<c>ExtractMostSignificantBits</c>) becomes bit <c>c0 + 4j + i</c>. Same bits.
    /// </summary>
    public static void PackLitRowSimd(ReadOnlySpan<float> row, ReadOnlySpan<float> thr, Span<ulong> words)
    {
        if (thr.Length < row.Length) throw new ArgumentException("threshold row is shorter than the pixel row", nameof(thr));
        ref float p0 = ref MemoryMarshal.GetReference(row);
        ref float t0 = ref MemoryMarshal.GetReference(thr);
        Vector128<float> inf = Vector128.Create(float.PositiveInfinity);
        for (int wi = 0; wi < words.Length; wi++)
        {
            int c0 = wi * 64;
            int c1 = Math.Min(c0 + 64, row.Length);
            ulong word = 0;
            int c = c0;
            for (; c + 4 <= c1; c += 4)
            {
                Vector128<float> p = Vector128.LoadUnsafe(ref p0, (nuint)c);
                Vector128<float> lit = Vector128.GreaterThan(p, Vector128.LoadUnsafe(ref t0, (nuint)c)) & Vector128.LessThan(p, inf);
                word |= (ulong)lit.ExtractMostSignificantBits() << (c - c0);
            }
            for (; c < c1; c++)
            {
                float p = row[c];
                bool lit = (p > thr[c]) & (p < float.PositiveInfinity);
                word |= (lit ? 1UL : 0UL) << (c - c0);
            }
            words[wi] = word;
        }
    }

    /// <summary><see cref="PackAboveRow"/> four columns per <c>Vector128</c> (same compare, same bits).</summary>
    public static void PackAboveRowSimd(ReadOnlySpan<float> row, float thr, Span<ulong> words)
    {
        ref float p0 = ref MemoryMarshal.GetReference(row);
        Vector128<float> tv = Vector128.Create(thr);
        for (int wi = 0; wi < words.Length; wi++)
        {
            int c0 = wi * 64;
            int c1 = Math.Min(c0 + 64, row.Length);
            ulong word = 0;
            int c = c0;
            for (; c + 4 <= c1; c += 4)
            {
                Vector128<float> lit = Vector128.GreaterThan(Vector128.LoadUnsafe(ref p0, (nuint)c), tv);
                word |= (ulong)lit.ExtractMostSignificantBits() << (c - c0);
            }
            for (; c < c1; c++)
            {
                word |= (row[c] > thr ? 1UL : 0UL) << (c - c0);
            }
            words[wi] = word;
        }
    }

    /// <summary>Per-image constants of a packed mask: the words that hold real columns and the padding mask.</summary>
    private readonly struct MaskGeometry
    {
        private readonly int _w;
        private readonly int _nWords;
        private readonly ulong _tailMask;

        public MaskGeometry(int w, int h, int wordsPerRow, int maskLen)
        {
            int nWords = (w + 63) / 64;
            if (!(wordsPerRow >= nWords && maskLen >= (long)wordsPerRow * h))
            {
                throw new ArgumentException(
                    $"bit mask too small for a {w}x{h} image ({wordsPerRow} words/row, {maskLen} words)");
            }
            _w = w;
            _nWords = nWords;
            // Clears the padding bits of a row's last word (no-op when 64 | w).
            _tailMask = w % 64 == 0 ? ulong.MaxValue : (1UL << (w % 64)) - 1;
        }

        /// <summary>Push the runs of mask row <paramref name="r"/> onto <paramref name="sweep"/>, left to right.</summary>
        public void PushRow(RunRegions sweep, int r, ReadOnlySpan<ulong> row)
        {
            int nWords = _nWords;
            // Start column of a run that reached the top bit of the previous word (-1: none).
            int open = -1;
            for (int wi = 0; wi < nWords; wi++)
            {
                int bas = wi * 64;
                ulong bits = wi + 1 == nWords ? row[wi] & _tailMask : row[wi];
                // Bits of this word already consumed (shifted out of `bits`).
                int pos = 0;
                if (open >= 0)
                {
                    int ones = BitOperations.TrailingZeroCount(~bits);
                    if (ones == 64)
                    {
                        continue; // whole word lit: the run stays open
                    }
                    sweep.PushRun(r, open, bas + ones - 1);
                    open = -1;
                    bits >>= ones;
                    pos = ones;
                }
                while (bits != 0)
                {
                    int tz = BitOperations.TrailingZeroCount(bits);
                    bits >>= tz;
                    pos += tz;
                    int start = bas + pos;
                    int ones = BitOperations.TrailingZeroCount(~bits);
                    if (pos + ones >= 64)
                    {
                        open = start; // reaches the top bit: may continue
                        break;
                    }
                    sweep.PushRun(r, start, start + ones - 1);
                    bits >>= ones;
                    pos += ones;
                }
            }
            if (open >= 0)
            {
                sweep.PushRun(r, open, _w - 1);
            }
        }
    }
}
