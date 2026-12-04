using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Solver;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

// pattern.rs has no unit tests of its own; these are ours.
public class PatternTests
{
    [Fact]
    public void Constants()
    {
        Assert.Equal(4, Pattern.PatternSize);
        Assert.Equal(6, Pattern.NumEdges);
        Assert.Equal(5, Pattern.NumEdgeRatios);
        // MAGIC_RAND = 2654435761, observed through HashToIndex.
        Assert.Equal(2654435761UL, Pattern.HashToIndex(1, ulong.MaxValue));
    }

    [Fact]
    public void AngleFromDistance_ClampsAndInverts()
    {
        Assert.Equal(0f, Pattern.AngleFromDistance(0f));
        Assert.Equal(2f * MathF.Asin(1f), Pattern.AngleFromDistance(2f));
        Assert.Equal(2f * MathF.Asin(1f), Pattern.AngleFromDistance(5f));
        Assert.Equal(2f * MathF.Asin(-1f), Pattern.AngleFromDistance(-3f));
        Assert.True(float.IsNaN(Pattern.AngleFromDistance(float.NaN)));
        float theta = 0.1f;
        float chord = 2f * MathF.Sin(theta / 2f);
        Assert.Equal(theta, Pattern.AngleFromDistance(chord), 1e-6f);
    }

    private static Float3 Unit(float ra, float dec) =>
        new(MathF.Cos(ra) * MathF.Cos(dec), MathF.Sin(ra) * MathF.Cos(dec), MathF.Sin(dec));

    [Fact]
    public void SortedEdgeAngles_PairOrderAndSort()
    {
        Float3[] v = [Unit(0f, 0f), Unit(0.01f, 0f), Unit(0f, 0.03f), Unit(0.05f, 0.02f)];
        Span<float> edges = stackalloc float[6];
        Pattern.ComputeSortedEdgeAngles(v, edges);

        // Naive reference with the same float expression per pair.
        var expected = new List<float>();
        for (int i = 0; i < 4; i++)
        {
            for (int j = i + 1; j < 4; j++)
            {
                float dx = v[i].X - v[j].X;
                float dy = v[i].Y - v[j].Y;
                float dz = v[i].Z - v[j].Z;
                expected.Add(2f * MathF.Asin(Math.Clamp(0.5f * MathF.Sqrt((dx * dx) + (dy * dy) + (dz * dz)), -1f, 1f)));
            }
        }
        expected.Sort();
        Assert.Equal(expected.ToArray(), edges.ToArray());
        for (int i = 1; i < 6; i++) Assert.True(edges[i - 1] <= edges[i]);
    }

    [Fact]
    public void EdgeRatios_DivideByLargest_ZeroWhenDegenerate()
    {
        Span<float> r = stackalloc float[5];
        Pattern.ComputeEdgeRatios([1f, 2f, 3f, 4f, 5f, 8f], r);
        Assert.Equal(new[] { 1f / 8f, 2f / 8f, 3f / 8f, 4f / 8f, 5f / 8f }, r.ToArray());

        r.Fill(9f);
        Pattern.ComputeEdgeRatios([0f, 0f, 0f, 0f, 0f, 0f], r);
        Assert.Equal(new float[5], r.ToArray());
    }

    [Fact]
    public void PatternKey_SingleMultiplyThenSaturatingTruncation()
    {
        Span<uint> key = stackalloc uint[5];
        Pattern.ComputePatternKey([0f, 0.5f, 0.999f, 1f, float.NaN], 50, key);
        Assert.Equal(new uint[] { 0, 25, 49, 50, 0 }, key.ToArray());

        Pattern.ComputePatternKey([-0.1f, float.PositiveInfinity, 0.3f, 0.7f, 0.07f], 100, key);
        // 0.3f * 100f = 30.000002f → 30; 0.7f * 100f = 70f; 0.07f * 100f = 7.0000005f → 7.
        Assert.Equal(new uint[] { 0, uint.MaxValue, (uint)(0.3f * 100f), (uint)(0.7f * 100f), (uint)(0.07f * 100f) }, key.ToArray());
    }

    [Fact]
    public void PatternKeyHash_PolynomialWrapping()
    {
        Assert.Equal(1UL + (2UL * 10) + (3UL * 100) + (4UL * 1000) + (5UL * 10000), Pattern.ComputePatternKeyHash([1, 2, 3, 4, 5], 10));
        Assert.Equal(0UL, Pattern.ComputePatternKeyHash([0, 0, 0, 0, 0], 50));

        // Wrapping: bins = 2^20, so bins^4 = 2^80 wraps to 0 and key[4] drops out.
        const uint Bins = 1u << 20;
        ulong h = Pattern.ComputePatternKeyHash([1, 1, 1, 1, 7], Bins);
        Assert.Equal(1UL + (1UL << 20) + (1UL << 40) + (1UL << 60), h);
        ulong big = Pattern.ComputePatternKeyHash([uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue], uint.MaxValue);
        ulong expected = 0;
        ulong factor = 1;
        for (int i = 0; i < 5; i++)
        {
            expected = unchecked(expected + (uint.MaxValue * factor));
            factor = unchecked(factor * uint.MaxValue);
        }
        Assert.Equal(expected, big);
    }

