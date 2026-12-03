// Ported to C# from tetra3 0.14.0 (src/solver/pattern_wire.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Globalization;
using Tetra3Sharp.Format;
using Tetra3Sharp.Solver;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

public class PatternWireTests
{
    private static PatternCatalog Table(int n, int[] occupied) =>
        PatternCatalog.FromDense(PatternCatalogTests.Dense(n, occupied));

    private static byte[] Serialize(PatternCatalog cat)
    {
        var w = new PostcardWriter();
        PatternWire.Write(w, cat);
        return w.ToArray();
    }

    private static PatternCatalog Deserialize(byte[] bytes)
    {
        var r = new PostcardReader(bytes);
        return PatternWire.Read(ref r);
    }

    private static PatternCatalog Roundtrip(PatternCatalog cat) => Deserialize(Serialize(cat));

    public static TheoryData<int, int[]> OddSizes => new()
    {
        { 0, [] },
        { 1, [0] },
        { 63, [0, 62] },
        { 64, [63] },
        { 65, [64] },
        { 1000, [0, 5, 63, 64, 127, 128, 500, 999] },
    };

    [Theory]
    [MemberData(nameof(OddSizes))]
    public void RoundtripsOddSizesAndEdges(int n, int[] occupied)
    {
        PatternCatalog cat = Table(n, occupied);
        Assert.Equal(cat, Roundtrip(cat));
    }

    [Fact]
    public void DenseTableRoundtrips()
    {
        const int n = 70_000;
        var occ = new List<int>();
        for (int i = 0; i < n; i++)
        {
            if (i % 3 != 1) occ.Add(i);
        }
        PatternCatalog cat = Table(n, [.. occ]);
        Assert.Equal(cat, Roundtrip(cat));
    }

    [Fact]
    public void PackedSectionIsSmallerThanTheTable()
    {
        int[] occ = new int[5_000];
        for (int i = 0; i < occ.Length; i++) occ[i] = i;
        byte[] bytes = Serialize(Table(10_000, occ));
        // 5000 × 22 + bitmap 1256 + small framing.
        Assert.True(
            bytes.Length < (5_000 * PatternCatalog.PackedEntryBytes) + 2_000,
            bytes.Length.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void BitLayoutIsLittleEndianWords()
    {
        byte[] bitmap = Table(130, [5, 64, 129]).BitmapBytes();
        Assert.Equal(24, bitmap.Length);
        Assert.Equal(1 << 5, bitmap[0]);
        Assert.Equal(1, bitmap[8]);
        Assert.Equal(1 << 1, bitmap[16]);
    }

    private static byte[] Encode(ulong nSlots, ReadOnlySpan<byte> bitmap, ReadOnlySpan<byte> packed)
    {
        var w = new PostcardWriter();
        w.WriteU64(nSlots);
        w.WriteBytes(bitmap);
        w.WriteBytes(packed);
        return w.ToArray();
    }

    [Fact]
    public void TamperedSectionsAreErrorsNotPanics()
    {
        PatternCatalog cat = Table(100, [3, 70]);
        byte[] bitmap = cat.BitmapBytes();
        byte[] packed = cat.PackedBytes.ToArray();
        const int e = PatternCatalog.PackedEntryBytes;
        PatternCatalog ok = Deserialize(Encode(100, bitmap, packed));
        Assert.Equal(100, ok.Length);

        byte[] bitPastEnd = (byte[])bitmap.Clone();
        bitPastEnd[12] |= 1 << 7; // bit 103 of a 100-slot table
        byte[] sparse = new byte[(int)(((1UL << 20) + 63) / 64) * 8];
        sparse[0] = 1;
        byte[] extraEntry = [.. packed, .. packed.AsSpan(0, e)];

        (string What, byte[] Bytes)[] cases =
        [
            ("bitmap too short", Encode(100, bitmap.AsSpan(0, 8), packed)),
            ("bitmap too long", Encode(100, [.. bitmap, .. new byte[8]], packed)),
            ("packed not whole entries", Encode(100, bitmap, packed.AsSpan(0, e + 1))),
            ("fewer entries than bits", Encode(100, bitmap, packed.AsSpan(0, e))),
            ("more entries than bits", Encode(100, bitmap, extraEntry)),
            ("bit past the end", Encode(100, bitPastEnd, extraEntry)),
            ("absurdly sparse table", Encode(1UL << 20, sparse, packed.AsSpan(0, e))),
            ("truncated", Encode(100, bitmap, packed)[..20]),
        ];
        foreach ((string what, byte[] bytes) in cases)
        {
            var ex = Assert.Throws<PlateSolveException>(() => Deserialize(bytes));
            Assert.True(ex.Kind == PlateSolveErrorKind.Postcard, what + " should fail with a postcard error");
        }
    }

    // ── Ours: the unpack messages (Rust Err(String)) ──

    [Fact]
    public void UnpackReportsEachCheck()
    {
        PatternCatalog cat = Table(100, [3, 70]);
        byte[] bitmap = cat.BitmapBytes();
        byte[] packed = cat.PackedBytes.ToArray();
        static PackedStore Store() => PackedStore.Owned([]);

        Assert.Null(PatternWire.Unpack((ulong)int.MaxValue + 1, bitmap, packed, Store, out string? err));
        Assert.Contains("do not fit in memory", err, StringComparison.Ordinal);
        Assert.Null(PatternWire.Unpack(100, bitmap.AsSpan(0, 8), packed, Store, out err));
        Assert.Equal("pattern table: occupancy bitmap is 8 bytes, expected 16 for 100 slots", err);
        Assert.Null(PatternWire.Unpack(100, bitmap, packed.AsSpan(0, 23), Store, out err));
        Assert.Equal("pattern table: packed section of 23 bytes is not a whole number of 22-byte entries", err);
        Assert.Null(PatternWire.Unpack(100, bitmap, packed.AsSpan(0, 22), Store, out err));
        Assert.Equal("pattern table: bitmap marks 2 occupied slots but 1 entries are stored", err);
        byte[] past = (byte[])bitmap.Clone();
        past[12] |= 1 << 7;
        Assert.Null(PatternWire.Unpack(100, past, [.. packed, .. packed.AsSpan(0, 22)], Store, out err));
        Assert.Equal("pattern table: occupancy bit set past the end of the table", err);
        Assert.NotNull(PatternWire.Unpack(100, bitmap, packed, () => PackedStore.Owned(packed), out err));
        Assert.Null(err);
    }
}
