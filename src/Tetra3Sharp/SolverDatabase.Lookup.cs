using Tetra3Sharp.Numerics;

namespace Tetra3Sharp;

// Catalog lookups of the tetra3rs Python binding (python/src/solver_database.rs): get_star_by_id and
// cone_search.
public sealed partial class SolverDatabase
{
    /// <summary>
    /// <c>get_star_by_id</c>: the catalog star with id <paramref name="catalogId"/> (for example a Gaia
    /// <c>source_id</c>), or null when the database has none. A linear scan of the id list; with
    /// duplicate ids, the first (brightest) star wins.
    /// </summary>
    public CatalogStar? GetStarById(long catalogId)
    {
        int index = Array.IndexOf(StarCatalogIds, catalogId);
        return index < 0 ? null : StarCatalog.GetStar(index);
    }

    /// <summary>
    /// <c>cone_search</c>: the catalog stars within <paramref name="radiusDeg"/> of
    /// (<paramref name="raDeg"/>, <paramref name="decDeg"/>), brightest first (catalog index order).
    /// As in the binding, each angle is rounded to f32 and then converted with <c>f32::to_radians</c>.
    /// </summary>
    public CatalogStar[] ConeSearch(double raDeg, double decDeg, double radiusDeg) =>
        ConeSearchRad(RustMath.ToRadians((float)raDeg), RustMath.ToRadians((float)decDeg), RustMath.ToRadians((float)radiusDeg));

    /// <summary>
    /// The catalog stars within <paramref name="radiusRad"/> of (<paramref name="raRad"/>,
    /// <paramref name="decRad"/>), brightest first: <see cref="ConeSearch"/> with the angles already
    /// in f32 radians (tetra3 <c>StarCatalog::query_indices</c>).
    /// </summary>
    public CatalogStar[] ConeSearchRad(float raRad, float decRad, float radiusRad)
    {
        var buffer = new StarIndexBuffer(64);
        int n = StarCatalog.QueryIndices(raRad, decRad, radiusRad, buffer);
        ReadOnlySpan<int> indices = buffer.AsSpan();
        var stars = new CatalogStar[n];
        for (int i = 0; i < n; i++) stars[i] = StarCatalog.GetStar(indices[i]);
        return stars;
    }
}
