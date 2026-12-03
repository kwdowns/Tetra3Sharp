// Ported to C# from tetra3 0.14.0 (src/star.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Catalogs;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp;

/// <summary>
/// A "generic" star used for star matching. RA and Dec are already propagated to the
/// observation epoch. <see cref="Mag"/> is a catalog-dependent brightness used for filtering.
/// </summary>
/// <remarks>
/// Equality is Rust's derived <c>PartialEq</c>: fields compared with <c>==</c> (NaN never equal,
/// −0 equals +0).
/// </remarks>
public readonly struct CatalogStar : IEquatable<CatalogStar>
{
    public CatalogStar(long id, float raRad, float decRad, float mag)
    {
        Id = id;
        RaRad = raRad;
        DecRad = decRad;
        Mag = mag;
    }

    /// <summary>Catalog id (Gaia <c>source_id</c>; negative for Hipparcos gap-fill).</summary>
    public long Id { get; }

    /// <summary>Right ascension, radians (ICRS). Not wrapped: may be slightly outside [0, 2π).</summary>
    public float RaRad { get; }

    /// <summary>Declination, radians (ICRS).</summary>
    public float DecRad { get; }

    /// <summary>Catalog-dependent magnitude (Gaia G for Gaia stars).</summary>
    public float Mag { get; }

    /// <summary>Right ascension in degrees (<see cref="RaRad"/> widened to f64, not wrapped).</summary>
    public double RaDeg => double.RadiansToDegrees(RaRad);

    /// <summary>Declination in degrees.</summary>
    public double DecDeg => double.RadiansToDegrees(DecRad);

    /// <summary>Unit vector pointing to the star's position on the celestial sphere.</summary>
    internal Vec3f UVec() => StarCatalogMath.RadecToUvec(RaRad, DecRad);

    public bool Equals(CatalogStar other) =>
        Id == other.Id && RaRad == other.RaRad && DecRad == other.DecRad && Mag == other.Mag;

    public override bool Equals(object? obj) => obj is CatalogStar s && Equals(s);

    // + 0f folds -0 into +0 so values that compare equal hash equal.
    public override int GetHashCode() => HashCode.Combine(Id, RaRad + 0f, DecRad + 0f, Mag + 0f);

    public static bool operator ==(CatalogStar left, CatalogStar right) => left.Equals(right);

    public static bool operator !=(CatalogStar left, CatalogStar right) => !left.Equals(right);

    public override string ToString() => $"CatalogStar {{ id: {Id}, ra_rad: {RaRad}, dec_rad: {DecRad}, mag: {Mag} }}";
}
