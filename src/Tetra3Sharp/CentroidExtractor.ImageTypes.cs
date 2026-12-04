namespace Tetra3Sharp;

/// <summary>
/// Image input types beyond byte and float greyscale: <see cref="ushort"/>, <see cref="short"/>
/// and <see cref="double"/> greyscale, float greyscale at a stride (each value converted to float),
/// and interleaved colour or grey + alpha images of byte, ushort or float channels.
/// </summary>
/// <remarks>
/// <para>Every entry converts the frame into the extractor's float input buffer and then runs the
/// unchanged CCL or fast pipeline, so the result is that of <see cref="ExtractFromRaw(ReadOnlySpan{float}, int, int, CentroidExtractionConfig, Span{Centroid}, out CentroidExtractionStats)"/>
/// on the converted image. Strides count elements of the span (channel values for colour images).</para>
/// <para>Grey conversion (alpha always dropped; the pixel type and <see cref="ColorLayout"/> select
/// the rule), bit-identical to tetra3rs's conversion of the same images:</para>
/// <list type="bullet">
/// <item>byte RGB(A): channels scaled to [0, 1] in float, weighted with the BT.709 luminance
/// coefficients, then scaled back to a whole grey level (rounded half away from zero). The
/// multiply-accumulate is fused on Arm64 and separate elsewhere. See
/// <see cref="CentroidExtraction.RgbToGrey"/>.</item>
/// <item>ushort and float RGB(A): <c>0.2126·r + 0.7152·g + 0.0722·b</c> in float, each product rounded,
/// summed left to right (no fused multiply-add).</item>
/// <item>Grey + alpha: the grey channel converted to float.</item>
/// </list>
/// </remarks>
public sealed partial class CentroidExtractor
{
    // ── CCL path, greyscale ──

