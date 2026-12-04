using Tetra3Sharp.LinearAlgebra;

namespace Tetra3Sharp;

/// <summary>
/// Stellar aberration utilities: an approximate Earth barycentric velocity for first-order
/// stellar aberration correction.
/// </summary>
internal static class Aberration
{
    /// <summary>Mean orbital speed of Earth in km/s.</summary>
    internal const double VOrbKmS = 29.7859;

    /// <summary>Obliquity of the ecliptic (J2000), in radians.</summary>
    internal const double ObliquityRad = 23.4393 * (Math.PI / 180.0);

    /// <summary>Sun's mean ecliptic longitude at J2000.0, in degrees.</summary>
    internal const double L0Deg = 280.460;

    /// <summary>Daily rate of the Sun's mean ecliptic longitude, in degrees/day.</summary>
    internal const double LRateDeg = 0.9856474;

    /// <summary>
    /// Approximate Earth barycentric velocity in km/s (ICRS equatorial frame), from a
    /// circular-orbit approximation of Earth's motion around the Sun. Accuracy is about
    /// 0.5 km/s, limited by the neglected orbital eccentricity; the Sun's barycentric motion is
    /// also neglected.
    /// </summary>
    /// <param name="daysSinceJ2000">
    /// Days since J2000.0 (2000 January 1, 12:00 TT). Must be finite: NaN or infinity propagates
    /// into a NaN velocity.
    /// </param>
    /// <returns><c>(vx, vy, vz)</c> in km/s, ICRS equatorial frame.</returns>
    public static Double3 EarthBarycentricVelocity(double daysSinceJ2000)
    {
        // Sun's mean ecliptic longitude
        double lambdaDeg = L0Deg + LRateDeg * daysSinceJ2000;
        double lambda = FloatMath.ToRadians(lambdaDeg);

        double sinL = Math.Sin(lambda);
        double cosL = Math.Cos(lambda);
        double cosE = Math.Cos(ObliquityRad);
        double sinE = Math.Sin(ObliquityRad);

        // Earth velocity in ecliptic: [v_orb * sin(λ), -v_orb * cos(λ), 0]
        // Rotate ecliptic → equatorial (ICRS)
        return new Double3(
            VOrbKmS * sinL,
            -VOrbKmS * cosL * cosE,
            -VOrbKmS * cosL * sinE);
    }
}
