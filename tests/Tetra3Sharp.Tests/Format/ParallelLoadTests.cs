using System.Buffers.Binary;
using Tetra3Sharp.Format;
using Tetra3Sharp.Solver;
using Tetra3Sharp.Tests.Fixtures;
using Tetra3Sharp.Tests.Solver;
using Xunit;

namespace Tetra3Sharp.Tests.Format;

/// <summary>
/// Database loading and validation with a degree of parallelism: the same database and the same
/// error (kind and message) as the sequential path, for T3DB and T3M, valid and corrupted inputs.
/// </summary>
public sealed class ParallelLoadTests
{
    private static readonly int[] Degrees = [2, 3, 7, 64, int.MaxValue, -1];

    private static readonly MappedBuildInfo Info = new() { Tetra3Version = "0.14.0" };

    /// <summary>The tiny database's five stars under a table of <paramref name="entries"/> pseudo-random entries.</summary>
    private static SolverDatabase Table(int entries, int badEntry = -1, uint badIndex = 9)
    {
        SolverDatabase tiny = DatabaseTests.TinyDb();
        var dense = new PatternEntry[(2 * entries) + 3];
        uint s = 12345;
        for (int k = 0; k < entries; k++)
        {
            s = (s * 1103515245) + 12345;
            uint a = (s >> 16) % 4;
            uint last = k == badEntry ? badIndex : 4u - (uint)(k % 2);
            dense[(2 * k) + 1] = new PatternEntry(a, (a + 1) % 4, (a + 2) % 4, last, 0.05f, (ushort)k);
        }
        return new SolverDatabase(
            tiny.StarCatalog, tiny.StarVectors, tiny.StarCatalogIds, PatternCatalog.FromDense(dense), tiny.Props with { NumPatterns = (uint)entries });
    }

    [Fact]
    public void MaxStarIndex_ParallelEqualsSequential()
    {
        foreach (int entries in new[] { 0, 1, 2, 3, 5, 1000, 5000 })
        {
            foreach (int bad in new[] { -1, 0, entries / 2, entries - 1 })
            {
                SolverDatabase db = Table(entries, bad, 1000 + (uint)bad);
                uint? want = db.PatternCatalog.MaxStarIndex();
                using MappedStarDb m = StarDbFile.Load(StarDbFile.ToBytes(Table(entries), Info));
                uint? wantSoa = m.Database.PatternCatalog.MaxStarIndex();
                foreach (int workers in new[] { 2, 3, 7, 64, int.MaxValue })
                {
                    Assert.Equal(want, db.PatternCatalog.MaxStarIndex(workers));
                    Assert.Equal(wantSoa, m.Database.PatternCatalog.MaxStarIndex(workers));
                }
            }
        }
    }

