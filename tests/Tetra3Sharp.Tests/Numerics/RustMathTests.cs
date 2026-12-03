using Tetra3Sharp.Numerics;
using Xunit;

namespace Tetra3Sharp.Tests.Numerics;

public class RustMathTests
{
    private static uint Bits(float x) => BitConverter.SingleToUInt32Bits(x);

    private static ulong Bits(double x) => BitConverter.DoubleToUInt64Bits(x);

    [Fact]
    public void F32Epsilon_IsTwoToMinus23()
    {
        Assert.Equal(0x34000000u, Bits(RustMath.F32Epsilon));
        Assert.Equal(RustMath.F32Epsilon, float.BitIncrement(1f) - 1f);
        Assert.Equal(0x3CB0000000000000UL, Bits(RustMath.F64Epsilon));
    }

    // Expected bits from numpy: f32 factor is float32(pi)/float32(180) in f32; f32 to_degrees is the
    // correctly rounded literal 57.2957795130823208767981548141051703; f64 uses pi/180 and 180/pi.
    [Theory]
    [InlineData(1.0f, 0x3C8EFA35u, 0x42652EE1u)]
    [InlineData(45.0f, 0x3F490FDBu, 0x452124F6u)]
    [InlineData(90.0f, 0x3FC90FDBu, 0x45A124F6u)]
    [InlineData(180.0f, 0x40490FDBu, 0x462124F6u)]
    [InlineData(360.0f, 0x40C90FDBu, 0x46A124F6u)]
    [InlineData(12.345f, 0x3E5CA1C8u, 0x4430D440u)]
    public void F32_DegreesRadians_MatchRustBits(float v, uint radBits, uint degBits)
    {
        Assert.Equal(radBits, Bits(RustMath.ToRadians(v)));
        Assert.Equal(degBits, Bits(RustMath.ToDegrees(v)));
    }

    [Theory]
    [InlineData(1.0, 0x3F91DF46A2529D39UL, 0x404CA5DC1A63C1F8UL)]
    [InlineData(45.0, 0x3FE921FB54442D18UL, 0x40A4249EC28E2462UL)]
    [InlineData(90.0, 0x3FF921FB54442D18UL, 0x40B4249EC28E2462UL)]
    [InlineData(180.0, 0x400921FB54442D18UL, 0x40C4249EC28E2462UL)]
    [InlineData(360.0, 0x401921FB54442D18UL, 0x40D4249EC28E2462UL)]
    [InlineData(12.345, 0x3FCB9438FF48C393UL, 0x40861A87FBB8A638UL)]
    public void F64_DegreesRadians_MatchRustBits(double v, ulong radBits, ulong degBits)
    {
        Assert.Equal(radBits, Bits(RustMath.ToRadians(v)));
        Assert.Equal(degBits, Bits(RustMath.ToDegrees(v)));
    }

    [Fact]
    public void ToRadians_IsMultiplyNotDivide()
    {
        // A value where x * (pi/180) and x * pi / 180 round differently in f32 must take the multiply.
        int seen = 0;
        for (int i = 1; i < 2000; i++)
        {
            float x = i * 0.37f;
            float viaMul = x * BitConverter.Int32BitsToSingle(0x3C8EFA35);
            Assert.Equal(Bits(viaMul), Bits(RustMath.ToRadians(x)));
            if (Bits(viaMul) != Bits(x * MathF.PI / 180f)) seen++;
        }
        Assert.True(seen > 0, "test inputs never distinguish multiply from divide");
    }

    [Theory]
    [InlineData(0.5f, 1f)]
    [InlineData(-0.5f, -1f)]
    [InlineData(1.5f, 2f)]
    [InlineData(2.5f, 3f)]
    [InlineData(-2.5f, -3f)]
    [InlineData(0.49999997f, 0f)]
    [InlineData(8388609f, 8388609f)]
    [InlineData(2.4999998f, 2f)]
    public void RoundHalfAway_F32(float x, float expected) => Assert.Equal(Bits(expected), Bits(RustMath.RoundHalfAway(x)));

