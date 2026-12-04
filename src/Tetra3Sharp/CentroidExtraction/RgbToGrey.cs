using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>
/// The grey level of an 8-bit RGB / RGBA pixel, bit-identical to tetra3rs's conversion of colour
/// images (checked by the oracle tests). All arithmetic is in float:
/// <list type="number">
/// <item>each channel <c>v * (1f / 255f)</c> (the reciprocal itself a float);</item>
/// <item><c>luma = 0</c>, then <c>luma += channel * weight</c> for r, g, b in that order (alpha is
/// ignored);</item>
/// <item><c>luma * 255</c>, rounded half away from zero and saturated to a byte.</item>
/// </list>
/// The weights are the luminance (Y) row of the RGB-to-XYZ matrix of the sRGB (BT.709) primaries
/// with a D65 white point, computed in the same float and double steps as tetra3rs, so they are the
/// same bits (about 0.2126, 0.7152, 0.0722, but not those decimals). No transfer function is applied:
/// the weights act on the encoded values.
/// </summary>
/// <remarks>
/// On Arm64 each accumulate step is a fused multiply-add; elsewhere it is a separate multiply and
/// add. That matches the tetra3rs builds for those platforms (the x86-64 wheels use the separate
/// form). The two can differ by one grey level.
/// </remarks>
internal static class RgbToGrey
{
    /// <summary>The luminance weights for r, g, b (float, derived from the sRGB primaries).</summary>
    public static readonly float Kr;

    /// <inheritdoc cref="Kr"/>
    public static readonly float Kg;

    /// <inheritdoc cref="Kr"/>
    public static readonly float Kb;

    /// <summary><c>1 / 255</c>, computed in float.</summary>
    public static readonly float Reciprocal255 = 1.0f / 255.0f;

    /// <summary>Whether the multiply-accumulate is fused on this architecture (Arm64).</summary>
    public static readonly bool Fused = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    static RgbToGrey() => (Kr, Kg, Kb) = DerivedLuminanceSrgb();

    /// <summary>One pixel's grey level (0 to 255).</summary>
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
        return ScaleToByte(luma);
    }

    /// <summary><c>val * 255</c> rounded half away from zero and saturated to a byte (NaN gives 0).</summary>
    public static byte ScaleToByte(float val)
    {
        float v = MathF.Round(val * 255.0f, MidpointRounding.AwayFromZero);
        if (!(v > 0f)) return 0;
        return v >= 255f ? (byte)255 : (byte)v;
    }

    /// <summary>
    /// The Y row of the BT.709 RGB-to-XYZ matrix for a D65 white: the matrix of the primaries'
    /// scaled XYZ columns, scaled per column by <c>inverse(M) · white</c>.
    /// </summary>
    internal static (float Kr, float Kg, float Kb) DerivedLuminanceSrgb()
    {
        // Each primary's chromaticity as scaled XYZ (float): (x, y, 1 - x - y).
        float rx = 0.64f, ry = 0.33f, rz = 1.0f - rx - ry;
        float gx = 0.30f, gy = 0.60f, gz = 1.0f - gx - gy;
        float bx = 0.15f, by = 0.06f, bz = 1.0f - bx - by;

        // The D65 white point as XYZ with Y = 1 (x, y widened to double).
        double wx = 0.31272f;
        double wy = 0.32903f;
        double yb = 1.0;
        double reciprocal = 1.0 / wy * yb;
        float w0 = (float)(wx * reciprocal);
        float w1 = (float)yb;
        float w2 = (float)((1.0 - wx - wy) * reciprocal);

        // Matrix rows: [rx gx bx], [ry gy by], [rz gz bz].
        float a = rx, b = gx, c = bx;
        float d = ry, e = gy, f = by;
        float g = rz, h = gz, i = bz;

        // Determinant (summed left to right) and inverse.
        float a0 = a * e * i;
        float a1 = b * f * g;
        float a2 = c * d * h;
        float s0 = c * e * g;
        float s1 = b * d * i;
        float s2 = a * f * h;
        float j = a0 + a1 + a2 - s0 - s1 - s2;
        if (j == 0f) return (ry, gy, by); // a singular matrix uses the identity inverse
        float det = 1.0f / j;
        float i00 = ((e * i) - (f * h)) * det, i01 = ((c * h) - (b * i)) * det, i02 = ((b * f) - (c * e)) * det;
        float i10 = ((f * g) - (d * i)) * det, i11 = ((a * i) - (c * g)) * det, i12 = ((c * d) - (a * f)) * det;
        float i20 = ((d * h) - (e * g)) * det, i21 = ((b * g) - (a * h)) * det, i22 = ((a * e) - (b * d)) * det;

        // inverse(M) · white (note the x row's term order).
        float sx = (i01 * w1) + (i02 * w2) + (i00 * w0);
        float sy = (i10 * w0) + (i11 * w1) + (i12 * w2);
        float sz = (i20 * w0) + (i21 * w1) + (i22 * w2);

        // The Y row times s, element-wise.
        return (d * sx, e * sy, f * sz);
    }
}
