namespace Tetra3Sharp;

// The array forms of pixel_to_world / world_to_pixel (python/src/solve_result.rs).
public readonly partial struct SolveResult
{
    /// <summary>Centred pixel coordinates → (RA, Dec) in degrees, element by element (see <see cref="Solution.PixelToWorld(ReadOnlySpan{double}, ReadOnlySpan{double}, Span{double}, Span{double})"/>).</summary>
    public void PixelToWorld(ReadOnlySpan<double> x, ReadOnlySpan<double> y, Span<double> raDeg, Span<double> decDeg) =>
        Required.PixelToWorld(x, y, raDeg, decDeg);

    /// <summary>(RA, Dec) in degrees → centred pixel coordinates, NaN behind the camera (see <see cref="Solution.WorldToPixel(ReadOnlySpan{double}, ReadOnlySpan{double}, Span{double}, Span{double})"/>).</summary>
    public void WorldToPixel(ReadOnlySpan<double> raDeg, ReadOnlySpan<double> decDeg, Span<double> x, Span<double> y) =>
        Required.WorldToPixel(raDeg, decDeg, x, y);
}
