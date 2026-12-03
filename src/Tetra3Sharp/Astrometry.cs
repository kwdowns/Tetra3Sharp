using Tetra3Sharp.Numerics;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>
/// tetra3's free astrometry helpers: the approximate Earth barycentric velocity for aberration
/// correction (<c>earth_barycentric_velocity</c>) and the gnomonic (TAN) projection the WCS uses
/// (<c>tan_project</c>, <c>inverse_tan_project</c>). Angles are radians.
/// </summary>
public static class Astrometry
{
    /// <summary>
    /// Approximate Earth barycentric velocity in km/s (ICRS), from a circular-orbit model accurate to
    /// about 0.5 km/s, for <see cref="SolveConfig.ObserverVelocityKmS"/>.
    /// </summary>
    /// <param name="daysSinceJ2000">Days since J2000.0 (2000 January 1, 12:00 TT).</param>
    public static Vector3D EarthBarycentricVelocity(double daysSinceJ2000)
    {
        Vec3d v = Aberration.EarthBarycentricVelocity(daysSinceJ2000);
        return new Vector3D(v.X, v.Y, v.Z);
    }

    /// <summary>
    /// Forward gnomonic projection of (<paramref name="ra"/>, <paramref name="dec"/>) onto the tangent
    /// plane at (<paramref name="crvalRa"/>, <paramref name="crvalDec"/>). False when the point is on
    /// or behind the tangent plane.
    /// </summary>
    public static bool TanProject(double ra, double dec, double crvalRa, double crvalDec, out double xi, out double eta) =>
        WcsRefine.TanProject(ra, dec, crvalRa, crvalDec, out xi, out eta);

    /// <summary>Inverse gnomonic projection: tangent plane (ξ, η) at CRVAL → (RA, Dec).</summary>
    public static (double Ra, double Dec) InverseTanProject(double xi, double eta, double crvalRa, double crvalDec) =>
        WcsRefine.InverseTanProject(xi, eta, crvalRa, crvalDec);
}
