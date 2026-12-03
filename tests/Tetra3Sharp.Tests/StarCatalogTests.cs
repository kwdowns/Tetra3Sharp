// Ported to C# from tetra3 0.14.0 (src/starcatalog.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests;

public class StarCatalogTests
{
    private static float Deg2Rad(float d) => RustMath.ToRadians(d);

    /// <summary>The test-only <c>query_stars</c>: matching stars, in index order.</summary>
    private static CatalogStar[] QueryStars(StarCatalog catalog, float ra, float dec, float radius)
    {
        var buf = new StarIndexBuffer();
        catalog.QueryIndices(ra, dec, radius, buf);
        var result = new CatalogStar[buf.Count];
        for (int i = 0; i < buf.Count; i++) result[i] = catalog.Stars[buf[i]];
        return result;
    }

    private static long[] SortedIds(CatalogStar[] hits)
    {
        var ids = new long[hits.Length];
        for (int i = 0; i < hits.Length; i++) ids[i] = hits[i].Id;
        Array.Sort(ids);
        return ids;
    }

    // validate_accepts_constructed_and_rejects_tampered. The Rust test also round-trips through
    // postcard; the raw-parts factory stands in for
    // serde decoding here.
    [Fact]
    public void Validate_AcceptsConstructedAndRejectsTampered()
    {
        CatalogStar[] stars = [new CatalogStar(1, 0.5f, 0.2f, 3f)];
        var catalog = new StarCatalog(2, (CatalogStar[])stars.Clone());
        catalog.Validate();

        // Raw parts copied from a constructed catalog stay valid.
        var copy = StarCatalog.FromRawParts(
            catalog.Nside, catalog.NLat, catalog.NLon, catalog.Stars.ToArray(),
            catalog.CellOffsets.ToArray(), catalog.StarIndices.ToArray());
        copy.Validate();

        const int NCells = 6 * 8; // nside 2
        uint[] lastOne = new uint[NCells + 1];
        lastOne[NCells] = 1;
        uint[] sevens = new uint[NCells + 1];
        Array.Fill(sevens, 7u);
        StarCatalog[] cases =
        [
            StarCatalog.FromRawParts(0, 0, 0, stars, [0], [0]),       // n_lat-1 underflow in z_to_lat_bin
            StarCatalog.FromRawParts(2, 6, 8, stars, new uint[3], [0]), // too short for 48 cells
            StarCatalog.FromRawParts(2, 6, 8, stars, sevens, [0]),      // offsets past star_indices
            StarCatalog.FromRawParts(2, 6, 8, stars, lastOne, [99]),    // index past the 1-star table
        ];
        for (int i = 0; i < cases.Length; i++)
        {
            var e = Assert.Throws<Tetra3Exception>(cases[i].Validate);
            Assert.Equal(Tetra3ErrorKind.InvalidInput, e.Kind);
        }
    }

    [Fact]
    public void ConeQuery_FindsNearbyStars()
    {
        CatalogStar[] stars =
        [
            new CatalogStar(1, Deg2Rad(0f), Deg2Rad(0f), 2f),
            new CatalogStar(2, Deg2Rad(2f), Deg2Rad(1f), 2.5f),
            new CatalogStar(3, Deg2Rad(40f), Deg2Rad(-10f), 5f),
        ];

        var index = new StarCatalog(8, stars);
        CatalogStar[] hits = QueryStars(index, Deg2Rad(0.5f), Deg2Rad(0.25f), Deg2Rad(3f));
        Assert.Equal([1L, 2L], SortedIds(hits));
    }

    [Fact]
    public void ConeQuery_HandlesRaWraparound()
    {
        CatalogStar[] stars =
        [
            new CatalogStar(10, Deg2Rad(359f), Deg2Rad(0f), 3f),
            new CatalogStar(11, Deg2Rad(1f), Deg2Rad(0f), 3f),
            new CatalogStar(12, Deg2Rad(180f), Deg2Rad(0f), 3f),
        ];

        var index = new StarCatalog(8, stars);
        CatalogStar[] hits = QueryStars(index, Deg2Rad(0f), Deg2Rad(0f), Deg2Rad(3f));
        Assert.Equal([10L, 11L], SortedIds(hits));
    }

