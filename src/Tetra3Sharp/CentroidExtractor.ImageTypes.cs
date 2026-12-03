// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

namespace Tetra3Sharp;

/// <summary>
/// Image input types beyond u8 luma and f32: the 2-D dtypes the tetra3rs Python binding accepts
/// (u16, i16, f64, plus f32 at a stride; each converted with <c>v as f32</c>) and the colour images of
/// Rust <c>extract_centroids_from_image</c> (<c>to_grayscale_f32_into</c>).
/// </summary>
/// <remarks>
/// <para>Every entry converts the frame into the extractor's f32 input buffer and then runs the
/// unchanged CCL or fast pipeline, so the result is that of <see cref="ExtractFromRaw(ReadOnlySpan{float}, int, int, CentroidExtractionConfig, Span{Centroid}, out CentroidExtractionStats)"/>
/// on the converted image. Strides count elements of the span (channel values for colour images).</para>
/// <para>Grey conversion (Rust <c>to_grayscale_f32_into</c>, alpha always dropped):</para>
/// <list type="bullet">
/// <item>u8 RGB(A): the <c>image</c> crate's <c>to_luma8</c> as of <c>image</c> 0.25.0–0.25.6
/// (<c>rgb_to_luma</c>): <c>(2126·r + 7152·g + 722·b) / 10000</c> in u32 with truncating division, then
/// <c>as f32</c>.</item>
/// <item>u16 and f32 RGB(A): <c>0.2126·r + 0.7152·g + 0.0722·b</c> in f32, each product rounded,
/// summed left to right (no fused multiply-add).</item>
/// <item>Grey + alpha: the grey channel <c>as f32</c> (Rust <c>LumaA8</c> / <c>LumaA16</c>).</item>
/// </list>
/// <para>C# differences: Rust takes an <c>image::DynamicImage</c>; here the pixel type and
/// <see cref="ColorLayout"/> select the arm. f32 grey + alpha has no <c>DynamicImage</c> variant and
/// follows the 8- and 16-bit rule. i16 and f64 are binding dtypes, not <c>DynamicImage</c> ones.
/// tetra3 asks for <c>image</c> "0.25"; from 0.25.7 <c>to_luma8</c> converts through a colour-managed
/// f32 path (luminance weights derived from the sRGB primaries, rounded rather than truncated), so a
/// Rust build that resolves a newer 0.25 can differ from this rule by one grey level on u8 colour
/// input. The integer rule is kept because it is exact and reproducible.</para>
/// </remarks>
public sealed partial class CentroidExtractor
{
    // ── CCL path, greyscale ──

