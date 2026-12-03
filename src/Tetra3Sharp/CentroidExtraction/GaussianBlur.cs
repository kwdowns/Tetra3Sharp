// Ported to C# from numeris 0.6.0 (src/imageproc/convolve.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/imageproc/kernels.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/imageproc/filters.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/imageproc/border.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/simd/mod.rs), MIT; modified by Kyle Downs, 2026.
// Ported to C# from numeris 0.6.0 (src/simd/scalar.rs), MIT; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>
/// numeris 0.6.0 <c>gaussian_blur_into(src, sigma, BorderMode::Replicate, dst)</c> on an f32
/// image, with numeris's exact tap order, scalar.
/// <para>
/// tetra3 hands numeris the row-major image as a column-major <c>DynMatrix(w, h)</c>, so numeris's
/// "vertical" pass runs along image x and its "horizontal" pass along image y:
/// </para>
/// <list type="bullet">
/// <item>Pass 1 (along x): <c>t[x] = Σ_k kernel[k]·src[clamp(x + k − half)]</c>, the sum starting at 0
/// and running in kernel order (interior via <c>conv1d</c>, borders via <c>vertical_tap_sum</c>: the
/// same formula).</item>
/// <item>Pass 2 (along y): the in-bounds taps <c>k ∈ [k_lo, k_hi)</c> are summed from 0 in kernel order,
/// then each out-of-bounds tap is added, <c>k = 0..k_lo</c> then <c>k = k_hi..klen</c>, reading the
/// replicated edge row.</item>
/// </list>
/// Separate multiply and add throughout (the x86-64 numeris kernels are <c>muladd</c>, never FMA).
/// numeris bands the columns of pass 1 to avoid a full intermediate; here a ring of
/// <c>klen</c> pass-1 rows does the same. Neither changes a value.
/// <para>
/// With <see cref="Simd"/> both passes run four columns per <c>Vector128</c>:
/// each lane does its column's scalar arithmetic (the same separate multiply and add, the same +0
/// start, the same tap order), so the output is bit-identical to the scalar passes. Pass-1 border
/// columns and the row tails stay scalar.
/// </para>
/// </summary>
internal sealed class GaussianBlur
{
    private float[] _ring = [];
    private float _sigma = float.NaN;

    private float[] _kernelBuf = new float[32];
    private int _kernelLen;

    // Pass-2 tap plan of one output row (SIMD path): ring offset and weight of each tap in the
    // scalar order (in-bounds, then 0..k_lo, then k_hi..klen; zero-weight out-of-bounds taps dropped).
    private int[] _tapOff = new int[64];
    private float[] _tapW = new float[64];

    private Worker[] _workers = [];

    /// <summary>A blur with no preallocated ring (it grows on first use).</summary>
    public GaussianBlur(bool simd = false)
    {
        Simd = simd && Vector128.IsHardwareAccelerated;
    }

    /// <summary>Preallocates the pass-1 ring for rows up to <paramref name="maxWidth"/> and sigmas up to <paramref name="maxSigma"/>.</summary>
    public GaussianBlur(int maxWidth, float maxSigma, bool simd = false)
        : this(simd)
    {
        if (TryKernelLength(maxSigma, out int len))
        {
            _kernelBuf = new float[Math.Max(len, _kernelBuf.Length)];
            _ring = new float[(long)len * maxWidth <= int.MaxValue ? len * maxWidth : 0];
            _tapOff = new int[Math.Max(len, _tapOff.Length)];
            _tapW = new float[_tapOff.Length];
        }
    }

    /// <summary>True when both passes use the <c>Vector128</c> kernels (requested and hardware-accelerated).</summary>
    public bool Simd { get; }

    /// <summary>The f32 kernel <c>gaussian_kernel_1d(sigma, 3.0)</c> for the last sigma used.</summary>
    public ReadOnlySpan<float> Kernel => _kernelBuf.AsSpan(0, _kernelLen);

    /// <summary>
    /// numeris <c>gaussian_kernel_1d::&lt;f32&gt;(sigma, 3.0)</c>: radius <c>ceil(3σ)</c>, weights
    /// <c>expf(−x²·(1/(2σ·σ)))</c> summed in order, then multiplied by <c>1/sum</c>. Returns false
    /// (numeris <c>InvalidParameter</c>) for a non-finite or non-positive sigma.
    /// </summary>
    public static bool TryGaussianKernel(float sigma, out float[] kernel)
    {
        kernel = [];
        if (!TryKernelLength(sigma, out int len)) return false;
        var k = new float[len];
        FillKernel(sigma, k);
        kernel = k;
        return true;
    }

