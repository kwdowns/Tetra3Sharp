using System.Runtime.CompilerServices;

namespace Tetra3Sharp;

/// <summary>
/// Floating-point helpers with no exact .NET equivalent: machine-epsilon constants, degree/radian
/// conversions by a single multiply, the Euclidean remainder, integer powers, the IEEE 754 total
/// order and saturating float-to-integer conversions. Nothing here uses FMA or SIMD.
/// </summary>
/// <remarks>
/// Where .NET does have the exact operation the code calls it directly:
/// <see cref="float.MaxNumber"/> / <see cref="float.MinNumber"/> (a single NaN operand is ignored,
/// unlike <see cref="Math.Max(float, float)"/>) and <c>MathF.Round(x, MidpointRounding.AwayFromZero)</c>.
/// </remarks>
internal static class FloatMath
{
    /// <summary>Machine epsilon of <see cref="float"/>, 2⁻²³ (not <see cref="float.Epsilon"/>, the smallest subnormal).</summary>
    public const float SingleEpsilon = 1.1920929E-7f;

    /// <summary>Machine epsilon of <see cref="double"/>, 2⁻⁵² (not <see cref="double.Epsilon"/>, the smallest subnormal).</summary>
    public const double DoubleEpsilon = 2.220446049250313E-16;

    /// <summary>π/180 rounded to <see cref="float"/> (bits 0x3C8EFA35).</summary>
    public static readonly float RadPerDegF = BitConverter.Int32BitsToSingle(0x3C8EFA35);

    /// <summary>180/π rounded to <see cref="float"/> (bits 0x42652EE1).</summary>
    public static readonly float DegPerRadF = BitConverter.Int32BitsToSingle(0x42652EE1);

    /// <summary>π/180 as <see cref="double"/> (bits 0x3F91DF46A2529D39).</summary>
    public static readonly double RadPerDegD = BitConverter.Int64BitsToDouble(0x3F91DF46A2529D39);

    /// <summary>180/π as <see cref="double"/> (bits 0x404CA5DC1A63C1F8).</summary>
    public static readonly double DegPerRadD = BitConverter.Int64BitsToDouble(0x404CA5DC1A63C1F8);

    // Degrees and radians: one multiply by the rounded factor. float.DegreesToRadians and its
    // siblings compute (x * π) / 180, which rounds twice and gives different bits.

    /// <summary><paramref name="degrees"/> × <see cref="RadPerDegF"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ToRadians(float degrees) => degrees * RadPerDegF;

    /// <summary><paramref name="degrees"/> × <see cref="RadPerDegD"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double ToRadians(double degrees) => degrees * RadPerDegD;

    /// <summary><paramref name="radians"/> × <see cref="DegPerRadF"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ToDegrees(float radians) => radians * DegPerRadF;

    /// <summary><paramref name="radians"/> × <see cref="DegPerRadD"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double ToDegrees(double radians) => radians * DegPerRadD;

    /// <summary>
    /// Euclidean remainder: <c>r = x % y</c>, plus <c>|y|</c> when <c>r &lt; 0</c>. It can return
    /// exactly <c>|y|</c> for a tiny negative <paramref name="x"/>, and −0 stays −0.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float EuclideanRemainder(float x, float y)
    {
        float r = x % y;
        return r < 0f ? r + MathF.Abs(y) : r;
    }

    /// <inheritdoc cref="EuclideanRemainder(float, float)"/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double EuclideanRemainder(double x, double y)
    {
        double r = x % y;
        return r < 0.0 ? r + Math.Abs(y) : r;
    }

    /// <summary>
    /// <paramref name="a"/> to the integer power <paramref name="b"/>: <see cref="Math.Pow"/> on Windows,
    /// <see cref="PowIntBySquaring"/> elsewhere. The two can differ in the last bits; the split matches
    /// what tetra3rs computes on each platform, so the polynomial distortion's bits are
    /// platform-dependent there too.
    /// </summary>
    public static double PowInt(double a, int b) => OperatingSystem.IsWindows() ? Math.Pow(a, b) : PowIntBySquaring(a, b);

