// Ported to C# from tetra3 0.14.0 (src/solver/combinations.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Solver;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

public class CombinationsTests
{
    private static List<int[]> Collect(int k, ReadOnlySpan<int> items, int limit = int.MaxValue)
    {
        var bfc = new BreadthFirstCombinations(k, items);
        var output = new List<int[]>();
        var combo = new int[k];
        while (output.Count < limit && bfc.MoveNext(combo)) output.Add((int[])combo.Clone());
        return output;
    }

    [Fact]
    public void BfsCombinations_Complete()
    {
        // All C(5,3) = 10 combinations should be yielded
        int[] items = [10, 20, 30, 40, 50];
        List<int[]> combos = Collect(3, items);
        Assert.Equal(10, combos.Count);
        // First combo should be the 3 "brightest" (lowest index)
        Assert.Equal([10, 20, 30], combos[0]);
    }

    [Fact]
    public void BfsCombinations_Order()
    {
        // Combinations should come in order of increasing index sum
        int[] items = [0, 1, 2, 3, 4, 5];
        List<int[]> combos = Collect(4, items);
        Assert.Equal(15, combos.Count); // C(6,4) = 15

        // Verify sum ordering
        for (int i = 1; i < combos.Count; i++)
        {
            int prev = combos[i - 1].Sum();
            int cur = combos[i].Sum();
            Assert.True(prev <= cur, $"sums not in order: {prev} > {cur}");
        }
    }

    [Fact]
    public void BfsCombinations_EarlyStop()
    {
        // Should be able to take just a few without enumerating all
        int[] items = Enumerable.Range(0, 50).ToArray();
        List<int[]> first10 = Collect(4, items, limit: 10);
        Assert.Equal(10, first10.Count);
        Assert.Equal([0, 1, 2, 3], first10[0]);
    }

    [Fact]
    public void Bfs_TooFewItems()
    {
        int[] items = [1, 2];
        Assert.Empty(Collect(4, items));
    }

    // ── Our own tests ──

    /// <summary>All C(n,k) position combinations, sorted by (sum, positions lexicographically): the pop order of Rust's min-heap.</summary>
    private static List<int[]> ReferenceOrder(int n, int k)
    {
        var all = new List<int[]>();
        var c = new int[k];
        void Rec(int pos, int start)
        {
            if (pos == k)
            {
                all.Add((int[])c.Clone());
                return;
            }
            for (int v = start; v < n; v++)
            {
                c[pos] = v;
                Rec(pos + 1, v + 1);
            }
        }
        Rec(0, 0);
        all.Sort((a, b) =>
        {
            int s = a.Sum().CompareTo(b.Sum());
            if (s != 0) return s;
            for (int i = 0; i < k; i++)
            {
                int d = a[i].CompareTo(b[i]);
                if (d != 0) return d;
            }
            return 0;
        });
        return all;
    }

    // The golden gates the exact BFS order, not just non-decreasing sums.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 7)]
    [InlineData(2, 9)]
    [InlineData(3, 5)]
    [InlineData(3, 12)]
    [InlineData(4, 4)]
    [InlineData(4, 6)]
    [InlineData(4, 13)]
    [InlineData(4, 24)]
    public void PopOrder_IsSumThenLexicographic(int k, int n)
    {
        // Items are distinct and non-monotone so positions → items mapping is checked too.
        int[] items = new int[n];
        for (int i = 0; i < n; i++) items[i] = (i * 37 % 101) + 1000;
        List<int[]> got = Collect(k, items);
        List<int[]> expected = ReferenceOrder(n, k);
        Assert.Equal(expected.Count, got.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            int[] want = expected[i].Select(p => items[p]).ToArray();
            Assert.True(want.SequenceEqual(got[i]), $"k={k} n={n} #{i}: [{string.Join(",", got[i])}] != [{string.Join(",", want)}]");
        }
    }

    [Fact]
    public void Reset_ReusesAndRepeatsExactly()
    {
        int[] a = Enumerable.Range(0, 20).Select(i => i * 3).ToArray();
        int[] b = [7, 5, 3, 1, 9];
        var bfc = new BreadthFirstCombinations(4, a);
        var combo = new int[4];
        for (int i = 0; i < 100; i++) Assert.True(bfc.MoveNext(combo));

        bfc.Reset(b);
        var afterReset = new List<int[]>();
        while (bfc.MoveNext(combo)) afterReset.Add((int[])combo.Clone());
        List<int[]> fresh = Collect(4, b);
        Assert.Equal(fresh.Count, afterReset.Count);
        for (int i = 0; i < fresh.Count; i++) Assert.Equal(fresh[i], afterReset[i]);
        Assert.False(bfc.MoveNext(combo));
    }

    [Fact]
    public void WarmIterator_DoesNotAllocate()
    {
        int[] items = Enumerable.Range(0, 24).ToArray();
        var bfc = new BreadthFirstCombinations(4, items);
        Span<int> combo = stackalloc int[4];
        while (bfc.MoveNext(combo))
        {
        }

        bfc.Reset(items);
        long before = GC.GetAllocatedBytesForCurrentThread();
        int count = 0;
        while (bfc.MoveNext(combo)) count++;
        bfc.Reset(items);
        while (bfc.MoveNext(combo)) count++;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(2 * 10626, count); // C(24,4)
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void InvalidArguments_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BreadthFirstCombinations(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BreadthFirstCombinations(BreadthFirstCombinations.MaxK + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BreadthFirstCombinations(4, new int[BreadthFirstCombinations.MaxItems + 1]));
        var bfc = new BreadthFirstCombinations(4, [1, 2, 3, 4]);
        Assert.Throws<ArgumentOutOfRangeException>(() => bfc.MoveNext(new int[3]));
    }

    [Fact]
    public void MaxItems_LastPositionsReachable()
    {
        // 16-bit position packing at the boundary: n = 65536, the largest position 65535 is produced.
        int n = BreadthFirstCombinations.MaxItems;
        int[] items = Enumerable.Range(0, n).ToArray();
        var bfc = new BreadthFirstCombinations(1, items);
        var combo = new int[1];
        int count = 0;
        int last = -1;
        while (bfc.MoveNext(combo))
        {
            Assert.Equal(count, combo[0]);
            last = combo[0];
            count++;
        }
        Assert.Equal(n, count);
        Assert.Equal(n - 1, last);
    }
}
