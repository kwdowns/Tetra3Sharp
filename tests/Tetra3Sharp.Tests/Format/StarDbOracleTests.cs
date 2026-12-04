using System.Text.Json;
using Tetra3Sharp.Format;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Solver;
using Tetra3Sharp.Tests.Fixtures;
using Tetra3Sharp.Tests.Solver;
using Xunit;

namespace Tetra3Sharp.Tests.Format;

/// <summary>
/// Gate on the oracle databases in <c>data/db/</c>: T3DB → T3M → mapped
/// <see cref="PatternCatalog"/> equals the T3DB dense table in every slot, the star SoA sections
/// equal the T3DB stars and vectors bit for bit, the views answer cone queries identically, and a
/// pattern lookup allocates nothing.
/// </summary>
[Trait("Category", "Slow")]
public sealed class StarDbOracleTests
{
    public static TheoryData<string> OracleDbs => new() { "band-g8.0.t3db", "band-g8.5.t3db", "band-g9.0.t3db", "ms-g7.0.t3db" };

    /// <summary>Converts the oracle database to a temporary T3M file and maps it.</summary>
    private sealed class Converted : IDisposable
    {
        public Converted(string name)
        {
            string src = PinnedData.RequireOracleDb(name);
            Original = File.ReadAllBytes(src);
            T3db = SolverDatabase.FromBytes(Original);
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"tetra3sharp-{name}-{Guid.NewGuid():N}.t3m");
            StarDbFile.Write(T3db, Path, new MappedBuildInfo { SourceSha256 = Convert.FromHexString(PinnedData.GaiaSha256), Tetra3Version = "0.14.1" });
            Mapped = StarDbFile.Open(Path);
        }

        public byte[] Original { get; }

        public SolverDatabase T3db { get; }

        public string Path { get; }

        public MappedStarDb Mapped { get; }