    [Fact]
    public void HashToIndex_WrappingMultiplyModulo()
    {
        Assert.Equal(2654435761UL * 12345 % 1009, Pattern.HashToIndex(12345, 1009));
        ulong hash = 0xFEDC_BA98_7654_3210;
        UInt128 wide = (UInt128)hash * 2654435761UL;
        ulong wrapped = (ulong)(wide & ulong.MaxValue);
        Assert.Equal(wrapped % 1_518_127, Pattern.HashToIndex(hash, 1_518_127));
        Assert.Throws<DivideByZeroException>(() => Pattern.HashToIndex(1, 0));
    }

    [Fact]
    public void CentroidSort_AscendingDistance_StableOnTies()
    {
        // A square with one star at its centre: the centre is nearest; the corners tie and keep input order.
        Float3[] vecs =
        [
            new(1f, 1f, 0f),
            new(-1f, 1f, 0f),
            new(0f, 0f, 0f),
            new(-1f, -1f, 0f),
            new(1f, -1f, 0f),
        ];
        Span<uint> pat = [4, 0, 2, 1];
        Pattern.SortPatternByCentroidDistance(pat, vecs);
        // Centroid = (0.75+... )/4: x = (1 + 0 + 1 - 1)/4 = 0.25, y = (-1 + 1 + 0 + 1)/4 = 0.25.
        // d²: star4 (0.75,-1.25) = 2.125; star0 (0.75,0.75) = 1.125; star2 = 0.125; star1 (-1.25,0.75) = 2.125.
        Assert.Equal(new uint[] { 2, 0, 4, 1 }, pat.ToArray());

        Span<int> local = [3, 2, 1, 0];
        Float3[] same = [new(0f, 0f, 1f), new(0f, 0f, 1f), new(0f, 0f, 1f), new(0f, 0f, 1f)];
        unsafe
        {
            fixed (Float3* v = same)
            {
                Pattern.SortPatternByCentroidDistance(local, new SpanVectorSourceInt32(v, same.Length));
            }
        }
        int[] unchanged = [3, 2, 1, 0];
        Assert.Equal(unchanged, local.ToArray());
    }

    [Fact]
    public void CentroidSort_MatchesComparatorRecomputation_OnRandomPatterns()
    {
        var rng = new Rng(0x5eed_1234);
        var vecs = new Float3[64];
        for (int i = 0; i < vecs.Length; i++)
        {
            vecs[i] = rng.Direction();
        }
        Span<uint> pat = stackalloc uint[4];
        for (int trial = 0; trial < 2000; trial++)
        {
            for (int i = 0; i < 4; i++) pat[i] = (uint)(rng.NextU64() % 64);
            uint[] reference = pat.ToArray();
            float cx = 0f, cy = 0f, cz = 0f;
            foreach (uint idx in reference)
            {
                cx += vecs[idx].X;
                cy += vecs[idx].Y;
                cz += vecs[idx].Z;
            }
            cx /= 4f;
            cy /= 4f;
            cz /= 4f;
            float D(uint idx)
            {
                float a = vecs[idx].X - cx, b = vecs[idx].Y - cy, c = vecs[idx].Z - cz;
                return (a * a) + (b * b) + (c * c);
            }
            // Stable reference: order by (distance, original position).
            uint[] expected = reference
                .Select((idx, pos) => (idx, pos))
                .OrderBy(t => D(t.idx))
                .ThenBy(t => t.pos)
                .Select(t => t.idx)
                .ToArray();
            Pattern.SortPatternByCentroidDistance(pat, vecs);
            Assert.Equal(expected, pat.ToArray());
        }
    }

    [Fact]
    public void Primes()
    {
        static bool Naive(ulong n)
        {
            if (n < 2) return false;
            for (ulong d = 2; d * d <= n; d++)
            {
                if (n % d == 0) return false;
            }
            return true;
        }
        for (ulong n = 0; n < 5000; n++) Assert.Equal(Naive(n), Pattern.IsPrime(n));

        Assert.Equal(2UL, Pattern.NextPrime(0));
        Assert.Equal(2UL, Pattern.NextPrime(2));
        Assert.Equal(3UL, Pattern.NextPrime(3));
        Assert.Equal(5UL, Pattern.NextPrime(4));
        Assert.Equal(1009UL, Pattern.NextPrime(1000));
        Assert.Equal(1009UL, Pattern.NextPrime(1009));
        for (ulong n = 3; n < 3000; n++)
        {
            ulong p = Pattern.NextPrime(n);
            Assert.True(p >= n && Naive(p));
            for (ulong q = n; q < p; q++) Assert.False(Naive(q));
        }
        // n_slots for the oracle band DBs: next_prime(2 * 759062).
        ulong slots = Pattern.NextPrime(2 * 759_062UL);
        Assert.True(Naive(slots) && slots >= 1_518_124);
    }
}
