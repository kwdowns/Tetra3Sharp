// Ported to C# from tetra3 0.14.0 (tests/spatial_index_test.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests;

/// <summary>
/// Whole-sphere check of the catalog spatial index against brute force: random directions over the
/// full sphere plus a set forced within 5° of either pole, several radii, and several nside values.
/// </summary>
public class SpatialIndexTests
{
    [Fact]
    public void ConeQuery_MatchesBruteForceOverTheSphere()
    {
        CatalogStar[] stars = SyntheticSky.UniformSky(50_000, 0x5EED_1234_ABCD_0001UL);
        var uvecs = new Vec3f[stars.Length];
        for (int i = 0; i < stars.Length; i++) uvecs[i] = stars[i].UVec();
        var rng = new Rng(0x0BAD_CAFE_F00D_0002UL);

        var directions = new List<Vec3f>();
        for (int i = 0; i < 1500; i++) directions.Add(rng.Direction());
        // Polar caps: |dec| > 85°.
        for (int i = 0; i < 300; i++)
        {
            float mag = RustMath.ToRadians(85f + (5f * rng.Unit()));
            float dec = mag * (rng.Unit() < 0.5f ? 1f : -1f);
            float ra = rng.Unit() * MathF.Tau;
            directions.Add(new Vec3f(MathF.Cos(dec) * MathF.Cos(ra), MathF.Cos(dec) * MathF.Sin(ra), MathF.Sin(dec)));
        }

        var failures = new List<string>();
        var got = new StarIndexBuffer();
        foreach (uint nside in new uint[] { 4, 16, 64 })
        {
            var catalog = new StarCatalog(nside, (CatalogStar[])stars.Clone());
            int checkedCount = 0;
            foreach (Vec3f dir in directions)
            {
                foreach (float radiusDeg in new[] { 0.5f, 2f, 7f, 20f, 45f, 80f })
                {
                    float radius = RustMath.ToRadians(radiusDeg);
                    float cosR = MathF.Cos(radius);
                    catalog.QueryIndicesFromUvec(dir, radius, got);
                    ReadOnlySpan<int> g = got.AsSpan();

                    // Stars within a few f32 ulps of the boundary may fall on either side of the
                    // query's own dot-product test; every star clearly inside must be returned, and
                    // nothing clearly outside may be.
                    const float Eps = 4e-6f;
                    int mustHave = 0;
                    int missing = 0;
                    for (int i = 0; i < uvecs.Length; i++)
                    {
                        if (dir.Dot(uvecs[i]) >= cosR + Eps)
                        {
                            mustHave++;
                            if (g.BinarySearch(i) < 0) missing++;
                        }
                    }
                    int extra = 0;
                    foreach (int i in g)
                    {
                        if (dir.Dot(uvecs[i]) < cosR - Eps) extra++;
                    }
                    if (missing > 0 || extra > 0)
                    {
                        float decDeg = RustMath.ToDegrees(MathF.Asin(dir.Z));
                        failures.Add(
                            $"nside {nside}, dec {decDeg,6:F2}°, radius {radiusDeg,4}°: expected {mustHave} got {g.Length} (missing {missing}, extra {extra})");
                    }
                    checkedCount++;
                }
            }
            Assert.Equal(directions.Count * 6, checkedCount);
        }

        Assert.True(
            failures.Count == 0,
            $"{failures.Count} cone queries disagree with brute force, e.g.:\n{string.Join('\n', failures.Take(12))}");
    }
}
