// Ported to C# from image 0.25.10 (src/metadata/cicp.rs, src/math/utils.rs), MIT OR Apache-2.0; modified by Kyle Downs, 2026.
// Ported to C# from moxcms 0.8.1 (src/cicp.rs, src/chromaticity.rs, src/xyy.rs, src/matrix.rs, src/profile.rs), BSD-3-Clause OR Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>
/// <c>image</c> 0.25.10 <c>DynamicImage::to_luma8</c> on 8-bit RGB / RGBA (the version tetra3
/// 0.14.0's lockfile pins). A buffer from <c>ImageBuffer::from_raw</c> is sRGB, so
/// <c>cast_in_color_space</c> takes the f32 fallback of <c>CicpRgb::cast_pixels</c>:
/// <list type="number">
/// <item>each channel <c>v as f32 * (1.0 / 255.0)</c> (<c>expand_to_f32</c>, the reciprocal an f32);</item>
/// <item><c>luma = 0.0</c>, then <c>multiply_accumulate(luma, channel, coef)</c> for r, g, b in order
/// (<c>clamp_rgb_luma</c>; alpha is dropped first);</item>
/// <item><c>(luma * 255.0).round() as u8</c> (<c>clamp_from_f32</c>: half away from zero, saturating).</item>
/// </list>
/// The coefficients are the Y row of moxcms <c>ColorPrimaries::BT_709.transform_to_xyz(D65)</c>
/// (<c>CicpRgb::derived_luminance</c>), computed here with moxcms's f32/f64 steps, so they are the
/// same bits (about 0.2126, 0.7152, 0.0722, but not those decimals). No transfer function is applied:
/// the weights act on the encoded values.
/// </summary>
/// <remarks>
/// C# differences: <c>multiply_accumulate</c> is a fused multiply-add only when the Rust build targets
/// FMA (x86 with <c>target_feature = "fma"</c>, or aarch64 with NEON, i.e. every aarch64 build);
/// otherwise <c>acc + a * b</c>. A default x86-64 Rust build (the tetra3rs wheels) uses the separate
/// multiply and add, so that is the default here; on Arm64 this port uses the fused form, as Rust does
/// there. The two can differ by one grey level.
/// </remarks>
internal static class ImageLuma8
{
    /// <summary>The luminance weights for r, g, b (moxcms-derived, f32).</summary>
    public static readonly float Kr;

    /// <inheritdoc cref="Kr"/>
    public static readonly float Kg;

    /// <inheritdoc cref="Kr"/>
    public static readonly float Kb;

    /// <summary><c>1.0 / u8::MAX as f32</c>, computed in f32.</summary>
    public static readonly float Reciprocal255 = 1.0f / 255.0f;

    /// <summary>Whether <c>multiply_accumulate</c> is fused on this architecture (Rust aarch64 builds).</summary>
    public static readonly bool Fused = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    static ImageLuma8() => (Kr, Kg, Kb) = DerivedLuminanceSrgb();

    /// <summary>One pixel's grey level (the <c>u8</c> <c>to_luma8</c> produces).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte Luma(byte r, byte g, byte b) => Luma(r, g, b, Fused);

    /// <summary><see cref="Luma(byte, byte, byte)"/> with the multiply-accumulate form chosen explicitly (tests).</summary>
    public static byte Luma(byte r, byte g, byte b, bool fused)
    {
        float rf = r * Reciprocal255;
        float gf = g * Reciprocal255;
        float bf = b * Reciprocal255;
        float luma = 0.0f;
        if (fused)
        {
            luma = MathF.FusedMultiplyAdd(rf, Kr, luma);
            luma = MathF.FusedMultiplyAdd(gf, Kg, luma);
            luma = MathF.FusedMultiplyAdd(bf, Kb, luma);
        }
        else
        {
            luma = luma + (rf * Kr);
            luma = luma + (gf * Kg);
            luma = luma + (bf * Kb);
        }
        return ClampFromF32(luma);
    }

    /// <summary><c>u8::clamp_from_f32</c>: <c>(val * 255.0).round() as u8</c> (half away from zero; saturating, NaN to 0).</summary>
    public static byte ClampFromF32(float val)
    {
        float v = MathF.Round(val * 255.0f, MidpointRounding.AwayFromZero);
        if (!(v > 0f)) return 0;
        return v >= 255f ? (byte)255 : (byte)v;
    }

    /// <summary>
    /// moxcms <c>ColorPrimaries::BT_709.transform_to_xyz(Chromaticity::D65).v[1]</c>: the RGB-to-XYZ
    /// matrix of the primaries' scaled XYZ columns, scaled per column by <c>inverse(M) · white</c>.
    /// </summary>
    internal static (float Kr, float Kg, float Kb) DerivedLuminanceSrgb()
    {
        // Chromaticity::to_scaled_xyz (f32): (x, y, 1 - x - y).
        float rx = 0.64f, ry = 0.33f, rz = 1.0f - rx - ry;
        float gx = 0.30f, gy = 0.60f, gz = 1.0f - gx - gy;
        float bx = 0.15f, by = 0.06f, bz = 1.0f - bx - by;

        // D65 through to_xyyb (x, y widened to f64, Y = 1) and XyY::to_xyz.
        double wx = 0.31272f;
        double wy = 0.32903f;
        double yb = 1.0;
        double reciprocal = 1.0 / wy * yb;
        float w0 = (float)(wx * reciprocal);
        float w1 = (float)yb;
        float w2 = (float)((1.0 - wx - wy) * reciprocal);

        // Matrix3f rows: [rx gx bx], [ry gy by], [rz gz bz].
        float a = rx, b = gx, c = bx;
        float d = ry, e = gy, f = by;
        float g = rz, h = gz, i = bz;

        // Matrix3f::determinant (left to right) and inverse.
        float a0 = a * e * i;
        float a1 = b * f * g;
        float a2 = c * d * h;
        float s0 = c * e * g;
        float s1 = b * d * i;
        float s2 = a * f * h;
        float j = a0 + a1 + a2 - s0 - s1 - s2;
        if (j == 0f) return (ry, gy, by); // moxcms falls back to the identity inverse
        float det = 1.0f / j;
        float i00 = ((e * i) - (f * h)) * det, i01 = ((c * h) - (b * i)) * det, i02 = ((b * f) - (c * e)) * det;
        float i10 = ((f * g) - (d * i)) * det, i11 = ((a * i) - (c * g)) * det, i12 = ((c * d) - (a * f)) * det;
        float i20 = ((d * h) - (e * g)) * det, i21 = ((b * g) - (a * h)) * det, i22 = ((a * e) - (b * d)) * det;

        // Matrix3f::mul_vector (note the x row's term order).
        float sx = (i01 * w1) + (i02 * w2) + (i00 * w0);
        float sy = (i10 * w0) + (i11 * w1) + (i12 * w2);
        float sz = (i20 * w0) + (i21 * w1) + (i22 * w2);

        // mul_row_vector::<1>: the Y row times s, element-wise.
        return (d * sx, e * sy, f * sz);
    }
}