    /// <summary>The CCL path on ushort grey rows <paramref name="stride"/> elements apart (each value converted to float).</summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<ushort> image, int width, int height, int stride, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return CclFromInput(Load(image, width, height, stride, 1, default(GreyUInt16)), width, height, config, output, out stats);
    }

    /// <summary>The CCL path on short grey rows <paramref name="stride"/> elements apart (each value converted to float).</summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<short> image, int width, int height, int stride, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return CclFromInput(Load(image, width, height, stride, 1, default(GreyInt16)), width, height, config, output, out stats);
    }

    /// <summary>The CCL path on float grey rows <paramref name="stride"/> elements apart (copied into the input buffer).</summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<float> image, int width, int height, int stride, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return CclFromInput(Load(image, width, height, stride, 1, default(GreySingle)), width, height, config, output, out stats);
    }

    /// <summary>The CCL path on double grey rows <paramref name="stride"/> elements apart (each value rounded to the nearest float).</summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<double> image, int width, int height, int stride, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return CclFromInput(Load(image, width, height, stride, 1, default(GreyDouble)), width, height, config, output, out stats);
    }

    // ── CCL path, colour ──

    /// <summary>The CCL path on interleaved byte pixels (<paramref name="layout"/>), rows <paramref name="stride"/> bytes apart.</summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<byte> image, int width, int height, int stride, ColorLayout layout, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return CclFromInput(LoadColor(image, width, height, stride, layout), width, height, config, output, out stats);
    }

    /// <summary>The CCL path on interleaved ushort pixels (<paramref name="layout"/>), rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<ushort> image, int width, int height, int stride, ColorLayout layout, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return CclFromInput(LoadColor(image, width, height, stride, layout), width, height, config, output, out stats);
    }

    /// <summary>The CCL path on interleaved float pixels (<paramref name="layout"/>), rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<float> image, int width, int height, int stride, ColorLayout layout, CentroidExtractionConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return CclFromInput(LoadColor(image, width, height, stride, layout), width, height, config, output, out stats);
    }

    // ── Fast path, greyscale ──

    /// <summary>The fast path on ushort grey rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<ushort> image, int width, int height, int stride, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return FastFromInput(Load(image, width, height, stride, 1, default(GreyUInt16)), width, height, config, output, out stats);
    }

    /// <summary>The fast path on short grey rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<short> image, int width, int height, int stride, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return FastFromInput(Load(image, width, height, stride, 1, default(GreyInt16)), width, height, config, output, out stats);
    }

    /// <summary>The fast path on float grey rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<float> image, int width, int height, int stride, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return FastFromInput(Load(image, width, height, stride, 1, default(GreySingle)), width, height, config, output, out stats);
    }

    /// <summary>The fast path on double grey rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<double> image, int width, int height, int stride, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return FastFromInput(Load(image, width, height, stride, 1, default(GreyDouble)), width, height, config, output, out stats);
    }

    // ── Fast path, colour ──

    /// <summary>The fast path on interleaved byte pixels (<paramref name="layout"/>), rows <paramref name="stride"/> bytes apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<byte> image, int width, int height, int stride, ColorLayout layout, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return FastFromInput(LoadColor(image, width, height, stride, layout), width, height, config, output, out stats);
    }

    /// <summary>The fast path on interleaved ushort pixels (<paramref name="layout"/>), rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<ushort> image, int width, int height, int stride, ColorLayout layout, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return FastFromInput(LoadColor(image, width, height, stride, layout), width, height, config, output, out stats);
    }

    /// <summary>The fast path on interleaved float pixels (<paramref name="layout"/>), rows <paramref name="stride"/> elements apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<float> image, int width, int height, int stride, ColorLayout layout, FastCentroidConfig config, Span<Centroid> output, out CentroidExtractionStats stats)
    {
        ArgumentNullException.ThrowIfNull(config);
        return FastFromInput(LoadColor(image, width, height, stride, layout), width, height, config, output, out stats);
    }

    // ── Allocating forms (throw Tetra3Exception on invalid input) ──

    /// <summary>Allocating form of the ushort CCL entry.</summary>
    public ExtractionResult Extract(ReadOnlySpan<ushort> image, int width, int height, int stride, CentroidExtractionConfig config) =>
        ToResult(Extract(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the short CCL entry.</summary>
    public ExtractionResult Extract(ReadOnlySpan<short> image, int width, int height, int stride, CentroidExtractionConfig config) =>
        ToResult(Extract(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the strided float CCL entry.</summary>
    public ExtractionResult Extract(ReadOnlySpan<float> image, int width, int height, int stride, CentroidExtractionConfig config) =>
        ToResult(Extract(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the double CCL entry.</summary>
    public ExtractionResult Extract(ReadOnlySpan<double> image, int width, int height, int stride, CentroidExtractionConfig config) =>
        ToResult(Extract(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the byte colour CCL entry.</summary>
    public ExtractionResult Extract(ReadOnlySpan<byte> image, int width, int height, int stride, ColorLayout layout, CentroidExtractionConfig config) =>
        ToResult(Extract(image, width, height, stride, layout, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the ushort colour CCL entry.</summary>
    public ExtractionResult Extract(ReadOnlySpan<ushort> image, int width, int height, int stride, ColorLayout layout, CentroidExtractionConfig config) =>
        ToResult(Extract(image, width, height, stride, layout, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the float colour CCL entry.</summary>
    public ExtractionResult Extract(ReadOnlySpan<float> image, int width, int height, int stride, ColorLayout layout, CentroidExtractionConfig config) =>
        ToResult(Extract(image, width, height, stride, layout, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the ushort fast entry.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<ushort> image, int width, int height, int stride, FastCentroidConfig config) =>
        ToResult(ExtractFast(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the short fast entry.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<short> image, int width, int height, int stride, FastCentroidConfig config) =>
        ToResult(ExtractFast(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the strided float fast entry.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<float> image, int width, int height, int stride, FastCentroidConfig config) =>
        ToResult(ExtractFast(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the double fast entry.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<double> image, int width, int height, int stride, FastCentroidConfig config) =>
        ToResult(ExtractFast(image, width, height, stride, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the byte colour fast entry.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<byte> image, int width, int height, int stride, ColorLayout layout, FastCentroidConfig config) =>
        ToResult(ExtractFast(image, width, height, stride, layout, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the ushort colour fast entry.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<ushort> image, int width, int height, int stride, ColorLayout layout, FastCentroidConfig config) =>
        ToResult(ExtractFast(image, width, height, stride, layout, config, [], out CentroidExtractionStats s), s);

    /// <summary>Allocating form of the float colour fast entry.</summary>
    public ExtractionResult ExtractFast(ReadOnlySpan<float> image, int width, int height, int stride, ColorLayout layout, FastCentroidConfig config) =>
        ToResult(ExtractFast(image, width, height, stride, layout, config, [], out CentroidExtractionStats s), s);

    // ── One-shot entries (allocating; contiguous rows) ──

    /// <summary>Extract centroids from a row-major ushort image of length <c>width·height</c>.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroids(ReadOnlySpan<ushort> image, int width, int height, CentroidExtractionConfig config) =>
        ForFrame(width, height).Extract(image, width, height, width, config);

    /// <summary>Extract centroids from a row-major short image of length <c>width·height</c>.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroids(ReadOnlySpan<short> image, int width, int height, CentroidExtractionConfig config) =>
        ForFrame(width, height).Extract(image, width, height, width, config);

    /// <summary>Extract centroids from a row-major double image of length <c>width·height</c>.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroids(ReadOnlySpan<double> image, int width, int height, CentroidExtractionConfig config) =>
        ForFrame(width, height).Extract(image, width, height, width, config);

    /// <summary>Extract centroids from interleaved byte pixels (<c>width·height·channels</c> values).</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroids(ReadOnlySpan<byte> image, int width, int height, ColorLayout layout, CentroidExtractionConfig config) =>
        ForFrame(width, height).Extract(image, width, height, RowLength(width, layout), layout, config);

    /// <summary>Extract centroids from interleaved ushort pixels.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroids(ReadOnlySpan<ushort> image, int width, int height, ColorLayout layout, CentroidExtractionConfig config) =>
        ForFrame(width, height).Extract(image, width, height, RowLength(width, layout), layout, config);

    /// <summary>Extract centroids from interleaved float pixels.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroids(ReadOnlySpan<float> image, int width, int height, ColorLayout layout, CentroidExtractionConfig config) =>
        ForFrame(width, height).Extract(image, width, height, RowLength(width, layout), layout, config);

    /// <summary>Extract centroids with the fast path from a row-major ushort image.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroidsFast(ReadOnlySpan<ushort> image, int width, int height, FastCentroidConfig config) =>
        ForFrame(width, height).ExtractFast(image, width, height, width, config);

    /// <summary>Extract centroids with the fast path from a row-major short image.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroidsFast(ReadOnlySpan<short> image, int width, int height, FastCentroidConfig config) =>
        ForFrame(width, height).ExtractFast(image, width, height, width, config);

    /// <summary>Extract centroids with the fast path from a row-major double image.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroidsFast(ReadOnlySpan<double> image, int width, int height, FastCentroidConfig config) =>
        ForFrame(width, height).ExtractFast(image, width, height, width, config);

    /// <summary>Extract centroids with the fast path from interleaved byte pixels, converted as for the CCL path.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroidsFast(ReadOnlySpan<byte> image, int width, int height, ColorLayout layout, FastCentroidConfig config) =>
        ForFrame(width, height).ExtractFast(image, width, height, RowLength(width, layout), layout, config);

    /// <summary>Extract centroids with the fast path from interleaved ushort pixels.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static ExtractionResult ExtractCentroidsFast(ReadOnlySpan<ushort> image, int width, int height, ColorLayout layout, FastCentroidConfig config) =>
        ForFrame(width, height).ExtractFast(image, width, height, RowLength(width, layout), layout, config);

    /// <summary>Extract centroids with the fast path from interleaved float pixels.</summary>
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
        ColorLayout.Rgb or ColorLayout.Rgba => Load(image, width, height, stride, (int)layout, new RgbByte((int)layout)),
        ColorLayout.LumaAlpha => Load(image, width, height, stride, 2, default(GreyAlphaByte)),
        _ => BadLayout(layout),
    };

    private string? LoadColor(ReadOnlySpan<ushort> image, int width, int height, int stride, ColorLayout layout) => layout switch
    {
        ColorLayout.Rgb or ColorLayout.Rgba => Load(image, width, height, stride, (int)layout, new RgbUInt16((int)layout)),
        ColorLayout.LumaAlpha => Load(image, width, height, stride, 2, default(GreyAlphaUInt16)),
        _ => BadLayout(layout),
    };

    private string? LoadColor(ReadOnlySpan<float> image, int width, int height, int stride, ColorLayout layout) => layout switch
    {
        ColorLayout.Rgb or ColorLayout.Rgba => Load(image, width, height, stride, (int)layout, new RgbSingle((int)layout)),
        ColorLayout.LumaAlpha => Load(image, width, height, stride, 2, default(GreyAlphaSingle)),
        _ => BadLayout(layout),
    };

    private static string BadLayout(ColorLayout layout) => $"unsupported colour layout {(int)layout}";

    /// <summary>
    /// Validate the geometry of an image of <paramref name="channels"/> values per pixel, rows
    /// <paramref name="stride"/> values apart, and convert it row by row into the float input buffer.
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

    /// <summary>One row of pixels to float grey (the destination row has the image width).</summary>
    private interface IRowConverter<T>
    {
        void Convert(ReadOnlySpan<T> src, Span<float> dst);
    }

    private readonly struct GreyUInt16 : IRowConverter<ushort>
    {
        public void Convert(ReadOnlySpan<ushort> src, Span<float> dst)
        {
            for (int i = 0; i < dst.Length; i++) dst[i] = src[i];
        }
    }

    private readonly struct GreyInt16 : IRowConverter<short>
    {
        public void Convert(ReadOnlySpan<short> src, Span<float> dst)
        {
            for (int i = 0; i < dst.Length; i++) dst[i] = src[i];
        }
    }

    private readonly struct GreySingle : IRowConverter<float>
    {
        public void Convert(ReadOnlySpan<float> src, Span<float> dst) => src[..dst.Length].CopyTo(dst);
    }

    private readonly struct GreyDouble : IRowConverter<double>
    {
        public void Convert(ReadOnlySpan<double> src, Span<float> dst)
        {
            for (int i = 0; i < dst.Length; i++) dst[i] = (float)src[i];
        }
    }

    private readonly struct GreyAlphaByte : IRowConverter<byte>
    {
        public void Convert(ReadOnlySpan<byte> src, Span<float> dst)
        {
            for (int i = 0; i < dst.Length; i++) dst[i] = src[2 * i];
        }
    }

    private readonly struct GreyAlphaUInt16 : IRowConverter<ushort>
    {
        public void Convert(ReadOnlySpan<ushort> src, Span<float> dst)
        {
            for (int i = 0; i < dst.Length; i++) dst[i] = src[2 * i];
        }
    }

    private readonly struct GreyAlphaSingle : IRowConverter<float>
    {
        public void Convert(ReadOnlySpan<float> src, Span<float> dst)
        {
            for (int i = 0; i < dst.Length; i++) dst[i] = src[2 * i];
        }
    }

    /// <summary>Byte RGB(A) to grey (<see cref="CentroidExtraction.RgbToGrey"/>).</summary>
    private readonly struct RgbByte(int channels) : IRowConverter<byte>
    {
        public void Convert(ReadOnlySpan<byte> src, Span<float> dst)
        {
            int ch = channels;
            for (int i = 0, j = 0; i < dst.Length; i++, j += ch)
            {
                dst[i] = CentroidExtraction.RgbToGrey.Luma(src[j], src[j + 1], src[j + 2]);
            }
        }
    }

    /// <summary>ushort RGB(A) to grey: <see cref="Luma"/> on the channels converted to float.</summary>
    private readonly struct RgbUInt16(int channels) : IRowConverter<ushort>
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

    /// <summary>float RGB(A) to grey with <see cref="Luma"/>.</summary>
    private readonly struct RgbSingle(int channels) : IRowConverter<float>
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

    /// <summary>Rec. 709 luma in float: three rounded products summed left to right.</summary>
    internal static float Luma(float r, float g, float b) => (0.2126f * r) + (0.7152f * g) + (0.0722f * b);

    /// <summary>Test hook: the grey conversion of one colour row.</summary>
    internal static void ToGrey(ReadOnlySpan<byte> src, ColorLayout layout, Span<float> dst)
    {
        if (layout == ColorLayout.LumaAlpha) default(GreyAlphaByte).Convert(src, dst);
        else new RgbByte((int)layout).Convert(src, dst);
    }

    /// <inheritdoc cref="ToGrey(ReadOnlySpan{byte}, ColorLayout, Span{float})"/>
    internal static void ToGrey(ReadOnlySpan<ushort> src, ColorLayout layout, Span<float> dst)
    {
        if (layout == ColorLayout.LumaAlpha) default(GreyAlphaUInt16).Convert(src, dst);
        else new RgbUInt16((int)layout).Convert(src, dst);
    }

    /// <inheritdoc cref="ToGrey(ReadOnlySpan{byte}, ColorLayout, Span{float})"/>
    internal static void ToGrey(ReadOnlySpan<float> src, ColorLayout layout, Span<float> dst)
    {
        if (layout == ColorLayout.LumaAlpha) default(GreyAlphaSingle).Convert(src, dst);
        else new RgbSingle((int)layout).Convert(src, dst);
    }
}