    /// <summary>The CCL path on u16 grey rows <paramref name="stride"/> elements apart (<c>v as f32</c>).</summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<ushort> image, int width, int height, int stride, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return CclFromInput(Load(image, width, height, stride, 1, default(GreyU16)), width, height, config, output, out stats);
    }

    /// <summary>The CCL path on i16 grey rows <paramref name="stride"/> elements apart (<c>v as f32</c>).</summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<short> image, int width, int height, int stride, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return CclFromInput(Load(image, width, height, stride, 1, default(GreyI16)), width, height, config, output, out stats);
    }

    /// <summary>The CCL path on f32 grey rows <paramref name="stride"/> elements apart (copied into the input buffer).</summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<float> image, int width, int height, int stride, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return CclFromInput(Load(image, width, height, stride, 1, default(GreyF32)), width, height, config, output, out stats);
    }

    /// <summary>The CCL path on f64 grey rows <paramref name="stride"/> elements apart (<c>v as f32</c>, round to nearest).</summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<double> image, int width, int height, int stride, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return CclFromInput(Load(image, width, height, stride, 1, default(GreyF64)), width, height, config, output, out stats);
    }

    // ── CCL path, colour ──

    /// <summary>The CCL path on interleaved u8 pixels (<paramref name="layout"/>), rows <paramref name="stride"/> bytes apart.</summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<byte> image, int width, int height, int stride, ColorLayout layout, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return CclFromInput(LoadColor(image, width, height, stride, layout), width, height, config, output, out stats);
    }

    /// <summary>The CCL path on interleaved u16 pixels (<paramref name="layout"/>), rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<ushort> image, int width, int height, int stride, ColorLayout layout, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return CclFromInput(LoadColor(image, width, height, stride, layout), width, height, config, output, out stats);
    }

    /// <summary>The CCL path on interleaved f32 pixels (<paramref name="layout"/>), rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<float> image, int width, int height, int stride, ColorLayout layout, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return CclFromInput(LoadColor(image, width, height, stride, layout), width, height, config, output, out stats);
    }

    // ── Fast path, greyscale ──

    /// <summary>The fast path on u16 grey rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<ushort> image, int width, int height, int stride, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return FastFromInput(Load(image, width, height, stride, 1, default(GreyU16)), width, height, config, output, out stats);
    }

    /// <summary>The fast path on i16 grey rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<short> image, int width, int height, int stride, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return FastFromInput(Load(image, width, height, stride, 1, default(GreyI16)), width, height, config, output, out stats);
    }

    /// <summary>The fast path on f32 grey rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<float> image, int width, int height, int stride, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return FastFromInput(Load(image, width, height, stride, 1, default(GreyF32)), width, height, config, output, out stats);
    }

    /// <summary>The fast path on f64 grey rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<double> image, int width, int height, int stride, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return FastFromInput(Load(image, width, height, stride, 1, default(GreyF64)), width, height, config, output, out stats);
    }

    // ── Fast path, colour ──

    /// <summary>The fast path on interleaved u8 pixels (<paramref name="layout"/>), rows <paramref name="stride"/> bytes apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<byte> image, int width, int height, int stride, ColorLayout layout, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return FastFromInput(LoadColor(image, width, height, stride, layout), width, height, config, output, out stats);
    }

    /// <summary>The fast path on interleaved u16 pixels (<paramref name="layout"/>), rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<ushort> image, int width, int height, int stride, ColorLayout layout, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return FastFromInput(LoadColor(image, width, height, stride, layout), width, height, config, output, out stats);
    }

    /// <summary>The fast path on interleaved f32 pixels (<paramref name="layout"/>), rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<float> image, int width, int height, int stride, ColorLayout layout, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return FastFromInput(LoadColor(image, width, height, stride, layout), width, height, config, output, out stats);
    }

    // ── Allocating forms (throw Tetra3Exception on invalid input) ──

    /// <summary>Allocating form of the u16 CCL entry.</summary>
    public ExtractionResult Extract(ReadOnlySpan<ushort> image, int width, int height, int stride, CentroidExtractionConfig config) =>
        ToResult(Extract(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the i16 CCL entry.</summary>
    public ExtractionResult Extract(ReadOnlySpan<short> image, int width, int height, int stride, CentroidExtractionConfig config) =>
        ToResult(Extract(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the strided f32 CCL entry.</summary>
    public ExtractionResult Extract(ReadOnlySpan<float> image, int width, int height, int stride, CentroidExtractionConfig config) =>
        ToResult(Extract(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the f64 CCL entry.</summary>
    public ExtractionResult Extract(ReadOnlySpan<double> image, int width, int height, int stride, CentroidExtractionConfig config) =>
        ToResult(Extract(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the u8 colour CCL entry.</summary>
    public ExtractionResult Extract(ReadOnlySpan<byte> image, int width, int height, int stride, ColorLayout layout, CentroidExtractionConfig config) =>
        ToResult(Extract(image, width, height, stride, layout, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the u16 colour CCL entry.</summary>
    public ExtractionResult Extract(ReadOnlySpan<ushort> image, int width, int height, int stride, ColorLayout layout, CentroidExtractionConfig config) =>
        ToResult(Extract(image, width, height, stride, layout, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the f32 colour CCL entry.</summary>
    public ExtractionResult Extract(ReadOnlySpan<float> image, int width, int height, int stride, ColorLayout layout, CentroidExtractionConfig config) =>
        ToResult(Extract(image, width, height, stride, layout, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the u16 fast entry.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<ushort> image, int width, int height, int stride, FastCentroidConfig config) =>
        ToResult(ExtractFast(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the i16 fast entry.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<short> image, int width, int height, int stride, FastCentroidConfig config) =>
        ToResult(ExtractFast(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the strided f32 fast entry.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<float> image, int width, int height, int stride, FastCentroidConfig config) =>
        ToResult(ExtractFast(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the f64 fast entry.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<double> image, int width, int height, int stride, FastCentroidConfig config) =>
        ToResult(ExtractFast(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the u8 colour fast entry.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<byte> image, int width, int height, int stride, ColorLayout layout, FastCentroidConfig config) =>
        ToResult(ExtractFast(image, width, height, stride, layout, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the u16 colour fast entry.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<ushort> image, int width, int height, int stride, ColorLayout layout, FastCentroidConfig config) =>
        ToResult(ExtractFast(image, width, height, stride, layout, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the f32 colour fast entry.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<float> image, int width, int height, int stride, ColorLayout layout, FastCentroidConfig config) =>
        ToResult(ExtractFast(image, width, height, stride, layout, config, [], out CentroidExtractionStats s), s);

    // ── One-shot entries (allocating; contiguous rows) ──

    /// <summary><c>extract_centroids</c> on a row-major u16 image of length <c>width·height</c>.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroids(ReadOnlySpan<ushort> image, int width, int height, CentroidExtractionConfig config) =>
        ForFrame(width, height).Extract(image, width, height, width, config);

    /// <summary><c>extract_centroids</c> on a row-major i16 image of length <c>width·height</c>.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroids(ReadOnlySpan<short> image, int width, int height, CentroidExtractionConfig config) =>
        ForFrame(width, height).Extract(image, width, height, width, config);

    /// <summary><c>extract_centroids</c> on a row-major f64 image of length <c>width·height</c>.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroids(ReadOnlySpan<double> image, int width, int height, CentroidExtractionConfig config) =>
        ForFrame(width, height).Extract(image, width, height, width, config);

    /// <summary><c>extract_centroids_from_image</c> on interleaved u8 pixels (<c>width·height·channels</c> values).</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroids(ReadOnlySpan<byte> image, int width, int height, ColorLayout layout, CentroidExtractionConfig config) =>
        ForFrame(width, height).Extract(image, width, height, RowLength(width, layout), layout, config);

    /// <summary><c>extract_centroids_from_image</c> on interleaved u16 pixels.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroids(ReadOnlySpan<ushort> image, int width, int height, ColorLayout layout, CentroidExtractionConfig config) =>
        ForFrame(width, height).Extract(image, width, height, RowLength(width, layout), layout, config);

    /// <summary><c>extract_centroids_from_image</c> on interleaved f32 pixels.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroids(ReadOnlySpan<float> image, int width, int height, ColorLayout layout, CentroidExtractionConfig config) =>
        ForFrame(width, height).Extract(image, width, height, RowLength(width, layout), layout, config);

    /// <summary><c>extract_centroids_fast</c> on a row-major u16 image.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroidsFast(ReadOnlySpan<ushort> image, int width, int height, FastCentroidConfig config) =>
        ForFrame(width, height).ExtractFast(image, width, height, width, config);

    /// <summary><c>extract_centroids_fast</c> on a row-major i16 image.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroidsFast(ReadOnlySpan<short> image, int width, int height, FastCentroidConfig config) =>
        ForFrame(width, height).ExtractFast(image, width, height, width, config);

    /// <summary><c>extract_centroids_fast</c> on a row-major f64 image.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroidsFast(ReadOnlySpan<double> image, int width, int height, FastCentroidConfig config) =>
        ForFrame(width, height).ExtractFast(image, width, height, width, config);

    /// <summary><c>extract_centroids_fast</c> on interleaved u8 pixels, converted as <c>extract_centroids_from_image</c> does.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroidsFast(ReadOnlySpan<byte> image, int width, int height, ColorLayout layout, FastCentroidConfig config) =>
        ForFrame(width, height).ExtractFast(image, width, height, RowLength(width, layout), layout, config);

    /// <summary><c>extract_centroids_fast</c> on interleaved u16 pixels.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroidsFast(ReadOnlySpan<ushort> image, int width, int height, ColorLayout layout, FastCentroidConfig config) =>
        ForFrame(width, height).ExtractFast(image, width, height, RowLength(width, layout), layout, config);

    /// <summary><c>extract_centroids_fast</c> on interleaved f32 pixels.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroidsFast(ReadOnlySpan<float> image, int width, int height, ColorLayout layout, FastCentroidConfig config) =>
        ForFrame(width, height).ExtractFast(image, width, height, RowLength(width, layout), layout, config);

    // ── plumbing ──

    private static CentroidExtractor ForFrame(int width, int height) => new(Math.Max(width, 1), Math.Max(height, 1));

    /// <summary>Values per contiguous row (saturating, so a bad width is reported by the loader).</summary>
    private static int RowLength(int width, ColorLayout layout) => (int)Math.Clamp((long)width * (int)layout, int.MinValue, int.MaxValue);

    private CentroidExtractionStatus CclFromInput(string? loadError, int width, int height, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        stats = default;
        if (loadError is not null) return Fail(loadError);
        CentroidExtractionStatus st = RunCcl(_input.AsSpan(0, width * height), width, height, config, out stats);
        if (st == CentroidExtractionStatus.Ok) CopyOut(stats.Count, output);
        return st;
    }

    private CentroidExtractionStatus FastFromInput(string? loadError, int width, int height, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        stats = default;
        if (loadError is not null) return Fail(loadError);
        CentroidExtractionStatus st = RunFast(_input.AsSpan(0, width * height), width, height, config, out stats);
        if (st == CentroidExtractionStatus.Ok) CopyOut(stats.Count, output);
        return st;
    }

    private string? LoadColor(ReadOnlySpan<byte> image, int width, int height, int stride, ColorLayout layout) => layout switch
    {
        ColorLayout.Rgb or ColorLayout.Rgba => Load(image, width, height, stride, (int)layout, new RgbU8((int)layout)),
        ColorLayout.LumaAlpha => Load(image, width, height, stride, 2, default(LumaAlphaU8)),
        _ => BadLayout(layout),
    };

    private string? LoadColor(ReadOnlySpan<ushort> image, int width, int height, int stride, ColorLayout layout) => layout switch
    {
        ColorLayout.Rgb or ColorLayout.Rgba => Load(image, width, height, stride, (int)layout, new RgbU16((int)layout)),
        ColorLayout.LumaAlpha => Load(image, width, height, stride, 2, default(LumaAlphaU16)),
        _ => BadLayout(layout),
    };

    private string? LoadColor(ReadOnlySpan<float> image, int width, int height, int stride, ColorLayout layout) => layout switch
    {
        ColorLayout.Rgb or ColorLayout.Rgba => Load(image, width, height, stride, (int)layout, new RgbF32((int)layout)),
        ColorLayout.LumaAlpha => Load(image, width, height, stride, 2, default(LumaAlphaF32)),
        _ => BadLayout(layout),
    };

    private static string BadLayout(ColorLayout layout) => $"unsupported colour layout {(int)layout}";

    /// <summary>
    /// Validate the geometry of an image of <paramref name="channels"/> values per pixel, rows
    /// <paramref name="stride"/> values apart, and convert it row by row into the f32 input buffer.
    /// Returns an error message or null.
    /// </summary>
    private string? Load<T, TConv>(ReadOnlySpan<T> image, int width, int height, int stride, int channels, TConv conv)
        where TConv : struct, IRowConverter<T>
    {
        if (width < 0 || height < 0) return $"image dimensions {width}x{height} are negative";
        long rowLen = (long)width * channels;
        if (stride < rowLen) return $"stride {stride} is less than the row length {rowLen} ({width} pixels x {channels} values)";
        long needed = width == 0 || height == 0 ? 0 : ((long)(height - 1) * stride) + rowLen;
        if (image.Length < needed) return $"image buffer ({image.Length} values) is shorter than {width}x{height} at stride {stride} ({needed} values)";
        if (!EnsureCapacity(width, height)) return $"frame {width}x{height} exceeds the extractor's {MaxWidth}x{MaxHeight} buffers";
        int len = (int)rowLen;
        for (int r = 0; r < height; r++)
        {
            conv.Convert(image.Slice(r * stride, len), _input.AsSpan(r * width, width));
        }
        return null;
    }

    /// <summary>One row of pixels to f32 grey (<paramref name="dst"/> has the image width).</summary>
    private interface IRowConverter<T>
    {
        void Convert(ReadOnlySpan<T> src, Span<float> dst);
    }

    private readonly struct GreyU16 : IRowConverter<ushort>
    {
        public void Convert(ReadOnlySpan<ushort> src, Span<float> dst)
        {
            for (int i = 0; i < dst.Length; i++) dst[i] = src[i];
        }
    }

    private readonly struct GreyI16 : IRowConverter<short>
    {
        public void Convert(ReadOnlySpan<short> src, Span<float> dst)
        {
            for (int i = 0; i < dst.Length; i++) dst[i] = src[i];
        }
    }

    private readonly struct GreyF32 : IRowConverter<float>
    {
        public void Convert(ReadOnlySpan<float> src, Span<float> dst) => src[..dst.Length].CopyTo(dst);
    }

    private readonly struct GreyF64 : IRowConverter<double>
    {
        public void Convert(ReadOnlySpan<double> src, Span<float> dst)
        {
            for (int i = 0; i < dst.Length; i++) dst[i] = (float)src[i];
        }
    }

    private readonly struct LumaAlphaU8 : IRowConverter<byte>
    {
        public void Convert(ReadOnlySpan<byte> src, Span<float> dst)
        {
            for (int i = 0; i < dst.Length; i++) dst[i] = src[2 * i];
        }
    }

    private readonly struct LumaAlphaU16 : IRowConverter<ushort>
    {
        public void Convert(ReadOnlySpan<ushort> src, Span<float> dst)
        {
            for (int i = 0; i < dst.Length; i++) dst[i] = src[2 * i];
        }
    }

    private readonly struct LumaAlphaF32 : IRowConverter<float>
    {
        public void Convert(ReadOnlySpan<float> src, Span<float> dst)
        {
            for (int i = 0; i < dst.Length; i++) dst[i] = src[2 * i];
        }
    }

    /// <summary><c>image</c> 0.25.0–0.25.6 <c>rgb_to_luma::&lt;u8&gt;</c>: u32 weights 2126/7152/722, truncating <c>/ 10000</c>.</summary>
    private readonly struct RgbU8(int channels) : IRowConverter<byte>
    {
        public void Convert(ReadOnlySpan<byte> src, Span<float> dst)
        {
            int ch = channels;
            for (int i = 0, j = 0; i < dst.Length; i++, j += ch)
            {
                uint l = (2126u * src[j]) + (7152u * src[j + 1]) + (722u * src[j + 2]);
                dst[i] = l / 10000u;
            }
        }
    }

    /// <summary>tetra3 <c>0.2126 * r as f32 + 0.7152 * g as f32 + 0.0722 * b as f32</c>.</summary>
    private readonly struct RgbU16(int channels) : IRowConverter<ushort>
    {
        public void Convert(ReadOnlySpan<ushort> src, Span<float> dst)
        {
            int ch = channels;
            for (int i = 0, j = 0; i < dst.Length; i++, j += ch)
            {
                dst[i] = Luma((float)src[j], (float)src[j + 1], (float)src[j + 2]);
            }
        }
    }

    /// <summary>tetra3 <c>0.2126 * r + 0.7152 * g + 0.0722 * b</c> on f32 channels.</summary>
    private readonly struct RgbF32(int channels) : IRowConverter<float>
    {
        public void Convert(ReadOnlySpan<float> src, Span<float> dst)
        {
            int ch = channels;
            for (int i = 0, j = 0; i < dst.Length; i++, j += ch)
            {
                dst[i] = Luma(src[j], src[j + 1], src[j + 2]);
            }
        }
    }

    /// <summary>Rec. 709 luma in f32: three rounded products summed left to right.</summary>
    internal static float Luma(float r, float g, float b) => (0.2126f * r) + (0.7152f * g) + (0.0722f * b);

    /// <summary>Test hook: the grey conversion of one colour row (Rust <c>to_grayscale_f32_into</c>, one row).</summary>
    internal static void ToGrey(ReadOnlySpan<byte> src, ColorLayout layout, Span<float> dst)
    {
        if (layout == ColorLayout.LumaAlpha) default(LumaAlphaU8).Convert(src, dst);
        else new RgbU8((int)layout).Convert(src, dst);
    }

    /// <inheritdoc cref="ToGrey(ReadOnlySpan{byte}, ColorLayout, Span{float})"/>
    internal static void ToGrey(ReadOnlySpan<ushort> src, ColorLayout layout, Span<float> dst)
    {
        if (layout == ColorLayout.LumaAlpha) default(LumaAlphaU16).Convert(src, dst);
        else new RgbU16((int)layout).Convert(src, dst);
    }

    /// <inheritdoc cref="ToGrey(ReadOnlySpan{byte}, ColorLayout, Span{float})"/>
    internal static void ToGrey(ReadOnlySpan<float> src, ColorLayout layout, Span<float> dst)
    {
        if (layout == ColorLayout.LumaAlpha) default(LumaAlphaF32).Convert(src, dst);
        else new RgbF32((int)layout).Convert(src, dst);
    }
}