    private static bool TryKernelLength(float sigma, out int len)
    {
        len = 0;
        const float truncate = 3f;
        if (!float.IsFinite(sigma) || sigma <= 0f) return false;
        float radiusF = MathF.Ceiling(truncate * sigma);
        if (!(radiusF >= 0f) || radiusF > int.MaxValue / 4) return false;
        len = (2 * (int)radiusF) + 1;
        return true;
    }

    /// <summary>Writes the kernel for <paramref name="sigma"/> into <paramref name="k"/> (length from <see cref="TryKernelLength"/>).</summary>
    private static void FillKernel(float sigma, Span<float> k)
    {
        int len = k.Length;
        int radius = len / 2;
        float two = 1f + 1f;
        float invTwoSigmaSq = 1f / (two * sigma * sigma);

        float sum = 0f;
        for (int i = 0; i < len; i++)
        {
            float x = i - radius;
            float v = MathF.Exp(-(x * x) * invTwoSigmaSq);
            k[i] = v;
            sum += v;
        }
        // Normalize so the DC gain is exactly 1.
        float invSum = 1f / sum;
        for (int i = 0; i < len; i++) k[i] *= invSum;
    }

    /// <summary>
    /// Blur the row-major <paramref name="w"/>×<paramref name="h"/> image <paramref name="src"/> into
    /// <paramref name="dst"/> (both at least <c>w·h</c>). <paramref name="sigma"/> must be finite and
    /// positive (callers filter it first, as tetra3 does).
    /// </summary>
    public void Blur(ReadOnlySpan<float> src, int w, int h, float sigma, Span<float> dst) => Blur(src, w, h, sigma, dst, 1);

    /// <summary>
    /// <see cref="Blur(ReadOnlySpan{float}, int, int, float, Span{float})"/> with the output rows split
    /// into up to <paramref name="workers"/> bands, each on its own thread and pass-1 ring (numeris
    /// <c>rayon</c> splits the same work by columns). Every output value is computed by the same
    /// operations whatever the split, so the result is identical.
    /// </summary>
    public void Blur(ReadOnlySpan<float> src, int w, int h, float sigma, Span<float> dst, int workers)
    {
        if (BitConverter.SingleToInt32Bits(sigma) != BitConverter.SingleToInt32Bits(_sigma))
        {
            if (!TryKernelLength(sigma, out int len))
            {
                throw new ArgumentOutOfRangeException(nameof(sigma), sigma, "sigma must be finite and positive");
            }
            // Grow-only: switching sigma between calls recomputes the taps without allocating.
            if (_kernelBuf.Length < len) _kernelBuf = new float[len];
            FillKernel(sigma, _kernelBuf.AsSpan(0, len));
            _kernelLen = len;
            _sigma = sigma;
        }

        int klen = _kernelLen;
        // Each band recomputes up to klen − 1 pass-1 rows of its neighbour, so bands are at least
        // 4·klen rows: the redundant work stays under a quarter of the band's own.
        int parts = workers > 1 ? Par.Parts(h, workers, 4 * klen) : 1;
        if (parts > 1)
        {
            BlurParallel(src, w, h, dst, parts);
            return;
        }
        if (_ring.Length < klen * w) _ring = new float[klen * w];
        BlurRows(src, w, h, Kernel, 0, h, _ring.AsSpan(0, klen * w), Simd, ref _tapOff, ref _tapW, dst);
    }

    private unsafe void BlurParallel(ReadOnlySpan<float> src, int w, int h, Span<float> dst, int parts)
    {
        Par.EnsureSlots(ref _workers, parts);
        int klen = _kernelLen;
        float[] kernel = _kernelBuf;
        bool simd = Simd;
        int srcLen = src.Length;
        int dstLen = dst.Length;
        fixed (float* ps = src)
        fixed (float* pd = dst)
        {
            nint s0 = (nint)ps;
            nint d0 = (nint)pd;
            Par.For(parts, i =>
            {
                Worker wk = _workers[i];
                if (wk.Ring.Length < klen * w) wk.Ring = new float[klen * w];
                (int y0, int y1) = Par.Chunk(h, parts, i);
                BlurRows(
                    new ReadOnlySpan<float>((float*)s0, srcLen), w, h, kernel.AsSpan(0, klen), y0, y1,
                    wk.Ring.AsSpan(0, klen * w), simd, ref wk.TapOff, ref wk.TapW, new Span<float>((float*)d0, dstLen));
            });
        }
    }

    /// <summary>Ring and pass-2 tap plan of one parallel band.</summary>
    private sealed class Worker
    {
        public float[] Ring = [];
        public int[] TapOff = new int[64];
        public float[] TapW = new float[64];
    }

