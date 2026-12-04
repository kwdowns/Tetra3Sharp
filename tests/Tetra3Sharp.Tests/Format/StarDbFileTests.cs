using System.Buffers.Binary;
using Tetra3Sharp.Format;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Solver;
using Tetra3Sharp.Tests.Solver;
using Xunit;

namespace Tetra3Sharp.Tests.Format;

/// <summary>T3M v1 on a tiny database: layout, round trips, views, and every loader rejection.</summary>
public class StarDbFileTests
{
    private static readonly MappedBuildInfo Info = new()
    {
        SourceSha256 = Convert.FromHexString("bd65c23c14798175851682f2192b4698bc147162feea937a21a371184c1b8a90"),
        Tetra3Version = "0.14.0",
    };

    private static byte[] TinyBytes() => StarDbFile.ToBytes(DatabaseTests.TinyDb(), Info);

    private static long SectionOffset(byte[] file, MappedSection id) =>
        (long)BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(EntryAt(id) + 8));

    private static int EntryAt(MappedSection id) => StarDbFile.HeaderBytes + (((int)id - 1) * StarDbFile.SectionEntryBytes);

    [Fact]
    public void Layout_HeaderAndAlignedSections()
    {
        SolverDatabase db = DatabaseTests.TinyDb();
        byte[] f = StarDbFile.ToBytes(db, Info);
        Assert.Equal("T3MD"u8.ToArray(), f[..4]);
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(4)));
        Assert.Equal((ulong)f.Length, BinaryPrimitives.ReadUInt64LittleEndian(f.AsSpan(16)));

        MappedDatabaseHeader h = StarDbFile.ReadHeader(f, f.Length);
        Assert.Equal(Info.SourceSha256, h.SourceSha256);
        Assert.Equal("0.14.0", h.Tetra3Version);
        Assert.Equal(5, h.NumStars);
        Assert.Equal(101, h.NumSlots);
        Assert.Equal(4u, h.MaxStarIndex);
        Assert.Equal(db.Props, h.Props);
        Assert.Equal(StarDbFile.SectionCount, h.Sections.Count);
        foreach ((MappedSection id, uint elem, long offset, long count) in h.Sections)
        {
            Assert.Equal(0, offset % 64);
            Assert.Equal(StarDbFile.ElementSize(id), elem);
            Assert.True(offset + (elem * count) <= f.Length);
        }
        Assert.Equal(1, h.Sections.Single(s => s.Id == MappedSection.PatternRank).Count); // ceil(101 / 448)
        Assert.Equal(2, h.Sections.Single(s => s.Id == MappedSection.PatStars).Count);
    }

    [Fact]
    public void Writer_IsDeterministic_AndReencodesFromTheViews()
    {
        byte[] a = TinyBytes();
        Assert.Equal(a, TinyBytes());
        using MappedStarDb m = StarDbFile.Load(a);
        Assert.Equal(a, StarDbFile.ToBytes(m.Database, Info));
    }

    [Fact]
    public void Load_GivesSectionViews_EqualToTheSource()
    {
        SolverDatabase db = DatabaseTests.TinyDb();
        using MappedStarDb m = StarDbFile.Load(StarDbFile.ToBytes(db, Info));
        SolverDatabase got = m.Database;
        Assert.False(m.IsFileMapping);
        Assert.True(got.StarCatalog.IsSectionBacked);
        Assert.True(got.PatternCatalog.IsSectionBacked);
        Assert.True(got.PatternCatalog.SharesBuffer);
        Assert.Same(m, got.PatternCatalog.Owner);
        Assert.Same(m, got.StarCatalog.Owner);
        Assert.Equal(0, got.PatternCatalog.HeapBytes);
        DatabaseTests.AssertSame(got, db);

        PatternEntry[] dense = db.PatternCatalog.ToDense();
        for (int i = 0; i < dense.Length; i++)
        {
            Assert.Equal(dense[i].IsEmpty ? (PatternEntry?)null : dense[i], got.PatternCatalog.Get(i));
        }
        Assert.Equal(dense, got.PatternCatalog.ToDense());
        Assert.Equal(db.PatternCatalog.PackedBytes.ToArray(), got.PatternCatalog.PackedBytes.ToArray());
        Assert.Equal(db.PatternCatalog.BitmapBytes(), got.PatternCatalog.BitmapBytes());
        Assert.Equal(4u, got.PatternCatalog.MaxStarIndex());

        for (int i = 0; i < 5; i++)
        {
            Float3 v = db.StarVectors[i];
            Assert.Equal((v.X, v.Y, v.Z), (m.StarX[i], m.StarY[i], m.StarZ[i]));
            Assert.Equal(db.StarCatalog.Stars[i], got.StarCatalog.GetStar(i));
        }

        // T3DB export of the section-backed database is the source's export.
        Assert.Equal(db.ToBytes(), got.ToBytes());
    }

    [Fact]
    public void Open_MapsTheFile_AlignedAndReleasable()
    {
        SolverDatabase db = DatabaseTests.TinyDb();
        string path = TempPath();
        try
        {
            StarDbFile.Write(db, path, Info);
            using (MappedStarDb m = StarDbFile.Open(path))
            {
                Assert.True(m.IsFileMapping);
                DatabaseTests.AssertSame(m.Database, db);
                AssertAligned(m.StarX);
                AssertAligned(m.Database.PatternCatalog.Blocks);
            }

            // Disposed: the file is no longer mapped and can be deleted; the database is gone.
            MappedStarDb again = StarDbFile.Open(path);
            again.Dispose();
            Assert.Throws<ObjectDisposedException>(() => again.Database);
            File.Delete(path);
            Assert.False(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static unsafe void AssertAligned<T>(ReadOnlySpan<T> s)
        where T : unmanaged
    {
        fixed (T* p = s)
        {
            Assert.Equal(0, (long)(nint)p % 64);
        }
    }

    [Fact]
    public void Open_RejectsMissingEmptyAndShortFiles()
    {
        string path = TempPath();
        var io = Assert.Throws<Tetra3Exception>(() => StarDbFile.Open(path));
        Assert.Equal(Tetra3ErrorKind.Io, io.Kind);
        try
        {
            File.WriteAllBytes(path, []);
            AssertInvalid(() => StarDbFile.Open(path), "truncated");
            File.WriteAllBytes(path, TinyBytes()[..100]);
            AssertInvalid(() => StarDbFile.Open(path), "truncated");
            byte[] cut = TinyBytes();
            File.WriteAllBytes(path, cut[..^1]);
            AssertInvalid(() => StarDbFile.Open(path), "truncated or extended");
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Each corruption, applied alone to a valid file, with a fragment of its rejection.</summary>
    public static TheoryData<string, string> Corruptions => new()
    {
        { "magic", "bad magic" },
        { "version2", "unsupported T3M version 2" },
        { "version0", "unsupported T3M version 0" },
        { "flags", "unsupported T3M flags" },
        { "header-bytes", "header size" },
        { "truncated", "truncated or extended" },
        { "extended", "truncated or extended" },
        { "short", "truncated" },
        { "reserved", "reserved bytes" },
        { "version-string", "tetra3 version" },
        { "section-count", "section count" },
        { "unknown-id", "unknown section id" },
        { "duplicate-id", "appears twice" },
        { "element-size", "element size" },
        { "misaligned", "-byte boundary" },
        { "inside-table", "-byte boundary" },
        { "past-end", "runs past the end" },
        { "overlap", "overlap" },
        { "star-count", "entries for 5 stars" },
        { "grid-count", "CellOffsets has" },
        { "pattern-sections", "pattern sections have different lengths" },
        { "num-patterns", "props.num_patterns (102) exceeds the pattern table size" },
        { "num-slots", "exceed the pattern table size" },
        { "rank-blocks", "PatternRank has" },
        { "max-index-range", "out of range" },
        { "max-index-understated", "largest pattern star index is 4 but the header says 3" },
        { "entry-index", "references star index 99 past the 5-star table" },
        { "rank-prefix", "prefix" },
        { "rank-popcount", "rank directory counts" },
        { "bit-past-end", "past the end of the table" },
        { "cell-star", "index past the star table" },
        { "cell-offsets", "rise monotonically" },
        { "nside", "nside" },
        { "pattern-bins", "pattern_bins" },
    };

    [Theory]
    [MemberData(nameof(Corruptions))]
    public void Load_RejectsCorruption(string name, string fragment)
    {
        byte[] f = TinyBytes();
        f = Corrupt(f, name);
        AssertInvalid(() => StarDbFile.Load(f), fragment);
    }

    /// <summary>The tiny database's stars with the given pattern slots and <c>num_patterns</c>.</summary>
    private static SolverDatabase TinyWithPatterns(PatternEntry[] dense, uint numPatterns)
    {
        SolverDatabase tiny = DatabaseTests.TinyDb();
        return new SolverDatabase(
            tiny.StarCatalog, tiny.StarVectors, tiny.StarCatalogIds, PatternCatalog.FromDense(dense), tiny.Props with { NumPatterns = numPatterns });
    }

    [Fact]
    public void Load_ChecksEveryPatternEntry()
    {
        // 200 entries; one in the middle is corrupted to reference a star past the 5-star table,
        // with the header's stored largest index left in range (tetra3's validate scans them all).
        var dense = new PatternEntry[401];
        for (int k = 0; k < 200; k++) dense[2 * k] = new PatternEntry(0, 1, 2, k == 137 ? 4u : 3u, 0.05f, (ushort)k);
        byte[] f = StarDbFile.ToBytes(TinyWithPatterns(dense, 200), Info);
        using (StarDbFile.Load(f))
        {
        }
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan((int)SectionOffset(f, MappedSection.PatStars) + (137 * 16) + 8), 9);
        AssertInvalid(() => StarDbFile.Load(f), "references star index 9 past the 5-star table");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public void EmptyPatternTable_RoundTrips(int nSlots)
    {
        // Zero-length sections share an offset with the next section; they must not count as overlap.
        SolverDatabase db = TinyWithPatterns(new PatternEntry[nSlots], 0);
        byte[] f = StarDbFile.ToBytes(db, Info);
        using MappedStarDb m = StarDbFile.Load(f);
        DatabaseTests.AssertSame(m.Database, db);
        Assert.Equal(uint.MaxValue, m.Header.MaxStarIndex);
        Assert.Equal(0, m.Database.PatternCatalog.NumOccupied);
        Assert.Equal(f, StarDbFile.ToBytes(m.Database, Info));
    }

    [Fact]
    public void NumPatternsBelowTheOccupiedCount_RoundTrips()
    {
        // tetra3 only bounds props.num_patterns by the table size (database.rs:687).
        SolverDatabase db = DatabaseTests.TinyDb();
        db.Props = db.Props with { NumPatterns = 1 };
        using MappedStarDb m = StarDbFile.Load(StarDbFile.ToBytes(db, Info));
        Assert.Equal(1u, m.Database.Props.NumPatterns);
        Assert.Equal(2, m.Database.PatternCatalog.NumOccupied);
        DatabaseTests.AssertSame(m.Database, db);
    }

    [Fact]
    public void Dispose_ViewsKeptPastIt_ThrowObjectDisposed()
    {
        MappedStarDb m = StarDbFile.Load(TinyBytes());
        SolverDatabase db = m.Database;
        PatternCatalog pc = db.PatternCatalog;
        StarCatalog cat = db.StarCatalog;
        Assert.NotNull(pc.Get(7));
        m.Dispose();
        Assert.Throws<ObjectDisposedException>(() => pc.Get(7));
        Assert.Throws<ObjectDisposedException>(() => cat.GetStar(0));
        Assert.Throws<ObjectDisposedException>(() => m.StarX.Length);
        m.Dispose(); // idempotent
    }

    [Fact]
    public void Writer_RejectsIdsThatDifferFromTheCatalog()
    {
        SolverDatabase db = DatabaseTests.TinyDb();
        long[] ids = db.StarCatalogIds.ToArray();
        ids[2] = 7;
        db.StarCatalogIds = ids;
        AssertInvalid(() => StarDbFile.ToBytes(db, Info), "stores ids once");
    }

    [Fact]
    public void Get_AllocatesNothing()
    {
        using MappedStarDb m = StarDbFile.Load(TinyBytes());
        PatternCatalog pc = m.Database.PatternCatalog;
        long sum = SumAll(pc); // warm up (JIT)
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int rep = 0; rep < 1000; rep++) sum += SumAll(pc);
        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0, after - before);
        Assert.NotEqual(0, sum);
    }

    internal static long SumAll(PatternCatalog pc)
    {
        long sum = 0;
        int n = pc.Length;
        for (int i = 0; i < n; i++)
        {
            if (pc.TryGet(i, out PatternEntry e)) sum += e.StarIndex(3) + e.KeyHash;
            if (pc.Get(i) is PatternEntry g) sum += g.StarIndex(0);
        }
        return sum;
    }

    // ── Helpers ──

    internal static void AssertInvalid(Func<object> load, string fragment)
    {
        var ex = Assert.Throws<Tetra3Exception>(() =>
        {
            object r = load();
            (r as IDisposable)?.Dispose();
        });
        Assert.Equal(Tetra3ErrorKind.InvalidInput, ex.Kind);
        Assert.Contains(fragment, ex.Message, StringComparison.Ordinal);
    }

    private static string TempPath() =>
        Path.Combine(Path.GetTempPath(), "tetra3sharp-sldb-" + Guid.NewGuid().ToString("N") + ".t3m");

    /// <summary>The tiny database's T3M image with one <see cref="Corruptions"/> case applied.</summary>
    internal static byte[] CorruptTiny(string name) => Corrupt(TinyBytes(), name);

    private static byte[] Corrupt(byte[] f, string name)
    {
        Span<byte> s = f;
        int rank = (int)SectionOffset(f, MappedSection.PatternRank);
        switch (name)
        {
            case "magic": s[0] = (byte)'X'; break;
            case "version2": BinaryPrimitives.WriteUInt32LittleEndian(s[StarDbFile.OffVersion..], 2); break;
            case "version0": BinaryPrimitives.WriteUInt32LittleEndian(s[StarDbFile.OffVersion..], 0); break;
            case "flags": BinaryPrimitives.WriteUInt32LittleEndian(s[StarDbFile.OffFlags..], 1); break;
            case "header-bytes": BinaryPrimitives.WriteUInt32LittleEndian(s[StarDbFile.OffHeaderBytes..], 256); break;
            case "truncated": return f[..^4];
            case "extended": return [.. f, 0];
            case "short": return f[..(StarDbFile.HeaderBytes - 1)];
            case "reserved": s[StarDbFile.OffReserved + 3] = 1; break;
            case "version-string": s[StarDbFile.OffTetra3Version] = 40; break;
            case "section-count": BinaryPrimitives.WriteUInt32LittleEndian(s[StarDbFile.OffSectionCount..], 12); break;
            case "unknown-id": BinaryPrimitives.WriteUInt32LittleEndian(s[EntryAt(MappedSection.StarDec)..], 99); break;
            case "duplicate-id": BinaryPrimitives.WriteUInt32LittleEndian(s[EntryAt(MappedSection.StarDec)..], (uint)MappedSection.StarRa); break;
            case "element-size": BinaryPrimitives.WriteUInt32LittleEndian(s[(EntryAt(MappedSection.PatStars) + 4)..], 12); break;
            case "misaligned": AddToU64(s, EntryAt(MappedSection.StarY) + 8, 4); break;
            case "inside-table": WriteUInt64(s, EntryAt(MappedSection.StarY) + 8, 192); break;
            case "past-end": WriteUInt64(s, EntryAt(MappedSection.StarDec) + 16, 1000); break;
            case "overlap": WriteUInt64(s, EntryAt(MappedSection.StarY) + 8, (ulong)SectionOffset(f, MappedSection.StarX)); break;
            case "star-count": WriteUInt64(s, EntryAt(MappedSection.StarMag) + 16, 4); break;
            case "grid-count": WriteUInt64(s, EntryAt(MappedSection.CellOffsets) + 16, 12); break;
            case "pattern-sections": WriteUInt64(s, EntryAt(MappedSection.PatLargestEdge) + 16, 1); break;
            case "num-patterns": BinaryPrimitives.WriteUInt32LittleEndian(s[StarDbFile.OffNumPatterns..], 102); break;
            case "num-slots": WriteUInt64(s, StarDbFile.OffNumSlots, 1); break;
            case "rank-blocks": WriteUInt64(s, StarDbFile.OffNumSlots, 500); break;
            case "max-index-range": BinaryPrimitives.WriteUInt32LittleEndian(s[StarDbFile.OffMaxStarIndex..], 5); break;
            case "max-index-understated": BinaryPrimitives.WriteUInt32LittleEndian(s[StarDbFile.OffMaxStarIndex..], 3); break;
            case "entry-index": BinaryPrimitives.WriteUInt32LittleEndian(s[((int)SectionOffset(f, MappedSection.PatStars) + 4)..], 99); break;
            case "rank-prefix": WriteUInt64(s, rank, 1); break;
            case "rank-popcount": s[rank + 8] = 0; break; // clears slot 7's bit
            case "bit-past-end": s[rank + 8 + 13] |= 0x40; break; // slot 110 of a 101-slot table
            case "cell-star": BinaryPrimitives.WriteUInt32LittleEndian(s[(int)SectionOffset(f, MappedSection.CellStars)..], 99); break;
            case "cell-offsets": BinaryPrimitives.WriteUInt32LittleEndian(s[((int)SectionOffset(f, MappedSection.CellOffsets) + 4)..], 9); break;
            case "nside": BinaryPrimitives.WriteUInt32LittleEndian(s[StarDbFile.OffNside..], 2); break;
            case "pattern-bins": BinaryPrimitives.WriteUInt32LittleEndian(s[StarDbFile.OffProps..], uint.MaxValue); break;
            default: throw new ArgumentException(name);
        }
        return f;
    }

    private static void WriteUInt64(Span<byte> s, int at, ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(s[at..], v);

    private static void AddToU64(Span<byte> s, int at, ulong d) =>
        BinaryPrimitives.WriteUInt64LittleEndian(s[at..], BinaryPrimitives.ReadUInt64LittleEndian(s[at..]) + d);
}