    [Fact]
    public void QueryFromUvec_MatchesRadecQuery()
    {
        CatalogStar[] stars =
        [
            new CatalogStar(20, Deg2Rad(120f), Deg2Rad(30f), 2f),
            new CatalogStar(21, Deg2Rad(124f), Deg2Rad(30.5f), 2.1f),
        ];

        var index = new StarCatalog(4, stars);
        var byRadec = new StarIndexBuffer();
        var byUvec = new StarIndexBuffer();
        index.QueryIndices(Deg2Rad(122f), Deg2Rad(30f), Deg2Rad(3f), byRadec);
        index.QueryIndicesFromUvec(StarCatalogMath.RadecToUvec(Deg2Rad(122f), Deg2Rad(30f)), Deg2Rad(3f), byUvec);

        Assert.Equal(byRadec.AsSpan().ToArray(), byUvec.AsSpan().ToArray());
    }

    // Regression for the polar RA-span bug: every latitude bin's RA span must be sized for its
    // polar edge, not its center. Indexed query against a brute-force dot-product scan on a
    // uniform synthetic sky at declinations from the equator to 89.5°.
    [Fact]
    public void ConeQuery_MatchesBruteForceNearPoles()
    {
        // Deterministic xorshift64* (same stream as the Rust test's inline closure).
        var rng = new Rng(0x9E37_79B9_7F4A_7C15UL);
        var stars = new CatalogStar[50_000];
        for (int i = 0; i < stars.Length; i++)
        {
            float z = (2f * rng.Unit()) - 1f;
            float ra = rng.Unit() * MathF.Tau;
            stars[i] = new CatalogStar(i, ra, MathF.Asin(z), 5f);
        }
        var catalog = new StarCatalog(16, stars);
        var got = new StarIndexBuffer();
        var expected = new List<int>();

        foreach (float decDeg in new[] { 0f, 45f, 80f, 85f, 88f, 89.5f, -89.5f, -87f })
        {
            foreach (float radiusDeg in new[] { 1f, 3f, 7f, 20f, 45f })
            {
                foreach (float raDeg in new[] { 10f, 100f, 200f, 300f })
                {
                    Vec3f dir = StarCatalogMath.RadecToUvec(Deg2Rad(raDeg), Deg2Rad(decDeg));
                    float radius = Deg2Rad(radiusDeg);
                    catalog.QueryIndicesFromUvec(dir, radius, got);
                    float cosR = MathF.Cos(radius);
                    expected.Clear();
                    ReadOnlySpan<CatalogStar> all = catalog.Stars;
                    for (int i = 0; i < all.Length; i++)
                    {
                        if (dir.Dot(all[i].UVec()) >= cosR) expected.Add(i);
                    }
                    Assert.True(
                        expected.ToArray().AsSpan().SequenceEqual(got.AsSpan()),
                        $"cone query at dec {decDeg}°, ra {raDeg}°, radius {radiusDeg}°: expected {expected.Count} got {got.Count}");
                }
            }
        }
    }

    // ── Our own tests (not in the Rust crate) ──