    /// <summary>
    /// Output rows <c>[y0, y1)</c> of the blur, producing the pass-1 rows they need into
    /// <paramref name="ring"/> (<c>klen</c> rows of <paramref name="w"/>).
    /// </summary>
    private static void BlurRows(
        ReadOnlySpan<float> src, int w, int h, ReadOnlySpan<float> kernel, int y0, int y1, Span<float> ring, bool simd,
        ref int[] tapOff, ref float[] tapW, Span<float> dst)
    {
        int klen = kernel.Length;
        int half = klen / 2;

        // Pass-1 rows are produced in increasing order as pass 2 first needs them; row r lives in
        // ring slot r % klen. The rows pass 2 reads for output row y are clamp(y − half ..= y + half),
        // which span at most klen consecutive indices, so no live row is overwritten.
        int nextRow = Math.Max(y0 - half, 0);
        for (int y = y0; y < y1; y++)
        {
            int need = Math.Min(y + half, h - 1);
            while (nextRow <= need)
            {
                if (simd)
                {
                    Pass1RowSimd(src.Slice(nextRow * w, w), kernel, ring.Slice((nextRow % klen) * w, w));
                }
                else
                {
                    Pass1Row(src.Slice(nextRow * w, w), kernel, ring.Slice((nextRow % klen) * w, w));
                }
                nextRow++;
            }

            Span<float> outRow = dst.Slice(y * w, w);

            // numeris horizontal_pass_col with ncols = h, j = y.
            int kLo = Math.Min(Math.Max(half - y, 0), klen);
            int kHi = Math.Min(h + half - y, klen);

            if (simd)
            {
                Pass2RowSimd(ring, w, h, y, kernel, kLo, kHi, ref tapOff, ref tapW, outRow);
                continue;
            }

            // In-bounds taps, summed from 0 in kernel order (conv1d).
            outRow.Clear();
            for (int x = 0; x < w; x++)
            {
                float sum = 0f;
                for (int k = kLo; k < kHi; k++)
                {
                    int sr = y + k - half;
                    sum += kernel[k] * ring[((sr % klen) * w) + x];
                }
                outRow[x] = sum;
            }

            // Out-of-bounds taps, replicated edge row, added in order 0..kLo then kHi..klen.
            for (int k = 0; k < kLo; k++) AddTap(outRow, kernel[k], ring.Slice(0, w));
            for (int k = kHi; k < klen; k++) AddTap(outRow, kernel[k], ring.Slice(((h - 1) % klen) * w, w));
        }
    }

    private static void AddTap(Span<float> outRow, float wk, ReadOnlySpan<float> row)
    {
        if (wk == 0f) return;
        for (int x = 0; x < outRow.Length; x++) outRow[x] = outRow[x] + (wk * row[x]);
    }

    /// <summary>numeris <c>vertical_pass_col</c> for one image row: clamped taps summed from 0 in kernel order.</summary>
    private static void Pass1Row(ReadOnlySpan<float> src, ReadOnlySpan<float> kernel, Span<float> dst)
    {
        int n = src.Length;
        int klen = kernel.Length;
        int half = klen / 2;
        for (int x = 0; x < n; x++)
        {
            float sum = 0f;
            int s0 = x - half;
            if (s0 >= 0 && s0 + klen <= n)
            {
                for (int k = 0; k < klen; k++) sum += kernel[k] * src[s0 + k];
            }
            else
            {
                for (int k = 0; k < klen; k++)
                {
                    int si = Math.Clamp(s0 + k, 0, n - 1);
                    sum += kernel[k] * src[si];
                }
            }
            dst[x] = sum;
        }
    }

