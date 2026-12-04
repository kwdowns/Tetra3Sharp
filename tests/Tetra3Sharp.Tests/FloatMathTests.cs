using Xunit;

namespace Tetra3Sharp.Tests;

public class FloatMathTests
{
    private static uint Bits(float x) => BitConverter.SingleToUInt32Bits(x);

    private static ulong Bits(double x) => BitConverter.DoubleToUInt64Bits(x);

    [Fact]
    public void MachineEpsilons_AreTwoToMinus23And52()
    {
        Assert.Equal(0x34000000u, Bits(FloatMath.SingleEpsilon));
        Assert.Equal(FloatMath.SingleEpsilon, float.BitIncrement(1f) - 1f);
        Assert.Equal(0x3CB0000000000000UL, Bits(FloatMath.DoubleEpsilon));
        Assert.NotEqual(FloatMath.SingleEpsilon, float.Epsilon); // float.Epsilon is the smallest subnormal
    }

    // Expected bits from numpy: the float factor is float32(pi)/float32(180) in float; the float degrees
    // factor is 180/pi correctly rounded to float; double uses pi/180 and 180/pi.
    [Theory]
    [InlineData(1.0f, 0x3C8EFA35u, 0x42652EE1u)]
    [InlineData(45.0f, 0x3F490FDBu, 0x452124F6u)]
    [InlineData(90.0f, 0x3FC90FDBu, 0x45A124F6u)]
    [InlineData(180.0f, 0x40490FDBu, 0x462124F6u)]
    [InlineData(360.0f, 0x40C90FDBu, 0x46A124F6u)]
    [InlineData(12.345f, 0x3E5CA1C8u, 0x4430D440u)]
    public void Single_DegreesRadians_ExpectedBits(float v, uint radBits, uint degBits)
    {
        Assert.Equal(radBits, Bits(FloatMath.ToRadians(v)));
        Assert.Equal(degBits, Bits(FloatMath.ToDegrees(v)));
    }

    [Theory]
    [InlineData(1.0, 0x3F91DF46A2529D39UL, 0x404CA5DC1A63C1F8UL)]
    [InlineData(45.0, 0x3FE921FB54442D18UL, 0x40A4249EC28E2462UL)]
    [InlineData(90.0, 0x3FF921FB54442D18UL, 0x40B4249EC28E2462UL)]
    [InlineData(180.0, 0x400921FB54442D18UL, 0x40C4249EC28E2462UL)]
    [InlineData(360.0, 0x401921FB54442D18UL, 0x40D4249EC28E2462UL)]
    [InlineData(12.345, 0x3FCB9438FF48C393UL, 0x40861A87FBB8A638UL)]
    public void Double_DegreesRadians_ExpectedBits(double v, ulong radBits, ulong degBits)
    {
        Assert.Equal(radBits, Bits(FloatMath.ToRadians(v)));
        Assert.Equal(degBits, Bits(FloatMath.ToDegrees(v)));
    }

    [Fact]
    public void ToRadians_IsMultiplyNotDivide()
    {
        // A value where x * (pi/180) and x * pi / 180 round differently in float must take the multiply.
        int seen = 0;
        for (int i = 1; i < 2000; i++)
        {
            float x = i * 0.37f;
            float viaMul = x * BitConverter.Int32BitsToSingle(0x3C8EFA35);
            Assert.Equal(Bits(viaMul), Bits(FloatMath.ToRadians(x)));
            if (Bits(viaMul) != Bits(x * MathF.PI / 180f)) seen++;
        }
        Assert.True(seen > 0, "test inputs never distinguish multiply from divide");
    }

