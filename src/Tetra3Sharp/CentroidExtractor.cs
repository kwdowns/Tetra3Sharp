// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Tetra3Sharp.Numerics;

using Tetra3Sharp.Catalogs;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Format;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>
/// Both extraction pipelines with every working buffer owned by the instance (Rust
/// <c>CentroidExtractor</c>, extended with the fast path and u8 luma input). The full-frame
/// buffers (f32 image, residual, matched-filter output, bit mask, threshold row) are sized at
/// construction for the largest frame; a larger frame is rejected as invalid input. Buffers whose
/// size depends on the per-call configuration or on the scene (background grid, kernel and blur
/// ring, run lists, annulus, centroid lists) are grow-only, so after warm-up a frame allocates
/// nothing. Results are bit-identical whatever the buffers held before. Not thread-safe: one per thread.
/// </summary>
public sealed partial class CentroidExtractor
{
    private readonly float[] _input;
    private readonly float[] _work;
    private readonly float[] _filtered;
    private readonly ulong[] _mask;
    private readonly float[] _thr;
    private readonly BackgroundGrid _bg;
    private readonly GaussianBlur _blur;
    private readonly RunRegions _regions;
    private readonly (int C, int R)[] _kept = new (int C, int R)[2];
    private float[] _rowBlend = new float[64];
    private float[] _annulus = new float[AnnulusCapacity];
    private Maximum[] _maxima = new Maximum[MaximaCapacity];
    private Maximum[] _maximaScratch = new Maximum[MaximaCapacity];
    private Centroid[] _centroids;
    private Centroid[] _sorted;
    private MassKey[] _keys;
    private MassKey[] _keysScratch;

    // Construction-time sizing of the scene-dependent buffers. A frame within these bounds
    // allocates nothing even on its first call; a denser frame grows the buffer once (overflow
    // fallback, never a wrong answer). Worst-case sizing (w·h/2 runs) would cost ~10 MB at 1280×800.
    private const int AnnulusCapacity = 16384;   // a (2·5 + 118)² px blob window
    private const int MaximaCapacity = 256;      // local maxima inside one blob
    private const int PixelsPerRun = 32;         // run capacity = w·h / 32 (32 000 at 1280×800)
    private const int PixelsPerCentroid = 256;   // centroid capacity = w·h / 256 (4 000 at 1280×800)
    private const float RingSigma = 3f;          // blur ring sized for matched-filter σ ≤ 3

    /// <summary>
    /// An extractor whose full-frame buffers fit frames up to <paramref name="maxWidth"/>×<paramref name="maxHeight"/>.
    /// With <paramref name="simd"/> (the default) the per-pixel passes use <c>Vector128</c> when the
    /// hardware accelerates it; the output is bit-identical to <see cref="Scalar"/>.
    /// </summary>
    public CentroidExtractor(int maxWidth = 1280, int maxHeight = 800, bool simd = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxHeight, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((long)maxWidth * maxHeight, int.MaxValue / 2, nameof(maxWidth));
        MaxWidth = maxWidth;
        MaxHeight = maxHeight;
        UseSimd = simd && Vector128.IsHardwareAccelerated;
        _bg = new BackgroundGrid { Simd = UseSimd };
        int n = maxWidth * maxHeight;
        _input = new float[n];
        _work = new float[n];
        _filtered = new float[n];
        _mask = new ulong[((maxWidth + 63) / 64) * maxHeight];
        _thr = new float[maxWidth];
        _regions = new RunRegions(Math.Max(n / PixelsPerRun, 1024));
        int centroids = Math.Max(n / PixelsPerCentroid, 1024);
        _centroids = new Centroid[centroids];
        _sorted = new Centroid[centroids];
        _keys = new MassKey[centroids];
        _keysScratch = new MassKey[centroids];
        _blur = new GaussianBlur(maxWidth, RingSigma, UseSimd);
    }

    /// <summary>The step-7 scalar reference port: every per-pixel pass scalar.</summary>
    public static CentroidExtractor Scalar(int maxWidth = 1280, int maxHeight = 800) => new(maxWidth, maxHeight, simd: false);

    /// <summary>True when the per-pixel passes run the <c>Vector128</c> kernels.</summary>
    public bool UseSimd { get; }

    public int MaxWidth { get; }

    public int MaxHeight { get; }

    /// <summary>The message of the last <see cref="CentroidExtractionStatus.InvalidInput"/> (Rust's error text).</summary>
    public string? LastError { get; private set; }

    // ── CCL path ──

    /// <summary>
    /// <c>extract_from_raw</c> on a row-major f32 image of length <c>width·height</c>. Writes the
    /// brightest <c>min(stats.Count, output.Length)</c> centroids into <paramref name="output"/>.
    /// </summary>
    public CentroidExtractionStatus ExtractFromRaw(ReadOnlySpan<float> pixels, int width, int height, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        stats = default;
        if (ExtractionMath.CheckPixelLen(pixels.Length, width, height) is string err) return Fail(err);
        CentroidExtractionStatus st = RunCcl(pixels, width, height, config, out stats);
        if (st == CentroidExtractionStatus.Ok) CopyOut(stats.Count, output);
        return st;
    }