    /// <summary>
    /// Pass 2 for output row <paramref name="y"/>, four columns per vector: each lane sums the
    /// in-bounds taps from +0 in kernel order, then adds the non-zero out-of-bounds taps in order
    /// (the scalar loop followed by <see cref="AddTap"/>, fused without changing an operation).
    /// </summary>
    private static void Pass2RowSimd(ReadOnlySpan<float> ring, int w, int h, int y, ReadOnlySpan<float> kernel, int kLo, int kHi, ref int[] tapOff, ref float[] tapW, Span<float> outRow)
    {
        int klen = kernel.Length;
        int half = klen / 2;
        if (tapOff.Length < klen)
        {
            tapOff = new int[klen];
            tapW = new float[klen];
        }
        int nTaps = 0;
        for (int k = kLo; k < kHi; k++)
        {
            tapOff[nTaps] = ((y + k - half) % klen) * w;
            tapW[nTaps++] = kernel[k];
        }
        for (int k = 0; k < kLo; k++)
        {
            if (kernel[k] == 0f) continue;
            tapOff[nTaps] = 0;
            tapW[nTaps++] = kernel[k];
        }
        int lastOff = ((h - 1) % klen) * w;
        for (int k = kHi; k < klen; k++)
        {
            if (kernel[k] == 0f) continue;
            tapOff[nTaps] = lastOff;
            tapW[nTaps++] = kernel[k];
        }
        ReadOnlySpan<int> offs = tapOff.AsSpan(0, nTaps);
        ReadOnlySpan<float> wts = tapW.AsSpan(0, nTaps);

        ref float r0 = ref MemoryMarshal.GetReference(ring);
        ref float d0 = ref MemoryMarshal.GetReference(outRow);
        int x = 0;
        for (; x + 8 <= w; x += 8)
        {
            Vector128<float> a = Vector128<float>.Zero;
            Vector128<float> b = Vector128<float>.Zero;
            for (int t = 0; t < offs.Length; t++)
            {
                Vector128<float> wv = Vector128.Create(wts[t]);
                nuint o = (nuint)(offs[t] + x);
                a = Vector128.Add(a, Vector128.Multiply(wv, Vector128.LoadUnsafe(ref r0, o)));
                b = Vector128.Add(b, Vector128.Multiply(wv, Vector128.LoadUnsafe(ref r0, o + 4)));
            }
            a.StoreUnsafe(ref d0, (nuint)x);
            b.StoreUnsafe(ref d0, (nuint)(x + 4));
        }
        for (; x + 4 <= w; x += 4)
        {
            Vector128<float> a = Vector128<float>.Zero;
            for (int t = 0; t < offs.Length; t++)
            {
                a = Vector128.Add(a, Vector128.Multiply(Vector128.Create(wts[t]), Vector128.LoadUnsafe(ref r0, (nuint)(offs[t] + x))));
            }
            a.StoreUnsafe(ref d0, (nuint)x);
        }
        for (; x < w; x++)
        {
            float sum = 0f;
            for (int t = 0; t < offs.Length; t++) sum += wts[t] * ring[offs[t] + x];
            outRow[x] = sum;
        }
    }

    /// <summary>
    /// <see cref="Pass1Row"/> with the interior columns four per vector (lane = column, taps summed
    /// from +0 in kernel order); the clamped border columns run the scalar formula.
    /// </summary>
    private static void Pass1RowSimd(ReadOnlySpan<float> src, ReadOnlySpan<float> kernel, Span<float> dst)
    {
        int n = src.Length;
        int klen = kernel.Length;
        int half = klen / 2;
        // Column x is interior when x − half ≥ 0 and x + half < n.
        int xBeg = Math.Min(half, n);
        int xEnd = Math.Max(n - half, xBeg); // exclusive end of the interior columns
        for (int x = 0; x < xBeg; x++) dst[x] = Pass1At(src, kernel, x);

        ref float s0 = ref MemoryMarshal.GetReference(src);
        ref float d0 = ref MemoryMarshal.GetReference(dst);
        int xi = xBeg;
        for (; xi + 8 <= xEnd; xi += 8)
        {
            Vector128<float> a = Vector128<float>.Zero;
            Vector128<float> b = Vector128<float>.Zero;
            nuint baseIdx = (nuint)(xi - half);
            for (int k = 0; k < klen; k++)
            {
                Vector128<float> wv = Vector128.Create(kernel[k]);
                a = Vector128.Add(a, Vector128.Multiply(wv, Vector128.LoadUnsafe(ref s0, baseIdx + (nuint)k)));
                b = Vector128.Add(b, Vector128.Multiply(wv, Vector128.LoadUnsafe(ref s0, baseIdx + (nuint)k + 4)));
            }
            a.StoreUnsafe(ref d0, (nuint)xi);
            b.StoreUnsafe(ref d0, (nuint)(xi + 4));
        }
        for (; xi + 4 <= xEnd; xi += 4)
        {
            Vector128<float> a = Vector128<float>.Zero;
            nuint baseIdx = (nuint)(xi - half);
            for (int k = 0; k < klen; k++)
            {
                a = Vector128.Add(a, Vector128.Multiply(Vector128.Create(kernel[k]), Vector128.LoadUnsafe(ref s0, baseIdx + (nuint)k)));
            }
            a.StoreUnsafe(ref d0, (nuint)xi);
        }
        for (; xi < n; xi++) dst[xi] = Pass1At(src, kernel, xi);
    }

    /// <summary>One column of <see cref="Pass1Row"/> (the same two branches).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Pass1At(ReadOnlySpan<float> src, ReadOnlySpan<float> kernel, int x)
    {
        int n = src.Length;
        int klen = kernel.Length;
        int half = klen / 2;
        float sum = 0f;
        int s0 = x - half;
        if (s0 >= 0 && s0 + klen <= n)
        {
            for (int k = 0; k < klen; k++) sum += kernel[k] * src[s0 + k];
        }
        else
        {
            for (int k = 0; k < klen; k++)
            {
                int si = Math.Clamp(s0 + k, 0, n - 1);
                sum += kernel[k] * src[si];
            }
        }
        return sum;
    }
}
