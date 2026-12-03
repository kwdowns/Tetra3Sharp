using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp;

/// <summary>
/// Public entry to centroid extraction (tetra3 <c>extract_centroids</c> and
/// <c>extract_centroids_fast</c>) on u8 luma frames, writing <see cref="ImageCentroid"/>s into a
/// caller span, brightest first, centre origin. Every working buffer is owned by the instance and
/// sized at construction for the largest frame; after warm-up an extraction allocates nothing.
/// Failures are status values (<see cref="LastError"/> holds the message). Not thread-safe: one
/// per thread.
/// </summary>
public sealed class ImageCentroidExtractor
{
    private readonly CentroidExtractor _inner;
    private Centroid[] _scratch;

    /// <summary>An extractor for frames up to <paramref name="maxWidth"/>×<paramref name="maxHeight"/>.</summary>
    /// <param name="maxWidth">Largest frame width, pixels.</param>
    /// <param name="maxHeight">Largest frame height, pixels.</param>
    /// <param name="initialCapacity">Centroid output capacity reserved up front (grows on demand).</param>
    /// <param name="simd">Use the <c>Vector128</c> per-pixel passes when accelerated (bit-identical to scalar).</param>
    public ImageCentroidExtractor(int maxWidth, int maxHeight, int initialCapacity = 1024, bool simd = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(initialCapacity, 0);
        _inner = new CentroidExtractor(maxWidth, maxHeight, simd);
        _scratch = new Centroid[Math.Max(initialCapacity, 1)];
    }

    /// <summary>Largest frame width the buffers fit.</summary>
    public int MaxWidth => _inner.MaxWidth;

    /// <summary>Largest frame height the buffers fit.</summary>
    public int MaxHeight => _inner.MaxHeight;

    /// <summary>True when the per-pixel passes run the <c>Vector128</c> kernels.</summary>
    public bool UseSimd => _inner.UseSimd;

    /// <summary>The message of the last <see cref="CentroidExtractionStatus.InvalidInput"/>.</summary>
    public string? LastError => _inner.LastError;

    /// <summary>
    /// The connected-component path on u8 luma rows <paramref name="stride"/> bytes apart. Writes the
    /// brightest <c>min(stats.Count, output.Length)</c> centroids into <paramref name="output"/>.
    /// </summary>
    public CentroidExtractionStatus Extract(ReadOnlySpan<byte> luma, int width, int height, int stride, CentroidExtractionConfig config, Span<ImageCentroid> output, out CentroidExtractionStats stats)
    {
        Span<Centroid> tmp = ScratchArray.Ensure(ref _scratch, output.Length).AsSpan(0, output.Length);
        CentroidExtractionStatus st = _inner.Extract(luma, width, height, stride, config, tmp, out stats);
        if (st == CentroidExtractionStatus.Ok) CopyOut(tmp, stats.Count, output);
        return st;
    }

    /// <summary>The fast single-pass path on u8 luma rows <paramref name="stride"/> bytes apart.</summary>
    public CentroidExtractionStatus ExtractFast(ReadOnlySpan<byte> luma, int width, int height, int stride, FastCentroidConfig config, Span<ImageCentroid> output, out CentroidExtractionStats stats)
    {
        Span<Centroid> tmp = ScratchArray.Ensure(ref _scratch, output.Length).AsSpan(0, output.Length);
        CentroidExtractionStatus st = _inner.ExtractFast(luma, width, height, stride, config, tmp, out stats);
        if (st == CentroidExtractionStatus.Ok) CopyOut(tmp, stats.Count, output);
        return st;
    }

    private static void CopyOut(ReadOnlySpan<Centroid> src, int count, Span<ImageCentroid> output)
    {
        int m = Math.Min(count, output.Length);
        for (int i = 0; i < m; i++)
        {
            Centroid c = src[i];
            output[i] = c.Cov is { } cov
                ? new ImageCentroid(c.X, c.Y, c.Mass, cov.M00, cov.M01, cov.M11)
                : new ImageCentroid(c.X, c.Y) { Brightness = c.Mass };
        }
    }
}