    /// <summary>The CCL path on u8 luma rows <paramref name="stride"/> bytes apart (converted with <c>v as f32</c>, as the tetra3rs Python binding does).</summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<byte> luma, int width, int height, int stride, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        stats = default;
        if (LoadLuma(luma, width, height, stride) is string err) return Fail(err);
        CentroidExtractionStatus st = RunCcl(_input.AsSpan(0, width * height), width, height, config, out stats);
        if (st == CentroidExtractionStatus.Ok) CopyOut(stats.Count, output);
        return st;
    }

    /// <summary>Allocating form of the f32 CCL entry; throws <see cref="Tetra3Exception"/> on invalid input.</summary>
    public ExtractionResult ExtractFromRaw(ReadOnlySpan<float> pixels, int width, int height, CentroidExtractionConfig config)
    {
        CentroidExtractionStatus st = ExtractFromRaw(pixels, width, height, config, [], out CentroidExtractionStats stats);
        return ToResult(st, stats);
    }

    /// <summary>Allocating form of the u8 CCL entry; throws <see cref="Tetra3Exception"/> on invalid input.</summary>
    public ExtractionResult Extract(ReadOnlySpan<byte> luma, int width, int height, int stride, CentroidExtractionConfig config)
    {
        CentroidExtractionStatus st = Extract(luma, width, height, stride, config, [], out CentroidExtractionStats stats);
        return ToResult(st, stats);
    }

    // ── Fast path ──

    /// <summary><c>extract_centroids_fast</c> on a row-major f32 image of length <c>width·height</c>.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<float> pixels, int width, int height, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        stats = default;
        if (ExtractionMath.CheckPixelLen(pixels.Length, width, height) is string err) return Fail(err);
        CentroidExtractionStatus st = RunFast(pixels, width, height, config, out stats);
        if (st == CentroidExtractionStatus.Ok) CopyOut(stats.Count, output);
        return st;
    }

    /// <summary>The fast path on u8 luma rows <paramref name="stride"/> bytes apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<byte> luma, int width, int height, int stride, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        stats = default;
        if (LoadLuma(luma, width, height, stride) is string err) return Fail(err);
        CentroidExtractionStatus st = RunFast(_input.AsSpan(0, width * height), width, height, config, out stats);
        if (st == CentroidExtractionStatus.Ok) CopyOut(stats.Count, output);
        return st;
    }

    /// <summary>Allocating form of the f32 fast entry; throws <see cref="Tetra3Exception"/> on invalid input.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<float> pixels, int width, int height, FastCentroidConfig config)
    {
        CentroidExtractionStatus st = ExtractFast(pixels, width, height, config, [], out CentroidExtractionStats stats);
        return ToResult(st, stats);
    }

    /// <summary>Allocating form of the u8 fast entry; throws <see cref="Tetra3Exception"/> on invalid input.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<byte> luma, int width, int height, int stride, FastCentroidConfig config)
    {
        CentroidExtractionStatus st = ExtractFast(luma, width, height, stride, config, [], out CentroidExtractionStats stats);
        return ToResult(st, stats);
    }

    // ── One-shot entries (allocating) ──

    /// <summary>
    /// <c>extract_centroids</c>: the connected-component path on a row-major f32 image of length
    /// <c>width·height</c>, with a fresh extractor sized for the frame. Allocates; a frame loop keeps
    /// one <see cref="CentroidExtractor"/> instead.
    /// </summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroids(ReadOnlySpan<float> image, int width, int height, CentroidExtractionConfig config) =>
        new CentroidExtractor(Math.Max(width, 1), Math.Max(height, 1)).ExtractFromRaw(image, width, height, config);

    /// <summary><c>extract_centroids</c> on a row-major u8 image of length <c>width·height</c>.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroids(ReadOnlySpan<byte> image, int width, int height, CentroidExtractionConfig config) =>
        new CentroidExtractor(Math.Max(width, 1), Math.Max(height, 1)).Extract(image, width, height, width, config);

    /// <summary><c>extract_centroids_fast</c>: the single-pass path on a row-major f32 image.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroidsFast(ReadOnlySpan<float> image, int width, int height, FastCentroidConfig config) =>
        new CentroidExtractor(Math.Max(width, 1), Math.Max(height, 1)).ExtractFast(image, width, height, config);

    /// <summary><c>extract_centroids_fast</c> on a row-major u8 image.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroidsFast(ReadOnlySpan<byte> image, int width, int height, FastCentroidConfig config) =>
        new CentroidExtractor(Math.Max(width, 1), Math.Max(height, 1)).ExtractFast(image, width, height, width, config);

    // ── shared plumbing ──

    private bool EnsureCapacity(int w, int h) => w <= MaxWidth && h <= MaxHeight;

    private CentroidExtractionStatus Fail(string message)
    {
        LastError = message;
        return CentroidExtractionStatus.InvalidInput;
    }

    private static string RustFloat(float v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Validate u8 luma geometry and convert it into the f32 input buffer; returns an error message or null.</summary>
    private string? LoadLuma(ReadOnlySpan<byte> luma, int width, int height, int stride)
    {
        if (width < 0 || height < 0) return $"image dimensions {width}x{height} are negative";
        if (stride < width) return $"stride {stride} is less than the width {width}";
        long needed = width == 0 || height == 0 ? 0 : ((long)(height - 1) * stride) + width;
        if (luma.Length < needed) return $"luma buffer ({luma.Length} bytes) is shorter than {width}x{height} at stride {stride} ({needed} bytes)";
        if (!EnsureCapacity(width, height)) return $"frame {width}x{height} exceeds the extractor's {MaxWidth}x{MaxHeight} buffers";
        for (int r = 0; r < height; r++)
        {
            ReadOnlySpan<byte> src = luma.Slice(r * stride, width);
            Span<float> dst = _input.AsSpan(r * width, width);
            int c = 0;
            if (UseSimd)
            {
                // u8 → i32 → f32 is exact (0..255), so the lanes equal the scalar casts.
                ref byte s0 = ref MemoryMarshal.GetReference(src);
                ref float d0 = ref MemoryMarshal.GetReference(dst);
                for (; c + 16 <= width; c += 16)
                {
                    Vector128<byte> b = Vector128.LoadUnsafe(ref s0, (nuint)c);
                    (Vector128<ushort> lo, Vector128<ushort> hi) = Vector128.Widen(b);
                    (Vector128<uint> a0, Vector128<uint> a1) = Vector128.Widen(lo);
                    (Vector128<uint> a2, Vector128<uint> a3) = Vector128.Widen(hi);
                    Vector128.ConvertToSingle(a0.AsInt32()).StoreUnsafe(ref d0, (nuint)c);
                    Vector128.ConvertToSingle(a1.AsInt32()).StoreUnsafe(ref d0, (nuint)(c + 4));
                    Vector128.ConvertToSingle(a2.AsInt32()).StoreUnsafe(ref d0, (nuint)(c + 8));
                    Vector128.ConvertToSingle(a3.AsInt32()).StoreUnsafe(ref d0, (nuint)(c + 12));
                }
            }
            for (; c < width; c++) dst[c] = src[c];
        }
        return null;
    }

    private void AppendCentroid(ref int n, in Centroid c)
    {
        if (n == _centroids.Length) Array.Resize(ref _centroids, _centroids.Length * 2);
        _centroids[n++] = c;
    }

    /// <summary>
    /// Sort the first <paramref name="n"/> centroids brightest-first (descending mass, missing mass
    /// as 0, ties by original index) into <see cref="_sorted"/> and truncate to the maximum.
    /// Returns the count kept (Rust <c>sort_and_truncate_by_mass</c>).
    /// </summary>
    private int SortAndTruncateByMass(int n, int? maxCentroids)
    {
        if (_keys.Length < n)
        {
            _keys = new MassKey[Math.Max(n, _keys.Length * 2)];
            _keysScratch = new MassKey[_keys.Length];
        }
        Span<MassKey> keys = _keys.AsSpan(0, n);
        for (int i = 0; i < n; i++) keys[i] = new MassKey(_centroids[i].Mass ?? 0.0f, i);
        StableSort.Sort(keys, _keysScratch, default(MassDescThenIndex));
        int count = maxCentroids is int max ? Math.Min(n, Math.Max(max, 0)) : n;
        if (_sorted.Length < count) _sorted = new Centroid[Math.Max(count, _sorted.Length * 2)];
        for (int i = 0; i < count; i++) _sorted[i] = _centroids[keys[i].Index];
        return count;
    }

    private void CopyOut(int count, Span<Centroid> output)
    {
        int m = Math.Min(count, output.Length);
        _sorted.AsSpan(0, m).CopyTo(output);
    }

    private ExtractionResult ToResult(CentroidExtractionStatus st, in CentroidExtractionStats stats)
    {
        if (st != CentroidExtractionStatus.Ok) throw Tetra3Exception.InvalidInput(LastError ?? "invalid input");
        return new ExtractionResult(_sorted.AsSpan(0, stats.Count).ToArray(), stats);
    }

    private readonly record struct MassKey(float Mass, int Index);

    /// <summary><c>b.mass.total_cmp(a.mass).then(a.idx.cmp(b.idx))</c>: a strict total order.</summary>
    private readonly struct MassDescThenIndex : IComparer<MassKey>
    {
        public int Compare(MassKey x, MassKey y)
        {
            int c = RustMath.TotalCmp(y.Mass, x.Mass);
            return c != 0 ? c : x.Index.CompareTo(y.Index);
        }
    }
}