    [Fact]
    public void T3db_ParallelLoad_SameDatabaseAndErrors()
    {
        byte[] good = Table(1000).ToBytes();
        SolverDatabase seq = SolverDatabase.FromBytes(good);
        foreach (int dop in Degrees)
        {
            SolverDatabase a = SolverDatabase.FromBytes(good, dop);
            SolverDatabase b = SolverDatabase.FromArray((byte[])good.Clone(), dop);
            DatabaseTests.AssertSame(seq, a);
            DatabaseTests.AssertSame(seq, b);
            Assert.Equal(good, a.ToBytes());
            a.Validate(dop);
        }

        foreach (int bad in new[] { 0, 499, 999 })
        {
            byte[] corrupt = Table(1000, bad).ToBytes();
            string want = Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes(corrupt)).Message;
            Assert.Contains("past the 5-star table", want, StringComparison.Ordinal);
            foreach (int dop in Degrees)
            {
                Tetra3Exception e = Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes(corrupt, dop));
                Assert.Equal(Tetra3ErrorKind.InvalidInput, e.Kind);
                Assert.Equal(want, e.Message);
                Assert.Equal(want, Assert.Throws<Tetra3Exception>(() => Table(1000, bad).Validate(dop)).Message);
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void TinyTables_LoadInParallel(int entries)
    {
        SolverDatabase db = Table(entries);
        byte[] t3db = db.ToBytes();
        byte[] t3m = StarDbFile.ToBytes(db, Info);
        SolverDatabase seq = SolverDatabase.FromBytes(t3db);
        using MappedStarDb seqMapped = StarDbFile.Load(t3m);
        foreach (int dop in Degrees)
        {
            DatabaseTests.AssertSame(seq, SolverDatabase.FromBytes(t3db, dop));
            using SolverDatabase mapped = SolverDatabase.LoadMapped(t3m, dop);
            DatabaseTests.AssertSame(seqMapped.Database, mapped);
            db.Validate(dop);
            Assert.Equal(db.PatternCatalog.MaxStarIndex(), db.PatternCatalog.MaxStarIndex(Tetra3Sharp.ParallelParts.Workers(dop)));
        }
    }

    [Fact]
    public void T3db_LoadFromFile_Parallel()
    {
        string path = Path.Combine(Path.GetTempPath(), "tetra3sharp-par-" + Guid.NewGuid().ToString("N") + ".t3db");
        try
        {
            Table(300).SaveToFile(path);
            DatabaseTests.AssertSame(SolverDatabase.LoadFromFile(path), SolverDatabase.LoadFromFile(path, -1));
            Assert.Equal(Tetra3ErrorKind.Io, Assert.Throws<Tetra3Exception>(() => SolverDatabase.LoadFromFile(path + ".missing", 2)).Kind);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void T3m_ParallelLoad_SameDatabaseAndErrors()
    {
        byte[] good = StarDbFile.ToBytes(Table(1000), Info);
        using MappedStarDb seq = StarDbFile.Load(good);
        foreach (int dop in Degrees)
        {
            using SolverDatabase db = SolverDatabase.LoadMapped(good, dop);
            DatabaseTests.AssertSame(seq.Database, db);
        }
        long patStars = (long)BinaryPrimitives.ReadUInt64LittleEndian(good.AsSpan(StarDbFile.HeaderBytes + (((int)MappedSection.PatStars - 1) * StarDbFile.SectionEntryBytes) + 8));
        foreach (int bad in new[] { 0, 512, 999 })
        {
            byte[] f = (byte[])good.Clone();
            BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan((int)patStars + (bad * 16) + 12), 77);
            string want = Assert.Throws<Tetra3Exception>(() => StarDbFile.Load(f)).Message;
            Assert.Contains("star index 77 past", want, StringComparison.Ordinal);
            foreach (int dop in Degrees)
            {
                Assert.Equal(want, Assert.Throws<Tetra3Exception>(() => SolverDatabase.LoadMapped(f, dop)).Message);
            }
        }

        string path = Path.Combine(Path.GetTempPath(), "tetra3sharp-par-" + Guid.NewGuid().ToString("N") + ".t3m");
        try
        {
            File.WriteAllBytes(path, good);
            using SolverDatabase mapped = SolverDatabase.OpenMapped(path, 3);
            DatabaseTests.AssertSame(seq.Database, mapped);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void T3m_EveryCorruption_SameErrorInParallel()
    {
        foreach (string name in StarDbFileTests.Corruptions.Select(r => r.Data.Item1))
        {
            byte[] f = StarDbFileTests.CorruptTiny(name);
            string want = Assert.Throws<Tetra3Exception>(() => StarDbFile.Load(f)).Message;
            foreach (int dop in Degrees)
            {
                Assert.Equal(want, Assert.Throws<Tetra3Exception>(() => SolverDatabase.LoadMapped(f, dop)).Message);
            }
        }
    }

    [Fact]
    public void InvalidDegree_Throws()
    {
        byte[] good = Table(10).ToBytes();
        Assert.Throws<ArgumentOutOfRangeException>(() => SolverDatabase.FromBytes(good, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => SolverDatabase.FromArray(good, -2));
        Assert.Throws<ArgumentOutOfRangeException>(() => SolverDatabase.LoadFromFile("unused", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => SolverDatabase.OpenMapped("unused", -5));
        Assert.Throws<ArgumentOutOfRangeException>(() => SolverDatabase.LoadMapped(good, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Table(10).Validate(0));
    }

    /// <summary>The imported band-g8.0 oracle database, sequential vs every processor, both formats.</summary>
    [Fact]
    public void OracleDatabase_ParallelLoadIsIdentical()
    {
        string path = PinnedData.RequireOracleDb(OracleDatabases.BandG80);
        SolverDatabase seq = SolverDatabase.LoadFromFile(path);
        SolverDatabase par = SolverDatabase.LoadFromFile(path, -1);
        DatabaseTests.AssertSame(seq, par);
        Assert.Equal(seq.PatternCatalog.MaxStarIndex(), par.PatternCatalog.MaxStarIndex(Environment.ProcessorCount));
        byte[] t3m = seq.ToMappedBytes(Info);
        using SolverDatabase a = SolverDatabase.LoadMapped(t3m);
        using SolverDatabase b = SolverDatabase.LoadMapped(t3m, -1);
        DatabaseTests.AssertSame(a, b);
    }
}