    [Fact]
    public void RoundHalfAway_KeepsSignOfZero()
    {
        Assert.Equal(Bits(-0f), Bits(RustMath.RoundHalfAway(-0.4f)));
        Assert.Equal(Bits(0f), Bits(RustMath.RoundHalfAway(0.4f)));
        Assert.Equal(Bits(-0.0), Bits(RustMath.RoundHalfAway(-0.4)));
        Assert.Equal(1.0, RustMath.RoundHalfAway(0.5));
        Assert.Equal(-3.0, RustMath.RoundHalfAway(-2.5));
        Assert.Equal(0.0, RustMath.RoundHalfAway(0.49999999999999994));
        Assert.True(float.IsNaN(RustMath.RoundHalfAway(float.NaN)));
    }

    [Fact]
    public void MaxMin_IgnoreASingleNaN()
    {
        Assert.Equal(1f, RustMath.Max(float.NaN, 1f));
        Assert.Equal(1f, RustMath.Max(1f, float.NaN));
        Assert.Equal(1f, RustMath.Min(float.NaN, 1f));
        Assert.Equal(1f, RustMath.Min(1f, float.NaN));
        Assert.True(float.IsNaN(RustMath.Max(float.NaN, float.NaN)));
        Assert.True(float.IsNaN(RustMath.Min(float.NaN, float.NaN)));
        Assert.Equal(3f, RustMath.Max(-2f, 3f));
        Assert.Equal(-2f, RustMath.Min(-2f, 3f));
        Assert.Equal(float.NegativeInfinity, RustMath.Min(float.NegativeInfinity, 0f));

        Assert.Equal(1.0, RustMath.Max(double.NaN, 1.0));
        Assert.Equal(1.0, RustMath.Max(1.0, double.NaN));
        Assert.Equal(1.0, RustMath.Min(double.NaN, 1.0));
        Assert.Equal(1.0, RustMath.Min(1.0, double.NaN));
        Assert.True(double.IsNaN(RustMath.Max(double.NaN, double.NaN)));

        // The fold tetra3 uses for the max of the lower partition starts at -inf.
        Assert.Equal(-5f, RustMath.Max(float.NegativeInfinity, -5f));
    }

    [Theory]
    [InlineData(-1f, 3f, 2f)]
    [InlineData(5.5f, 2f, 1.5f)]
    [InlineData(5f, -3f, 2f)]
    [InlineData(-5f, -3f, 1f)]
    [InlineData(7f, 7f, 0f)]
    [InlineData(-370f, 360f, 350f)]
    public void RemEuclid_F32(float x, float y, float expected) => Assert.Equal(expected, RustMath.RemEuclid(x, y));

    [Fact]
    public void RemEuclid_Quirks()
    {
        // Tiny negative input rounds up to exactly |y|, as in Rust.
        Assert.Equal(360f, RustMath.RemEuclid(-1e-8f, 360f));
        Assert.Equal(6.2831855f, RustMath.RemEuclid(-1e-9f, 6.2831855f));
        // -0 % y is -0, and -0 < 0 is false, so -0 is returned unchanged.
        Assert.Equal(Bits(-0f), Bits(RustMath.RemEuclid(-0f, 3f)));
        Assert.Equal(Bits(-0.0), Bits(RustMath.RemEuclid(-0.0, 3.0)));
        Assert.Equal(350.0, RustMath.RemEuclid(-370.0, 360.0));
        Assert.Equal(360.0, RustMath.RemEuclid(-1e-15, 360.0));
        Assert.True(float.IsNaN(RustMath.RemEuclid(1f, 0f)));
    }

    [Fact]
    public void TotalCmp_F32_Order()
    {
        float negNaN = BitConverter.Int32BitsToSingle(unchecked((int)0xFFC00000));
        float posNaN = BitConverter.Int32BitsToSingle(0x7FC00000);
        float[] ordered =
        [
            negNaN, float.NegativeInfinity, -1e30f, -1f, -float.Epsilon, -0f,
            0f, float.Epsilon, 1f, 1e30f, float.PositiveInfinity, posNaN,
        ];
        for (int i = 0; i < ordered.Length; i++)
        {
            Assert.Equal(0, RustMath.TotalCmp(ordered[i], ordered[i]));
            for (int j = i + 1; j < ordered.Length; j++)
            {
                Assert.Equal(-1, RustMath.TotalCmp(ordered[i], ordered[j]));
                Assert.Equal(1, RustMath.TotalCmp(ordered[j], ordered[i]));
            }
        }
    }

