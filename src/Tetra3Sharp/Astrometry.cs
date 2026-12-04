using Tetra3Sharp.LinearAlgebra;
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
        Double3 v = Aberration.EarthBarycentricVelocity(daysSinceJ2000);
        return new Vector3D(v.X, v.Y, v.Z);
    }

    /// <summary>
    /// <see cref="EarthBarycentricVelocity(double)"/> at a calendar time, converted to days since
    /// J2000.0 as the tetra3rs Python binding converts a <c>datetime</c>: the Julian Date from the
    /// date and time fields (Meeus, <i>Astronomical Algorithms</i>, ch. 7, Gregorian) minus 2451545.0.
    /// The fields are used as given, with no time-zone conversion, and are taken as UTC (the ~69 s
    /// UTC–TT offset is negligible here); sub-microsecond ticks are dropped, as a Python
    /// <c>datetime</c> has none.
    /// </summary>
    public static Vector3D EarthBarycentricVelocity(DateTime utc) => EarthBarycentricVelocity(DaysSinceJ2000(utc));

    /// <summary>The binding's <c>datetime_to_jd(...) - 2_451_545.0</c>.</summary>
    internal static double DaysSinceJ2000(DateTime t)
    {
        int year = t.Year;
        int month = t.Month;
        int y = month <= 2 ? year - 1 : year;
        int m = month <= 2 ? month + 12 : month;
        int a = y / 100;
        int b = 2 - a + (a / 4); // Gregorian correction
        double jdDay = Math.Floor(365.25 * (double)(y + 4716))
            + Math.Floor(30.6001 * (double)(m + 1))
            + (double)t.Day
            + (double)b
            - 1524.5;
        int microsecond = (int)(t.Ticks % TimeSpan.TicksPerSecond / 10);
        double frac = ((double)t.Hour + ((double)t.Minute / 60.0) + (((double)t.Second + ((double)microsecond * 1e-6)) / 3600.0)) / 24.0;
        return (jdDay + frac) - 2_451_545.0;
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