    [Fact]
    public void BuiltInDegreesToRadians_RoundsDifferently()
    {
        // float.DegreesToRadians computes (x * pi) / 180, which is why FloatMath keeps its own.
        int differ = 0;
        for (int i = 1; i < 2000; i++)
        {
            float x = i * 0.37f;
            if (Bits(float.DegreesToRadians(x)) != Bits(FloatMath.ToRadians(x))) differ++;
        }
        Assert.True(differ > 0);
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
    public void RoundHalfAway_Single(float x, float expected) => Assert.Equal(Bits(expected), Bits(MathF.Round(x, MidpointRounding.AwayFromZero)));

    [Fact]
    public void RoundHalfAway_KeepsSignOfZero()
    {
        Assert.Equal(Bits(-0f), Bits(MathF.Round(-0.4f, MidpointRounding.AwayFromZero)));
        Assert.Equal(Bits(0f), Bits(MathF.Round(0.4f, MidpointRounding.AwayFromZero)));
        Assert.Equal(Bits(-0.0), Bits(Math.Round(-0.4, MidpointRounding.AwayFromZero)));
        Assert.Equal(1.0, Math.Round(0.5, MidpointRounding.AwayFromZero));
        Assert.Equal(-3.0, Math.Round(-2.5, MidpointRounding.AwayFromZero));
        Assert.Equal(0.0, Math.Round(0.49999999999999994, MidpointRounding.AwayFromZero));
        Assert.True(float.IsNaN(MathF.Round(float.NaN, MidpointRounding.AwayFromZero)));
    }

    [Fact]
    public void MaxMin_IgnoreASingleNaN()
    {
        Assert.Equal(1f, float.MaxNumber(float.NaN, 1f));
        Assert.Equal(1f, float.MaxNumber(1f, float.NaN));
        Assert.Equal(1f, float.MinNumber(float.NaN, 1f));
        Assert.Equal(1f, float.MinNumber(1f, float.NaN));
        Assert.True(float.IsNaN(float.MaxNumber(float.NaN, float.NaN)));
        Assert.True(float.IsNaN(float.MinNumber(float.NaN, float.NaN)));
        Assert.Equal(3f, float.MaxNumber(-2f, 3f));
        Assert.Equal(-2f, float.MinNumber(-2f, 3f));
        Assert.Equal(float.NegativeInfinity, float.MinNumber(float.NegativeInfinity, 0f));

        Assert.Equal(1.0, double.MaxNumber(double.NaN, 1.0));
        Assert.Equal(1.0, double.MaxNumber(1.0, double.NaN));
        Assert.Equal(1.0, double.MinNumber(double.NaN, 1.0));
        Assert.Equal(1.0, double.MinNumber(1.0, double.NaN));
        Assert.True(double.IsNaN(double.MaxNumber(double.NaN, double.NaN)));

        // Math.Max propagates NaN instead, so it is not a substitute.
        Assert.True(float.IsNaN(Math.Max(float.NaN, 1f)));

        // The fold for the max of the lower partition starts at -inf.
        Assert.Equal(-5f, float.MaxNumber(float.NegativeInfinity, -5f));
    }

    [Theory]
    [InlineData(-1f, 3f, 2f)]
    [InlineData(5.5f, 2f, 1.5f)]
    [InlineData(5f, -3f, 2f)]
    [InlineData(-5f, -3f, 1f)]
    [InlineData(7f, 7f, 0f)]
    [InlineData(-370f, 360f, 350f)]
    public void EuclideanRemainder_Single(float x, float y, float expected) => Assert.Equal(expected, FloatMath.EuclideanRemainder(x, y));

    [Fact]
    public void EuclideanRemainder_Quirks()
    {
        // Tiny negative input rounds up to exactly |y|.
        Assert.Equal(360f, FloatMath.EuclideanRemainder(-1e-8f, 360f));
        Assert.Equal(6.2831855f, FloatMath.EuclideanRemainder(-1e-9f, 6.2831855f));
        // -0 % y is -0, and -0 < 0 is false, so -0 is returned unchanged.
        Assert.Equal(Bits(-0f), Bits(FloatMath.EuclideanRemainder(-0f, 3f)));
        Assert.Equal(Bits(-0.0), Bits(FloatMath.EuclideanRemainder(-0.0, 3.0)));
        Assert.Equal(350.0, FloatMath.EuclideanRemainder(-370.0, 360.0));
        Assert.Equal(360.0, FloatMath.EuclideanRemainder(-1e-15, 360.0));
        Assert.True(float.IsNaN(FloatMath.EuclideanRemainder(1f, 0f)));
    }

    [Fact]
    public void TotalOrder_Single_Order()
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
            Assert.Equal(0, FloatMath.TotalOrder(ordered[i], ordered[i]));
            for (int j = i + 1; j < ordered.Length; j++)
            {
                Assert.Equal(-1, FloatMath.TotalOrder(ordered[i], ordered[j]));
                Assert.Equal(1, FloatMath.TotalOrder(ordered[j], ordered[i]));
            }
        }
    }

    [Fact]
    public void TotalOrder_Double_Order()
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
            Assert.Equal(0, FloatMath.TotalOrder(ordered[i], ordered[i]));
            for (int j = i + 1; j < ordered.Length; j++)
            {
                Assert.Equal(-1, FloatMath.TotalOrder(ordered[i], ordered[j]));
                Assert.Equal(1, FloatMath.TotalOrder(ordered[j], ordered[i]));
            }
        }
    }

    [Fact]
    public void TotalOrder_DiffersFromCompareTo()
    {
        // float.CompareTo ties -0 with +0 and sorts every NaN first, so it is not totalOrder.
        Assert.Equal(0, (-0f).CompareTo(0f));
        Assert.Equal(-1, FloatMath.TotalOrder(-0f, 0f));
        float posNaN = BitConverter.Int32BitsToSingle(0x7FC00000);
        Assert.Equal(-1, posNaN.CompareTo(float.PositiveInfinity));
        Assert.Equal(1, FloatMath.TotalOrder(posNaN, float.PositiveInfinity));
    }

    [Fact]
    public void SignedSaturation_NotCreateSaturating()
    {
        // int/long.CreateSaturating map NaN to MinValue on net8.0 (0 from net9.0 on); the unsigned
        // ones and FloatMath.SaturateToInt32/64 give 0 on every runtime.
        Assert.Equal(0, FloatMath.SaturateToInt32(float.NaN));
        Assert.Equal(0L, FloatMath.SaturateToInt64(double.NaN));
#if NET9_0_OR_GREATER
        Assert.Equal(0, int.CreateSaturating(float.NaN));
#else
        Assert.Equal(int.MinValue, int.CreateSaturating(float.NaN));
#endif
    }

    [Fact]
    public void SaturatingCasts_Single()
    {
        Assert.Equal(0u, uint.CreateSaturating(float.NaN));
        Assert.Equal(0u, uint.CreateSaturating(-1f));
        Assert.Equal(0u, uint.CreateSaturating(float.NegativeInfinity));
        Assert.Equal(0u, uint.CreateSaturating(0.99f));
        Assert.Equal(2u, uint.CreateSaturating(2.9f));
        Assert.Equal(uint.MaxValue, uint.CreateSaturating(float.PositiveInfinity));
        Assert.Equal(uint.MaxValue, uint.CreateSaturating(4294967296f));
        Assert.Equal(4294967040u, uint.CreateSaturating(4294967040f)); // largest float below 2^32

        Assert.Equal(0, FloatMath.SaturateToInt32(float.NaN));
        Assert.Equal(-2, FloatMath.SaturateToInt32(-2.9f));
        Assert.Equal(int.MaxValue, FloatMath.SaturateToInt32(1e10f));
        Assert.Equal(int.MinValue, FloatMath.SaturateToInt32(-1e10f));
        Assert.Equal(int.MinValue, FloatMath.SaturateToInt32(-2147483648f));
        Assert.Equal(int.MaxValue, FloatMath.SaturateToInt32(float.PositiveInfinity));
        Assert.Equal(2147483520, FloatMath.SaturateToInt32(2147483520f));

        Assert.Equal((byte)0, byte.CreateSaturating(float.NaN));
        Assert.Equal((byte)255, byte.CreateSaturating(300f));
        Assert.Equal((byte)255, byte.CreateSaturating(255.9f));
        Assert.Equal((byte)0, byte.CreateSaturating(-3f));
        Assert.Equal((ushort)65535, ushort.CreateSaturating(1e6f));
        Assert.Equal((ushort)7, ushort.CreateSaturating(7.5f));

        Assert.Equal(0UL, ulong.CreateSaturating(float.NaN));
        Assert.Equal(ulong.MaxValue, ulong.CreateSaturating(1e20f));
        Assert.Equal(16777216UL, ulong.CreateSaturating(16777216f));
        Assert.Equal(0L, FloatMath.SaturateToInt64(float.NaN));
        Assert.Equal(long.MaxValue, FloatMath.SaturateToInt64(1e19f));
        Assert.Equal(long.MinValue, FloatMath.SaturateToInt64(-1e19f));
    }

    [Fact]
    public void SaturatingCasts_Double()
    {
        Assert.Equal(0u, uint.CreateSaturating(double.NaN));
        Assert.Equal(0u, uint.CreateSaturating(-0.5));
        Assert.Equal(4294967295u, uint.CreateSaturating(4294967295.9));
        Assert.Equal(uint.MaxValue, uint.CreateSaturating(4294967296.0));
        Assert.Equal(int.MaxValue, FloatMath.SaturateToInt32(2147483647.5));
        Assert.Equal(int.MinValue, FloatMath.SaturateToInt32(-2147483648.9));
        Assert.Equal(-2147483647, FloatMath.SaturateToInt32(-2147483647.9));
        Assert.Equal(0, FloatMath.SaturateToInt32(double.NaN));
        Assert.Equal(ulong.MaxValue, ulong.CreateSaturating(double.PositiveInfinity));
        Assert.Equal(0UL, ulong.CreateSaturating(double.NegativeInfinity));
        Assert.Equal(long.MaxValue, FloatMath.SaturateToInt64(9.3e18));
        Assert.Equal(long.MinValue, FloatMath.SaturateToInt64(double.NegativeInfinity));
        Assert.Equal(-12L, FloatMath.SaturateToInt64(-12.7));
    }
}