    [Fact]
    public void TotalCmp_F64_Order()
    {
        double negNaN = BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8000000000000UL));
        double posNaN = BitConverter.Int64BitsToDouble(0x7FF8000000000000L);
        double[] ordered =
        [
            negNaN, double.NegativeInfinity, -1e300, -1.0, -double.Epsilon, -0.0,
            0.0, double.Epsilon, 1.0, 1e300, double.PositiveInfinity, posNaN,
        ];
        for (int i = 0; i < ordered.Length; i++)
        {
            Assert.Equal(0, RustMath.TotalCmp(ordered[i], ordered[i]));
            for (int j = i + 1; j < ordered.Length; j++)
            {
                Assert.Equal(-1, RustMath.TotalCmp(ordered[i], ordered[j]));
                Assert.Equal(1, RustMath.TotalCmp(ordered[j], ordered[i]));
            }
        }
    }

    [Fact]
    public void SaturatingCasts_F32()
    {
        Assert.Equal(0u, RustMath.ToU32Sat(float.NaN));
        Assert.Equal(0u, RustMath.ToU32Sat(-1f));
        Assert.Equal(0u, RustMath.ToU32Sat(float.NegativeInfinity));
        Assert.Equal(0u, RustMath.ToU32Sat(0.99f));
        Assert.Equal(2u, RustMath.ToU32Sat(2.9f));
        Assert.Equal(uint.MaxValue, RustMath.ToU32Sat(float.PositiveInfinity));
        Assert.Equal(uint.MaxValue, RustMath.ToU32Sat(4294967296f));
        Assert.Equal(4294967040u, RustMath.ToU32Sat(4294967040f)); // largest f32 below 2^32

        Assert.Equal(0, RustMath.ToI32Sat(float.NaN));
        Assert.Equal(-2, RustMath.ToI32Sat(-2.9f));
        Assert.Equal(int.MaxValue, RustMath.ToI32Sat(1e10f));
        Assert.Equal(int.MinValue, RustMath.ToI32Sat(-1e10f));
        Assert.Equal(int.MinValue, RustMath.ToI32Sat(-2147483648f));
        Assert.Equal(int.MaxValue, RustMath.ToI32Sat(float.PositiveInfinity));
        Assert.Equal(2147483520, RustMath.ToI32Sat(2147483520f));

        Assert.Equal((byte)0, RustMath.ToU8Sat(float.NaN));
        Assert.Equal((byte)255, RustMath.ToU8Sat(300f));
        Assert.Equal((byte)255, RustMath.ToU8Sat(255.9f));
        Assert.Equal((byte)0, RustMath.ToU8Sat(-3f));
        Assert.Equal((ushort)65535, RustMath.ToU16Sat(1e6f));
        Assert.Equal((ushort)7, RustMath.ToU16Sat(7.5f));

        Assert.Equal(0UL, RustMath.ToU64Sat(float.NaN));
        Assert.Equal(ulong.MaxValue, RustMath.ToU64Sat(1e20f));
        Assert.Equal(16777216UL, RustMath.ToU64Sat(16777216f));
        Assert.Equal(0L, RustMath.ToI64Sat(float.NaN));
        Assert.Equal(long.MaxValue, RustMath.ToI64Sat(1e19f));
        Assert.Equal(long.MinValue, RustMath.ToI64Sat(-1e19f));
    }

    [Fact]
    public void SaturatingCasts_F64()
    {
        Assert.Equal(0u, RustMath.ToU32Sat(double.NaN));
        Assert.Equal(0u, RustMath.ToU32Sat(-0.5));
        Assert.Equal(4294967295u, RustMath.ToU32Sat(4294967295.9));
        Assert.Equal(uint.MaxValue, RustMath.ToU32Sat(4294967296.0));
        Assert.Equal(int.MaxValue, RustMath.ToI32Sat(2147483647.5));
        Assert.Equal(int.MinValue, RustMath.ToI32Sat(-2147483648.9));
        Assert.Equal(-2147483647, RustMath.ToI32Sat(-2147483647.9));
        Assert.Equal(0, RustMath.ToI32Sat(double.NaN));
        Assert.Equal(ulong.MaxValue, RustMath.ToU64Sat(double.PositiveInfinity));
        Assert.Equal(0UL, RustMath.ToU64Sat(double.NegativeInfinity));
        Assert.Equal(long.MaxValue, RustMath.ToI64Sat(9.3e18));
        Assert.Equal(long.MinValue, RustMath.ToI64Sat(double.NegativeInfinity));
        Assert.Equal(-12L, RustMath.ToI64Sat(-12.7));
    }
}
