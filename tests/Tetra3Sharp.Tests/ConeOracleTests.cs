using System.Text.Json;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests;

public class ConeOracleTests
{
    /// <summary>
    /// The Python binding's <c>cone_search(ra_deg, dec_deg, radius_deg)</c> converts degrees to the
    /// f32 radians <c>query_indices</c> takes; the binding source is not vendored. f32
    /// <c>to_radians</c> is what this gate pins.
    /// </summary>
    private static float DegToRad(float deg) => RustMath.ToRadians(deg);

    // Gate: cone query indices and ids against Oracle/cone.json, exactly, on the
    // star list of data/db/band-g8.0.t3db rebuilt from the pinned Gaia file (nside 16, the
    // GenerateDatabaseConfig default).
    [Fact]
    public void ConeQuery_MatchesOracleExactly()
    {
        CatalogStar[] stars = PinnedData.BandG80;
        using JsonDocument doc = OracleData.Load("cone.json");
        JsonElement root = doc.RootElement;
        Assert.Equal(root.GetProperty("db_num_stars").GetInt32(), stars.Length);

        var catalog = new StarCatalog(16, stars);
        catalog.Validate();
        var got = new StarIndexBuffer(stars.Length);

        int cones = 0;
        long total = 0;
        var failures = new List<string>();
        foreach (JsonElement c in root.GetProperty("cones").EnumerateArray())
        {
            float ra = OracleData.F32(c[3].GetString()!);
            float dec = OracleData.F32(c[4].GetString()!);
            float r = OracleData.F32(c[5].GetString()!);
            Assert.Equal((float)c[0].GetDouble(), ra);

            var wantIdx = new List<int>();
            foreach (JsonElement e in c[6].EnumerateArray()) wantIdx.Add(e.GetInt32());
            var wantIds = new List<long>();
            foreach (JsonElement e in c[7].EnumerateArray()) wantIds.Add(e.GetInt64());
            var edge = new HashSet<int>();
            foreach (JsonElement e in c[8].EnumerateArray()) edge.Add(e.GetInt32());

            catalog.QueryIndices(DegToRad(ra), DegToRad(dec), DegToRad(r), got);
            ReadOnlySpan<int> g = got.AsSpan();
            total += g.Length;

            bool idsOk = g.Length == wantIds.Count;
            for (int i = 0; idsOk && i < g.Length; i++) idsOk = stars[g[i]].Id == wantIds[i];
            if (!g.SequenceEqual(wantIdx.ToArray()) || !idsOk)
            {
                var gs = new HashSet<int>(g.ToArray());
                var missing = wantIdx.Where(i => !gs.Contains(i)).ToList();
                var extra = gs.Where(i => !wantIdx.Contains(i)).ToList();
                failures.Add(
                    $"cone ra {ra} dec {dec} r {r}: want {wantIdx.Count} got {g.Length}; missing [{string.Join(',', missing)}] " +
                    $"extra [{string.Join(',', extra)}]; all-diffs-on-edge {missing.Concat(extra).All(edge.Contains)}; ids ok {idsOk}");
            }
            cones++;
        }

        Assert.Equal(root.GetProperty("n").GetInt32(), cones);
        Assert.True(failures.Count == 0, $"{failures.Count} of {cones} cones differ:\n{string.Join('\n', failures.Take(12))}");
        Assert.Equal(root.GetProperty("total_returned").GetInt64(), total);
    }
}