    [Fact]
    public void Constructor_RejectsOutOfRangeNside()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new StarCatalog(0, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => new StarCatalog(StarCatalog.MaxNside + 1, []));
        new StarCatalog(StarCatalog.MaxNside, []).Validate();
    }

    [Fact]
    public void Build_CsrMatchesPerCellBinsInInputOrder()
    {
        CatalogStar[] stars = SyntheticSky.UniformSky(5000, 0x1234_5678_9ABC_DEF0UL);
        var catalog = new StarCatalog(4, stars);
        catalog.Validate();

        // Reference: Rust's Vec<Vec<u32>> bins concatenated in cell order.
        int nCells = (int)(catalog.NLat * catalog.NLon);
        var bins = new List<uint>[nCells];
        for (int c = 0; c < nCells; c++) bins[c] = [];
        for (int i = 0; i < stars.Length; i++)
        {
            bins[StarCatalog.CellForRadec(catalog.NLat, catalog.NLon, stars[i].RaRad, stars[i].DecRad)].Add((uint)i);
        }
        var offsets = new List<uint> { 0 };
        var indices = new List<uint>();
        foreach (List<uint> b in bins)
        {
            indices.AddRange(b);
            offsets.Add((uint)indices.Count);
        }
        Assert.Equal(offsets.ToArray(), catalog.CellOffsets.ToArray());
        Assert.Equal(indices.ToArray(), catalog.StarIndices.ToArray());
    }

    [Fact]
    public void CachedQuery_MatchesUncachedQuery()
    {
        CatalogStar[] stars = SyntheticSky.UniformSky(20_000, 0xABCD_EF01_2345_6789UL);
        var catalog = new StarCatalog(16, stars);
        var cache = new Vec3f[stars.Length];
        for (int i = 0; i < stars.Length; i++) cache[i] = stars[i].UVec();

        var rng = new Rng(0x0F0F_0F0F_1234_5678UL);
        var a = new StarIndexBuffer();
        var b = new StarIndexBuffer();
        for (int q = 0; q < 300; q++)
        {
            Vec3f dir = rng.Direction();
            float radius = Deg2Rad(0.5f + (rng.Unit() * 100f));
            catalog.QueryIndicesFromUvec(dir, radius, a);
            catalog.QueryIndicesFromUvecCached(dir, radius, cache, b);
            Assert.True(a.AsSpan().SequenceEqual(b.AsSpan()));
        }
    }

    [Fact]
    public void Query_EmptyCatalogAndDegenerateInputs()
    {
        var empty = new StarCatalog(16, []);
        var buf = new StarIndexBuffer(0);
        Assert.Equal(0, empty.QueryIndices(0f, 0f, 1f, buf));

        CatalogStar[] stars = [new CatalogStar(1, 0f, 0f, 1f), new CatalogStar(2, MathF.PI, 0f, 1f)];
        var catalog = new StarCatalog(4, stars);

        // Zero direction falls back to +X; radius clamps to [0, π].
        Assert.Equal(1, catalog.QueryIndicesFromUvec(new Vec3f(0f, 0f, 0f), 0.01f, buf));
        Assert.Equal(0, buf[0]);
        Assert.Equal(2, catalog.QueryIndices(0f, 0f, 10f, buf));
        Assert.Equal(1, catalog.QueryIndices(0f, 0f, -1f, buf));

        // Non-unit direction is normalized.
        Assert.Equal(1, catalog.QueryIndicesFromUvec(new Vec3f(-5f, 0f, 0f), 0.01f, buf));
        Assert.Equal(1, buf[0]);
    }

    [Fact]
    public void Query_ReusedBufferDoesNotAllocate()
    {
        CatalogStar[] stars = SyntheticSky.UniformSky(50_000, 0x5EED_1234_ABCD_0001UL);
        var catalog = new StarCatalog(16, stars);
        var buf = new StarIndexBuffer(stars.Length);
        var rng = new Rng(42);
        var dirs = new Vec3f[200];
        for (int i = 0; i < dirs.Length; i++) dirs[i] = rng.Direction();

        // Warm up (JIT, tiering).
        for (int i = 0; i < dirs.Length; i++) catalog.QueryIndicesFromUvec(dirs[i], 0.1f, buf);

        long before = GC.GetAllocatedBytesForCurrentThread();
        long total = 0;
        for (int i = 0; i < dirs.Length; i++)
        {
            total += catalog.QueryIndicesFromUvec(dirs[i], 0.1f, buf);
            total += catalog.QueryIndicesFromUvec(dirs[i], 1.7f, buf);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.True(total > 0);
        Assert.Equal(0, after - before);
    }

    [Fact]
    public void Buffer_GrowsWhenUndersized()
    {
        CatalogStar[] stars = SyntheticSky.UniformSky(2000, 7);
        var catalog = new StarCatalog(4, stars);
        var small = new StarIndexBuffer(1);
        int n = catalog.QueryIndices(0f, 0f, 1.2f, small);
        Assert.True(n > 1);
        Assert.True(small.Capacity >= n);
        ReadOnlySpan<int> s = small.AsSpan();
        for (int i = 1; i < s.Length; i++) Assert.True(s[i - 1] < s[i]);
    }
}
