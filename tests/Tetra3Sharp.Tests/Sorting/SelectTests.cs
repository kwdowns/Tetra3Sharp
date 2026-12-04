using Tetra3Sharp.Sorting;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Sorting;

public class SelectTests
{
    private static float[] RandomFloats(Rng rng, int n, bool specials)
    {
        var v = new float[n];
        for (int i = 0; i < n; i++)
        {
            // Few distinct values so ties are common.
            v[i] = MathF.Floor(rng.Unit() * 10f) - 5f;
            if (specials)
            {
                uint r = (uint)(rng.NextU64() % 16);
                v[i] = r switch
                {
                    0 => float.NaN,
                    1 => -0f,
                    2 => 0f,
                    3 => float.NegativeInfinity,
                    4 => float.PositiveInfinity,
                    5 => BitConverter.Int32BitsToSingle(unchecked((int)0xFFC00000)),
                    _ => v[i],
                };
            }
        }
        return v;
    }

    private static void AssertSelected(float[] original, int k)
    {
        float[] sorted = (float[])original.Clone();
        Array.Sort(sorted, FloatMath.TotalOrder);
        float[] v = (float[])original.Clone();
        float got = Select.Nth(v, k);

        Assert.Equal(BitConverter.SingleToUInt32Bits(sorted[k]), BitConverter.SingleToUInt32Bits(got));
        Assert.Equal(BitConverter.SingleToUInt32Bits(got), BitConverter.SingleToUInt32Bits(v[k]));
        for (int i = 0; i < k; i++) Assert.True(FloatMath.TotalOrder(v[i], got) <= 0);
        for (int i = k + 1; i < v.Length; i++) Assert.True(FloatMath.TotalOrder(v[i], got) >= 0);

        // A permutation of the input.
        float[] after = (float[])v.Clone();
        Array.Sort(after, FloatMath.TotalOrder);
        for (int i = 0; i < after.Length; i++)
        {
            Assert.Equal(BitConverter.SingleToUInt32Bits(sorted[i]), BitConverter.SingleToUInt32Bits(after[i]));
        }
    }

    [Fact]
    public void Nth_MatchesFullSort_AllIndices_SmallAndMedium()
    {
        var rng = new Rng(7);
        foreach (int n in new[] { 1, 2, 3, 5, 16, 17, 18, 33, 64, 100, 257 })
        {
            for (int trial = 0; trial < 3; trial++)
            {
                float[] v = RandomFloats(rng, n, specials: trial == 2);
                for (int k = 0; k < n; k++) AssertSelected(v, k);
            }
        }
    }

    [Fact]
    public void Nth_LargeRandom_AndContinuousValues()
    {
        var rng = new Rng(99);
        var v = new float[5000];
        for (int i = 0; i < v.Length; i++) v[i] = rng.Gauss();
        foreach (int k in new[] { 0, 1, 2499, 2500, 4998, 4999 }) AssertSelected(v, k);
    }

    [Fact]
    public void Nth_AllEqual_IsFastAndCorrect()
    {
        var v = new float[2_000_000];
        Array.Fill(v, 3f);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(3f, Select.Nth(v, v.Length / 2));
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 2000, $"all-equal select took {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Nth_SortedAndReversed_Inputs()
    {
        foreach (bool reverse in new[] { false, true })
        {
            var v = new float[1000];
            for (int i = 0; i < v.Length; i++) v[i] = reverse ? -i : i;
            AssertSelected(v, 500);
            AssertSelected(v, 0);
            AssertSelected(v, 999);
        }
    }

    [Fact]
    public void Nth_SignedZeros_TotalOrder()
    {
        float[] v = [0f, -0f, 0f, -0f, 1f, -1f];
        // Sorted by total_cmp: -1, -0, -0, +0, +0, 1.
        Assert.Equal(BitConverter.SingleToUInt32Bits(-0f), BitConverter.SingleToUInt32Bits(Select.Nth((float[])v.Clone(), 2)));
        Assert.Equal(BitConverter.SingleToUInt32Bits(0f), BitConverter.SingleToUInt32Bits(Select.Nth((float[])v.Clone(), 3)));
    }

    [Fact]
    public void Nth_Double_MedianMadStyle()
    {
        // stats.rs median_mad_basic: [1, 2, 3, 4, 100] -> median 3, then |dev| median 1.
        double[] v = [1.0, 2.0, 3.0, 4.0, 100.0];
        int mid = v.Length / 2;
        double median = Select.Nth(v, mid);
        Assert.Equal(3.0, median);
        for (int i = 0; i < v.Length; i++) v[i] = Math.Abs(v[i] - median);
        Assert.Equal(1.0, Select.Nth(v, mid));

        // stats.rs median_mad_tolerates_nan. Rust's f64::NAN is the positive quiet NaN and sorts
        // last under total_cmp; .NET's double.NaN has the sign bit set and sorts first.
        double rustNaN = BitConverter.Int64BitsToDouble(0x7FF8000000000000L);
        double[] withNaN = [1.0, rustNaN, 2.0, 3.0];
        Assert.Equal(3.0, Select.Nth(withNaN, 2));
        double[] withDotNetNaN = [1.0, double.NaN, 2.0, 3.0];
        Assert.True(double.IsNegative(double.NaN));
        Assert.Equal(2.0, Select.Nth(withDotNetNaN, 2));
    }

    [Fact]
    public void Nth_OutOfRange_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Select.Nth(new float[3], 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => Select.Nth(Array.Empty<double>(), 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Select.Nth(new float[3], -1));
    }
}
