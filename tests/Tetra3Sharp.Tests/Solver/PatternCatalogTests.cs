// Ported to C# from tetra3 0.14.0 (src/solver/pattern_catalog.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Solver;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

public class PatternCatalogTests
{
    internal static PatternEntry Entry(uint k) =>
        new(k, k + 1, k + 2, k + 3, 0.01f * k, (ushort)(0x1000 + k));

    internal static PatternEntry[] Dense(int n, int[] occupied)
    {
        var d = new PatternEntry[n];
        for (int k = 0; k < occupied.Length; k++) d[occupied[k]] = Entry((uint)k + 1);
        return d;
    }

    public static TheoryData<int, int[]> BlockBoundaryCases => new()
    {
        { 0, [] },
        { 1, [0] },
        { 447, [0, 63, 64, 446] },
        { 448, [447] },
        { 449, [447, 448] },
        { 2000, [0, 5, 63, 64, 447, 448, 449, 895, 896, 1999] },
    };

    [Theory]
    [MemberData(nameof(BlockBoundaryCases))]
    public void Get_MatchesDenseAcrossBlockBoundaries(int n, int[] occ)
    {
        PatternEntry[] d = Dense(n, occ);
        PatternCatalog cat = PatternCatalog.FromDense(d);
        Assert.Equal(n, cat.Length);
        Assert.Equal(occ.Length, cat.NumOccupied);
        for (int i = 0; i < d.Length; i++)
        {
            PatternEntry? expected = d[i].IsEmpty ? null : d[i];
            Assert.True(expected == cat.Get(i), $"n={n} slot {i}");
        }
        Assert.Equal(d, cat.ToDense());
    }

    [Fact]
    public void Build_PlacesEntriesWhereDenseProbingWould()
    {
        // Reference: the dense quadratic-probing insert generation used to do.
        const int N = 1009;
        var d = new PatternEntry[N];
        var items = new (ulong, PatternEntry)[500];
        for (uint k = 0; k < 500; k++) items[k] = ((ulong)k * 7919 % 97, Entry(k + 1)); // heavy collisions
        foreach ((ulong h, PatternEntry e) in items)
        {
            ulong c = 0;
            while (true)
            {
                int i = (int)((h + (c * c)) % N);
                if (d[i].IsEmpty)
                {
                    d[i] = e;
                    break;
                }
                c++;
            }
        }
        Assert.Equal(PatternCatalog.FromDense(d), PatternCatalog.Build(N, items));
    }