        public void Dispose()
        {
            Mapped.Dispose();
            File.Delete(Path);
        }
    }

    [Theory]
    [MemberData(nameof(OracleDbs))]
    public void Gate_EverySlotAndEveryStarMatchTheT3db(string name)
    {
        using var c = new Converted(name);
        SolverDatabase t3 = c.T3db;
        SolverDatabase sl = c.Mapped.Database;
        Assert.True(c.Mapped.IsFileMapping);
        Assert.True(sl.PatternCatalog.IsSectionBacked && sl.PatternCatalog.SharesBuffer);
        Assert.True(sl.StarCatalog.IsSectionBacked);

        // Header.
        MappedDatabaseHeader h = c.Mapped.Header;
        Assert.Equal(PinnedData.GaiaSha256, Convert.ToHexString(h.SourceSha256).ToLowerInvariant());
        Assert.Equal("0.14.1", h.Tetra3Version);
        Assert.Equal(t3.Props, sl.Props);
        Assert.Equal(t3.PatternCatalog.Length, sl.PatternCatalog.Length);
        Assert.Equal(t3.PatternCatalog.NumOccupied, sl.PatternCatalog.NumOccupied);
        Assert.Equal(t3.PatternCatalog.MaxStarIndex(), h.MaxStarIndex);

        // Every slot: Get(i) on the mapped table equals the T3DB dense table (floats by bits).
        PatternEntry[] dense = t3.PatternCatalog.ToDense();
        PatternCatalog pc = sl.PatternCatalog;
        int bad = 0;
        int firstBad = -1;
        int occupied = 0;
        for (int i = 0; i < dense.Length; i++)
        {
            bool has = pc.TryGet(i, out PatternEntry e);
            bool ok = has != dense[i].IsEmpty
                && (!has || (e.StarIndices.SequenceEqual(dense[i].StarIndices)
                    && BitConverter.SingleToUInt32Bits(e.LargestEdge) == BitConverter.SingleToUInt32Bits(dense[i].LargestEdge)
                    && e.KeyHash == dense[i].KeyHash));
            if (has) occupied++;
            if (!ok)
            {
                bad++;
                if (firstBad < 0) firstBad = i;
            }
        }
        Assert.True(bad == 0, $"{bad} of {dense.Length} slots differ, first at {firstBad}");
        Assert.Equal((int)t3.Props.NumPatterns, occupied);

        // Star SoA sections equal the T3DB stars and vectors, bit for bit.
        int n = t3.StarCatalog.Count;
        Assert.Equal(n, sl.StarCatalog.Count);
        ReadOnlySpan<CatalogStar> stars = t3.StarCatalog.Stars;
        int starBad = 0;
        for (int i = 0; i < n; i++)
        {
            Float3 v = t3.StarVectors[i];
            CatalogStar s = stars[i];
            CatalogStar g = sl.StarCatalog.GetStar(i);
            if (Bits(c.Mapped.StarX[i]) != Bits(v.X) || Bits(c.Mapped.StarY[i]) != Bits(v.Y) || Bits(c.Mapped.StarZ[i]) != Bits(v.Z)
                || g.Id != s.Id || Bits(g.RaRad) != Bits(s.RaRad) || Bits(g.DecRad) != Bits(s.DecRad) || Bits(g.Mag) != Bits(s.Mag)
                || sl.StarCatalogIds[i] != t3.StarCatalogIds[i]
                || Bits(sl.StarVectors[i].X) != Bits(v.X) || Bits(sl.StarVectors[i].Y) != Bits(v.Y) || Bits(sl.StarVectors[i].Z) != Bits(v.Z))
            {
                starBad++;
            }
        }
        Assert.Equal(0, starBad);
        Assert.True(t3.StarCatalog.CellOffsets.SequenceEqual(sl.StarCatalog.CellOffsets));
        Assert.True(t3.StarCatalog.StarIndices.SequenceEqual(sl.StarCatalog.StarIndices));
        Assert.Equal(t3.StarCatalog.Nside, sl.StarCatalog.Nside);

        // Whole-database equality, and the round trip back to the oracle's T3DB bytes.
        Assert.Equal(t3.PatternCatalog, pc);
        Assert.True(c.Original.AsSpan().SequenceEqual(sl.ToBytes()), "T3M → T3DB re-export differs from the oracle file");

        // Re-encoding from the views reproduces the T3M file.
        Assert.True(File.ReadAllBytes(c.Path).AsSpan().SequenceEqual(
            StarDbFile.ToBytes(sl, new MappedBuildInfo { SourceSha256 = h.SourceSha256, Tetra3Version = h.Tetra3Version })));
    }

    [Fact]
    public void Gate_GetAllocatesNothing()
    {
        using var c = new Converted("band-g8.0.t3db");
        PatternCatalog pc = c.Mapped.Database.PatternCatalog;
        long sum = StarDbFileTests.SumAll(pc); // warm up
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int rep = 0; rep < 3; rep++) sum += StarDbFileTests.SumAll(pc);
        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0, after - before);
        Assert.NotEqual(0, sum);
    }

    /// <summary>The cone golden replayed on the mapped catalog of band-g8.0.</summary>
    [Fact]
    public void MappedCatalog_MatchesTheConeGolden()
    {
        using var c = new Converted("band-g8.0.t3db");
        StarCatalog catalog = c.Mapped.Database.StarCatalog;
        using JsonDocument doc = OracleData.Load("cone.json");
        JsonElement root = doc.RootElement;
        Assert.Equal(root.GetProperty("db_num_stars").GetInt32(), catalog.Count);
        var got = new StarIndexBuffer(catalog.Count);
        long total = 0;
        int failures = 0;
        foreach (JsonElement cone in root.GetProperty("cones").EnumerateArray())
        {
            float ra = OracleData.F32(cone[3].GetString()!);
            float dec = OracleData.F32(cone[4].GetString()!);
            float r = OracleData.F32(cone[5].GetString()!);
            var want = new List<int>();
            foreach (JsonElement e in cone[6].EnumerateArray()) want.Add(e.GetInt32());
            catalog.QueryIndices(FloatMath.ToRadians(ra), FloatMath.ToRadians(dec), FloatMath.ToRadians(r), got);
            total += got.Count;
            bool idsOk = true;
            int k = 0;
            foreach (JsonElement e in cone[7].EnumerateArray())
            {
                idsOk &= k < got.Count && catalog.GetStar(got[k]).Id == e.GetInt64();
                k++;
            }
            if (!got.AsSpan().SequenceEqual(want.ToArray()) || !idsOk) failures++;
        }
        Assert.Equal(0, failures);
        Assert.Equal(root.GetProperty("total_returned").GetInt64(), total);
    }

    /// <summary>Mapped and managed catalogs give the same cones, uncached and cached (SoA and AoS vectors).</summary>
    [Theory]
    [MemberData(nameof(OracleDbs))]
    public void MappedCatalog_QueriesEqualTheManagedCatalog(string name)
    {
        using var c = new Converted(name);
        StarCatalog managed = c.T3db.StarCatalog;
        StarCatalog mapped = c.Mapped.Database.StarCatalog;
        Float3[] vectors = c.T3db.StarVectors;
        var a = new StarIndexBuffer(managed.Count);
        var b = new StarIndexBuffer(managed.Count);
        var rng = new Rng(0x5eed_51db);
        int diffs = 0;
        for (int q = 0; q < 2000; q++)
        {
            Float3 dir = rng.Direction();
            float radius = q % 10 == 0 ? rng.Unit() * 1.8f : rng.Unit() * 0.15f; // mostly FOV-sized, some ≥ 90°
            managed.QueryIndicesFromUvec(dir, radius, a);
            mapped.QueryIndicesFromUvec(dir, radius, b);
            if (!a.AsSpan().SequenceEqual(b.AsSpan())) diffs++;
            managed.QueryIndicesFromUvecCached(dir, radius, vectors, a);
            mapped.QueryIndicesFromUvecCached(dir, radius, c.Mapped.StarX, c.Mapped.StarY, c.Mapped.StarZ, b);
            if (!a.AsSpan().SequenceEqual(b.AsSpan())) diffs++;
        }
        Assert.Equal(0, diffs);
    }

    private static uint Bits(float f) => BitConverter.SingleToUInt32Bits(f);
}
