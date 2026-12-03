namespace Tetra3Sharp;

/// <summary>
/// Interleaved channel layout of a colour (or grey + alpha) image handed to <see cref="CentroidExtractor"/>.
/// The value is the number of channels per pixel. Alpha is always ignored.
/// </summary>
public enum ColorLayout
{
    /// <summary>Grey then alpha (the <c>image</c> crate's <c>LumaA</c>); the grey channel is used as is.</summary>
    LumaAlpha = 2,

    /// <summary>Red, green, blue.</summary>
    Rgb = 3,

    /// <summary>Red, green, blue, alpha.</summary>
    Rgba = 4,
}