    [Fact]
    public void Get_PastTheEnd_Throws()
    {
        PatternCatalog cat = PatternCatalog.FromDense(Dense(10, [9]));
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => cat.Get(10));
        Assert.Contains("past a 10-slot table", ex.Message, StringComparison.Ordinal);
    }

    // ── Our own tests ──

    [Fact]
    public void Build_SpanAndEnumerableAgree_AndIterIsSlotOrder()
    {
        const int N = 2003; // spans 5 rank blocks
        var items = new List<(ulong, PatternEntry)>();
        for (uint k = 0; k < 900; k++) items.Add((Pattern.HashToIndex((ulong)k * 1_000_003, N), Entry(k + 1)));
        PatternCatalog a = PatternCatalog.Build(N, items.ToArray());
        PatternCatalog b = PatternCatalog.Build(N, items);
        Assert.Equal(a, b);
        Assert.Equal(900, a.NumOccupied);

        int prev = -1;
        int count = 0;
        PatternEntry[] dense = a.ToDense();
        foreach ((int slot, PatternEntry e) in a.Iter())
        {
            Assert.True(slot > prev);
            Assert.Equal(dense[slot], e);
            prev = slot;
            count++;
        }
        Assert.Equal(900, count);
        Assert.Equal(a.PackedEntries().ToArray(), a.Iter().Select(t => t.Entry).ToArray());
    }

    [Fact]
    public void Build_FullTable_Throws()
    {
        var items = new (ulong, PatternEntry)[] { (0, Entry(1)), (1, Entry(2)), (2, Entry(3)) };
        var ex = Assert.Throws<InvalidOperationException>(() => PatternCatalog.Build(2, items));
        Assert.Contains("hash table is full", ex.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => PatternCatalog.Build(0, items));
        Assert.Equal(0, PatternCatalog.Build(0, Array.Empty<(ulong, PatternEntry)>()).Length);
    }

    [Fact]
    public void PackedRecord_LayoutIsLittleEndian22Bytes()
    {
        var e = new PatternEntry(0x04030201, 0x08070605, 0x0C0B0A09, 0x100F0E0D, BitConverter.Int32BitsToSingle(0x14131211), 0x1615);
        PatternCatalog cat = PatternCatalog.FromDense([PatternEntry.Empty, e]);
        byte[] expected = new byte[22];
        for (int i = 0; i < 22; i++) expected[i] = (byte)(i + 1);
        Assert.Equal(expected, cat.PackedBytes.ToArray());
        Assert.Equal(e, PatternCatalog.ReadPacked(expected));
    }

    [Fact]
    public void FromParts_SharedBuffer_EqualsOwned()
    {
        PatternCatalog owned = PatternCatalog.FromDense(Dense(1000, [0, 5, 63, 64, 127, 128, 447, 448, 500, 999]));
        byte[] bitmap = owned.BitmapBytes();
        ulong[] words = new ulong[bitmap.Length / 8];
        for (int i = 0; i < words.Length; i++) words[i] = BitConverter.ToUInt64(bitmap, i * 8);

        byte[] file = new byte[7 + owned.PackedBytes.Length + 3];
        owned.PackedBytes.CopyTo(file.AsSpan(7));
        PatternCatalog shared = PatternCatalog.FromParts(1000, words, PackedStore.Shared(file, 7, owned.PackedBytes.Length));
        Assert.True(shared.SharesBuffer);
        Assert.False(owned.SharesBuffer);
        Assert.Equal(owned, shared);
        Assert.Equal(owned.ToDense(), shared.ToDense());
    }

    [Fact]
    public void MaxStarIndex_AndHeapBytes()
    {
        Assert.Null(PatternCatalog.FromDense(new PatternEntry[50]).MaxStarIndex());
        PatternEntry[] d = new PatternEntry[900];
        d[3] = new PatternEntry(9, 2, 70, 1, 0.1f, 1);
        d[800] = new PatternEntry(5, 6, 7, 8, 0.1f, 2);
        PatternCatalog cat = PatternCatalog.FromDense(d);
        Assert.Equal(70u, cat.MaxStarIndex());
        // 900 slots → 15 words → 3 rank blocks of 64 B, plus 2 × 22 packed bytes.
        Assert.Equal((3 * 64) + 44, cat.HeapBytes);
        Assert.False(cat.IsEmpty);
        Assert.True(PatternCatalog.FromDense([]).IsEmpty);
    }

    [Fact]
    public void TryGet_DoesNotAllocate()
    {
        PatternCatalog cat = PatternCatalog.FromDense(Dense(2000, [0, 5, 63, 64, 447, 448, 449, 895, 896, 1999]));
        int found = 0;
        for (int i = 0; i < 2000; i++)
        {
            if (cat.TryGet(i, out _)) found++;
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        uint sum = 0;
        for (int i = 0; i < 2000; i++)
        {
            if (cat.TryGet(i, out PatternEntry e)) sum += e.StarIndex(0);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(10, found);
        Assert.Equal(55u, sum); // k = 1..10
    }

    [Fact]
    public void Entry_EqualityFollowsRustPartialEq()
    {
        Assert.True(PatternEntry.Empty.IsEmpty);
        Assert.True(new PatternEntry(0, 0, 0, 0, 0.5f, 7).IsEmpty);
        Assert.False(new PatternEntry(0, 0, 0, 1, 0f, 0).IsEmpty);
        Assert.Equal(new PatternEntry(1, 2, 3, 4, 0f, 1), new PatternEntry(1, 2, 3, 4, -0f, 1));
        Assert.NotEqual(new PatternEntry(1, 2, 3, 4, float.NaN, 1), new PatternEntry(1, 2, 3, 4, float.NaN, 1));
        Assert.Equal(new uint[] { 1, 2, 3, 4 }, new PatternEntry(1, 2, 3, 4, 0f, 1).StarIndices.ToArray());
    }
}
