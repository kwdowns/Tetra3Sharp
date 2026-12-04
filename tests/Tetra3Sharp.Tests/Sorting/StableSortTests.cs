using Tetra3Sharp.Sorting;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Sorting;

public class StableSortTests
{
    private readonly record struct Item(float Key, int Tag);

    private readonly struct ByKey : IComparer<Item>
    {
        public int Compare(Item x, Item y) => default(NaNEqualComparer).Compare(x.Key, y.Key);
    }

    private readonly struct ByKeyDesc : IComparer<Item>
    {
        public int Compare(Item x, Item y) => default(NaNEqualDescendingComparer).Compare(x.Key, y.Key);
    }

    private static Item[] RandomItems(Rng rng, int n)
    {
        var items = new Item[n];
        for (int i = 0; i < n; i++)
        {
            float key = MathF.Floor(rng.Unit() * 7f) - 3f;
            if (key == 0f && (rng.NextU64() & 1) == 0) key = -0f; // ties -0 with +0
            items[i] = new Item(key, i);
        }
        return items;
    }

    [Fact]
    public void Sort_IsStable_MatchesLinqOrderBy()
    {
        var rng = new Rng(3);
        foreach (int n in new[] { 0, 1, 2, 19, 20, 21, 40, 41, 100, 1000, 4097 })
        {
            Item[] items = RandomItems(rng, n);
            Item[] expected = items.OrderBy(x => x.Key).ToArray(); // LINQ OrderBy is stable
            Item[] expectedDesc = items.OrderByDescending(x => x.Key).ToArray();

            Item[] a = (Item[])items.Clone();
            StableSort.Sort(a.AsSpan(), default(ByKey));
            Assert.Equal(expected.Select(x => x.Tag), a.Select(x => x.Tag));

            Item[] b = (Item[])items.Clone();
            StableSort.Sort(b.AsSpan(), new Item[n].AsSpan(), default(ByKeyDesc));
            Assert.Equal(expectedDesc.Select(x => x.Tag), b.Select(x => x.Tag));
        }
    }

    [Fact]
    public void PartialOrder_TiesSignedZeros_KeepsInputOrder()
    {
        Item[] items = [new(0f, 0), new(-0f, 1), new(0f, 2), new(-1f, 3), new(-0f, 4)];
        StableSort.Sort(items.AsSpan(), default(ByKey));
        int[] expected = [3, 0, 1, 2, 4];
        Assert.Equal(expected, items.Select(x => x.Tag));
    }

    [Fact]
    public void Sort_WithNaNKeys_DoesNotThrow_AndKeepsAllItems()
    {
        var rng = new Rng(11);
        Item[] items = RandomItems(rng, 500);
        for (int i = 0; i < items.Length; i += 7) items[i] = items[i] with { Key = float.NaN };
        StableSort.Sort(items.AsSpan(), default(ByKey));
        Assert.Equal(Enumerable.Range(0, 500), items.Select(x => x.Tag).Order());
    }

    [Fact]
    public void SortIndicesByKey_IsKeyThenIndex()
    {
        var rng = new Rng(5);
        foreach (int n in new[] { 0, 1, 7, 20, 21, 333 })
        {
            var keys = new double[n];
            for (int i = 0; i < n; i++) keys[i] = Math.Floor(rng.UnitF64() * 5.0);

            var idx = new int[n];
            StableSort.SortIndicesByKey<double, NaNEqualComparer>(keys, idx, default);
            Assert.Equal(Enumerable.Range(0, n).OrderBy(i => keys[i]).ThenBy(i => i), idx);

            var idxDesc = new int[n];
            StableSort.SortIndicesByKey<double, NaNEqualDescendingComparer>(keys, idxDesc, new int[n], default);
            Assert.Equal(Enumerable.Range(0, n).OrderByDescending(i => keys[i]).ThenBy(i => i), idxDesc);
        }
    }

    [Fact]
    public void SortIndicesByKey_TotalOrder_SeparatesSignedZeros()
    {
        float[] keys = [0f, -0f, 1f, -0f];
        var idx = new int[keys.Length];
        StableSort.SortIndicesByKey<float, TotalOrderComparer>(keys, idx, default);
        int[] total = [1, 3, 0, 2];
        Assert.Equal(total, idx);

        StableSort.SortIndicesByKey<float, NaNEqualComparer>(keys, idx, default);
        int[] partial = [0, 1, 3, 2];
        Assert.Equal(partial, idx);
    }

    [Fact]
    public void Sort_WithScratch_DoesNotAllocate()
    {
        var rng = new Rng(8);
        Item[] items = RandomItems(rng, 2000);
        var scratch = new Item[2000];
        StableSort.Sort(items.AsSpan(), scratch.AsSpan(), default(ByKey)); // warm up
        items = RandomItems(rng, 2000);
        long before = GC.GetAllocatedBytesForCurrentThread();
        StableSort.Sort(items.AsSpan(), scratch.AsSpan(), default(ByKey));
        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0, after - before);
    }
}
