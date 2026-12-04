
namespace Tetra3Sharp;

// Catalog lookups: a star by catalog id, and the stars in a cone.
public sealed partial class SolverDatabase
{
    /// <summary>
    /// The catalog star with id <paramref name="catalogId"/> (for example a Gaia
    /// <c>source_id</c>), or null when the database has none. A linear scan of the id list; with
    /// duplicate ids, the first (brightest) star wins.
    /// </summary>
    public CatalogStar? GetStarById(long catalogId)
    {
        int index = Array.IndexOf(StarCatalogIds, catalogId);
        return index < 0 ? null : StarCatalog.GetStar(index);
    }

    /// <summary>
    /// The catalog stars within <paramref name="radiusDeg"/> of
    /// (<paramref name="raDeg"/>, <paramref name="decDeg"/>), brightest first (catalog index order).
    /// Each angle is rounded to float and then multiplied by π/180 rounded to float.
    /// </summary>
    public CatalogStar[] ConeSearch(double raDeg, double decDeg, double radiusDeg) =>
        ConeSearchRad(FloatMath.ToRadians((float)raDeg), FloatMath.ToRadians((float)decDeg), FloatMath.ToRadians((float)radiusDeg));

    /// <summary>
    /// The catalog stars within <paramref name="radiusRad"/> of (<paramref name="raRad"/>,
    /// <paramref name="decRad"/>), brightest first: <see cref="ConeSearch"/> with the angles already
    /// in float radians.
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
