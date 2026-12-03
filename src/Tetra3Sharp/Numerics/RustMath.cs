using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Numerics;

/// <summary>
/// Rust float semantics that the tetra3 port relies on. Each member states the
/// Rust operation it reproduces. Nothing here uses FMA or SIMD.
/// </summary>
internal static class RustMath
{
    /// <summary><c>f32::EPSILON</c> = 2⁻²³.</summary>
    public const float F32Epsilon = 1.1920929E-7f;

    /// <summary><c>f64::EPSILON</c> = 2⁻⁵².</summary>
    public const double F64Epsilon = 2.220446049250313E-16;

    /// <summary><c>f32::to_radians</c> factor: <c>core::f32::consts::PI / 180.0</c> evaluated in f32 (bits 0x3C8EFA35).</summary>
    public static readonly float RadPerDegF = BitConverter.Int32BitsToSingle(0x3C8EFA35);

    /// <summary><c>f32::to_degrees</c> factor: the literal <c>57.2957795130823208767981548141051703_f32</c> (bits 0x42652EE1).</summary>
    public static readonly float DegPerRadF = BitConverter.Int32BitsToSingle(0x42652EE1);

    /// <summary><c>f64::to_radians</c> factor: <c>core::f64::consts::PI / 180.0</c> (bits 0x3F91DF46A2529D39).</summary>
    public static readonly double RadPerDegD = BitConverter.Int64BitsToDouble(0x3F91DF46A2529D39);

    /// <summary><c>f64::to_degrees</c> factor: <c>180.0 / core::f64::consts::PI</c> (bits 0x404CA5DC1A63C1F8).</summary>
    public static readonly double DegPerRadD = BitConverter.Int64BitsToDouble(0x404CA5DC1A63C1F8);

    // ── Degrees / radians: multiply by the Rust constant, never divide ──

    /// <summary><c>f32::to_radians</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ToRadians(float degrees) => degrees * RadPerDegF;

    /// <summary><c>f64::to_radians</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double ToRadians(double degrees) => degrees * RadPerDegD;

    /// <summary><c>f32::to_degrees</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ToDegrees(float radians) => radians * DegPerRadF;

    /// <summary><c>f64::to_degrees</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double ToDegrees(double radians) => radians * DegPerRadD;

    // ── Rounding ──

    /// <summary><c>f32::round</c>: half away from zero; keeps the sign of zero.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float RoundHalfAway(float x) => MathF.Round(x, MidpointRounding.AwayFromZero);

    /// <summary><c>f64::round</c>: half away from zero; keeps the sign of zero.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double RoundHalfAway(double x) => Math.Round(x, MidpointRounding.AwayFromZero);

    // ── IEEE maxNum / minNum (Rust f32::max / f32::min): a NaN operand yields the other operand ──

    /// <summary><c>f32::max</c>. Unlike <see cref="MathF.Max(float, float)"/>, a single NaN is ignored.
    /// Rust leaves the result for (−0, +0) unspecified; this returns +0.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Max(float a, float b) => float.MaxNumber(a, b);

    /// <summary><c>f32::min</c>. A single NaN is ignored.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Min(float a, float b) => float.MinNumber(a, b);

    /// <summary><c>f64::max</c>. A single NaN is ignored.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Max(double a, double b) => double.MaxNumber(a, b);

    /// <summary><c>f64::min</c>. A single NaN is ignored.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Min(double a, double b) => double.MinNumber(a, b);

    // ── rem_euclid ──

    /// <summary><c>f32::rem_euclid</c>: <c>r = x % y; if r &lt; 0 { r + |y| } else { r }</c>.
    /// Like Rust, it can return exactly <c>|y|</c> for a tiny negative <paramref name="x"/>, and −0 stays −0.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float RemEuclid(float x, float y)
    {
        float r = x % y;
        return r < 0f ? r + MathF.Abs(y) : r;
    }

    /// <summary><c>f64::rem_euclid</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double RemEuclid(double x, double y)
    {
        double r = x % y;
        return r < 0.0 ? r + Math.Abs(y) : r;
    }

    // ── powi ──

    /// <summary>
    /// <c>f64::powi</c> with a run-time exponent, as rustc compiles it for the host: on Windows (MSVC
    /// targets) LLVM has no <c>__powidf2</c> and calls the C runtime's <c>pow(a, b as f64)</c>, which
    /// is what <see cref="Math.Pow"/> calls there too; elsewhere it calls compiler-builtins'
    /// <c>__powidf2</c> (<see cref="PowiBuiltins"/>). The two can differ in the last bits, so tetra3
    /// itself gives platform-dependent bits wherever it uses <c>powi</c> (the polynomial distortion).
    /// </summary>
    public static double Powi(double a, int b) => OperatingSystem.IsWindows() ? Math.Pow(a, b) : PowiBuiltins(a, b);