    /// <summary>
    /// Square-and-multiply from the low bit (<c>mul *= a</c> on a set bit, then <c>a *= a</c>),
    /// starting from <c>mul = 1</c>; a negative exponent returns <c>1 / mul</c>. Translated from
    /// compiler-builtins (src/float/pow.rs, MIT OR Apache-2.0; modified by Kyle Downs, 2026).
    /// </summary>
    public static double PowIntBySquaring(double a, int b)
    {
        bool recip = b < 0;
        uint pow = recip ? (uint)-(long)b : (uint)b;
        double mul = 1.0;
        while (true)
        {
            if ((pow & 1) != 0) mul *= a;
            pow >>= 1;
            if (pow == 0) break;
            a *= a;
        }
        return recip ? 1.0 / mul : mul;
    }

    /// <summary>
    /// IEEE 754 <c>totalOrder</c>: −NaN &lt; −∞ &lt; … &lt; −0 &lt; +0 &lt; … &lt; +∞ &lt; +NaN (NaNs by
    /// payload). Returns −1, 0 or 1. Unlike <see cref="float.CompareTo(float)"/>, −0 sorts before +0 and
    /// NaNs are ordered by sign rather than all first.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int TotalOrder(float a, float b)
    {
        int l = BitConverter.SingleToInt32Bits(a);
        int r = BitConverter.SingleToInt32Bits(b);
        l ^= (int)((uint)(l >> 31) >> 1);
        r ^= (int)((uint)(r >> 31) >> 1);
        return l < r ? -1 : (l > r ? 1 : 0);
    }

    /// <inheritdoc cref="TotalOrder(float, float)"/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int TotalOrder(double a, double b)
    {
        long l = BitConverter.DoubleToInt64Bits(a);
        long r = BitConverter.DoubleToInt64Bits(b);
        l ^= (long)((ulong)(l >> 63) >> 1);
        r ^= (long)((ulong)(r >> 63) >> 1);
        return l < r ? -1 : (l > r ? 1 : 0);
    }

    // Saturating float-to-integer conversions: truncate toward zero, clamp to the range, NaN → 0.
    // The unsigned ones are T.CreateSaturating. int.CreateSaturating and long.CreateSaturating
    // give NaN → MinValue on net8.0 (0 from net9.0 on), so the signed ones stay here.

    /// <summary><paramref name="x"/> truncated to <see cref="int"/>, clamped to its range; NaN gives 0.</summary>
    public static int SaturateToInt32(float x)
    {
        if (float.IsNaN(x)) return 0;
        if (x >= 2147483648f) return int.MaxValue;
        if (x <= -2147483648f) return int.MinValue;
        return (int)x;
    }

    /// <inheritdoc cref="SaturateToInt32(float)"/>
    public static int SaturateToInt32(double x)
    {
        if (double.IsNaN(x)) return 0;
        if (x >= 2147483648.0) return int.MaxValue;
        if (x <= -2147483648.0) return int.MinValue;
        return (int)x;
    }

    /// <summary><paramref name="x"/> truncated to <see cref="long"/>, clamped to its range; NaN gives 0.</summary>
    public static long SaturateToInt64(float x)
    {
        if (float.IsNaN(x)) return 0;
        if (x >= 9223372036854775808f) return long.MaxValue;
        if (x <= -9223372036854775808f) return long.MinValue;
        return (long)x;
    }

    /// <inheritdoc cref="SaturateToInt64(float)"/>
    public static long SaturateToInt64(double x)
    {
        if (double.IsNaN(x)) return 0;
        if (x >= 9223372036854775808.0) return long.MaxValue;
        if (x <= -9223372036854775808.0) return long.MinValue;
        return (long)x;
    }
}
