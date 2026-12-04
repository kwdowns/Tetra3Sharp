using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Solver;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests;

/// <summary>
/// <see cref="StarCatalog.ConeCapacityBound"/> bounds what a cone query adds to its buffer before
/// the dedup: a buffer sized to the bound never grows, for centres anywhere (both poles, the RA
/// wrap, the dense galactic plane) and radii from sub-degree to beyond 90°.
/// </summary>
[Trait("Category", "Slow")]
public sealed class StarCatalogConeBoundTests
{
    [Theory]
    [InlineData(0.5, 1500)]
    [InlineData(3.0, 1500)]
    [InlineData(7.0, 800)]
    [InlineData(15.0, 300)]
    [InlineData(40.0, 80)]
    [InlineData(89.0, 20)]
    [InlineData(120.0, 8)]
    public void QueryBufferSizedToTheBound_NeverGrows(double radiusDeg, int centres)
    {
        SolverDatabase db = OracleDatabases.T3m;
        StarCatalog catalog = db.StarCatalog;
        double radius = radiusDeg * Math.PI / 180.0;
        int bound = catalog.ConeCapacityBound(radius);
        Assert.True(bound >= 1 && bound <= catalog.Count + 100_000, $"bound {bound}");

        var rng = new Random(1234 + (int)radiusDeg);
        var buffer = new StarIndexBuffer(bound);
        int most = 0;
        for (int i = 0; i < centres + 8; i++)
        {
            Float3 dir = i switch
            {
                0 => new Float3(0f, 0f, 1f),
                1 => new Float3(0f, 0f, -1f),
                2 => new Float3(1f, -1e-6f, 0f),                 // RA just below 2π
                3 => new Float3(1f, 1e-6f, 0.5f),                // RA just above 0
                4 => new Float3(0.01f, 0f, 1f),                  // a pole's neighbourhood
                5 => new Float3(-0.0548f, -0.8734f, -0.4838f),   // galactic centre
                6 => db.StarVectors[0],
                7 => db.StarVectors[db.StarVectors.Length / 2],
                _ => Random(rng),
            };
            int count = catalog.QueryIndicesFromUvecCached(dir, (float)radius, db.StarVectors, buffer);
            most = Math.Max(most, count);
            Assert.True(buffer.Capacity == bound, $"centre {i} ({dir}): the query grew a {bound}-entry buffer to {buffer.Capacity}");
        }
        Assert.True(most <= bound);
    }

    private static Float3 Random(Random rng)
    {
        double z = (2.0 * rng.NextDouble()) - 1.0;
        double phi = 2.0 * Math.PI * rng.NextDouble();
        double s = Math.Sqrt(1.0 - (z * z));
        return new Float3((float)(s * Math.Cos(phi)), (float)(s * Math.Sin(phi)), (float)z);
    }
}