    /// <summary>
    /// compiler-builtins' <c>__powidf2</c>: square-and-multiply from the low bit (<c>mul *= a</c> on a
    /// set bit, then <c>a *= a</c>), starting from <c>mul = 1</c>; a negative exponent returns
    /// <c>1 / mul</c>. Ported from the Rust compiler-builtins crate (src/float/pow.rs, MIT OR
    /// Apache-2.0; modified by Kyle Downs, 2026).
    /// </summary>
    public static double PowiBuiltins(double a, int b)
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

    // ── total_cmp ──

    /// <summary><c>f32::total_cmp</c>: −NaN &lt; −∞ &lt; … &lt; −0 &lt; +0 &lt; … &lt; +∞ &lt; +NaN. Returns −1, 0 or 1.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int TotalCmp(float a, float b)
    {
        int l = BitConverter.SingleToInt32Bits(a);
        int r = BitConverter.SingleToInt32Bits(b);
        l ^= (int)((uint)(l >> 31) >> 1);
        r ^= (int)((uint)(r >> 31) >> 1);
        return l < r ? -1 : (l > r ? 1 : 0);
    }

    /// <summary><c>f64::total_cmp</c>. Returns −1, 0 or 1.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int TotalCmp(double a, double b)
    {
        long l = BitConverter.DoubleToInt64Bits(a);
        long r = BitConverter.DoubleToInt64Bits(b);
        l ^= (long)((ulong)(l >> 63) >> 1);
        r ^= (long)((ulong)(r >> 63) >> 1);
        return l < r ? -1 : (l > r ? 1 : 0);
    }

    // ── Saturating float → int casts (Rust `as`): truncate toward zero, NaN → 0, clamp to the range ──

    /// <summary><c>x as u8</c> for f32.</summary>
    public static byte ToU8Sat(float x)
    {
        if (float.IsNaN(x) || x <= 0f) return 0;
        if (x >= 256f) return byte.MaxValue;
        return (byte)x;
    }

    /// <summary><c>x as u16</c> for f32.</summary>
    public static ushort ToU16Sat(float x)
    {
        if (float.IsNaN(x) || x <= 0f) return 0;
        if (x >= 65536f) return ushort.MaxValue;
        return (ushort)x;
    }

    /// <summary><c>x as u32</c> for f32.</summary>
    public static uint ToU32Sat(float x)
    {
        if (float.IsNaN(x) || x <= 0f) return 0;
        if (x >= 4294967296f) return uint.MaxValue;
        return (uint)x;
    }

    /// <summary><c>x as u32</c> for f64.</summary>
    public static uint ToU32Sat(double x)
    {
        if (double.IsNaN(x) || x <= 0.0) return 0;
        if (x >= 4294967296.0) return uint.MaxValue;
        return (uint)x;
    }

    /// <summary><c>x as i32</c> for f32.</summary>
    public static int ToI32Sat(float x)
    {
        if (float.IsNaN(x)) return 0;
        if (x >= 2147483648f) return int.MaxValue;
        if (x <= -2147483648f) return int.MinValue;
        return (int)x;
    }

    /// <summary><c>x as i32</c> for f64.</summary>
    public static int ToI32Sat(double x)
    {
        if (double.IsNaN(x)) return 0;
        if (x >= 2147483648.0) return int.MaxValue;
        if (x <= -2147483648.0) return int.MinValue;
        return (int)x;
    }

    /// <summary><c>x as u64</c> (and <c>as usize</c> on 64-bit targets) for f32.</summary>
    public static ulong ToU64Sat(float x)
    {
        if (float.IsNaN(x) || x <= 0f) return 0;
        if (x >= 18446744073709551616f) return ulong.MaxValue;
        return (ulong)x;
    }

    /// <summary><c>x as u64</c> (and <c>as usize</c> on 64-bit targets) for f64.</summary>
    public static ulong ToU64Sat(double x)
    {
        if (double.IsNaN(x) || x <= 0.0) return 0;
        if (x >= 18446744073709551616.0) return ulong.MaxValue;
        return (ulong)x;
    }

    /// <summary><c>x as i64</c> for f32.</summary>
    public static long ToI64Sat(float x)
    {
        if (float.IsNaN(x)) return 0;
        if (x >= 9223372036854775808f) return long.MaxValue;
        if (x <= -9223372036854775808f) return long.MinValue;
        return (long)x;
    }

    /// <summary><c>x as i64</c> for f64.</summary>
    public static long ToI64Sat(double x)
    {
        if (double.IsNaN(x)) return 0;
        if (x >= 9223372036854775808.0) return long.MaxValue;
        if (x <= -9223372036854775808.0) return long.MinValue;
        return (long)x;
    }
}
