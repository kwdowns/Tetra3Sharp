// Ported to C# from tetra3 0.14.0 (src/aberration.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Xunit;

namespace Tetra3Sharp.Tests;

public class AberrationTests
{
    [Theory]
    [InlineData(0.0)]
    [InlineData(91.0)]
    [InlineData(182.0)]
    [InlineData(273.0)]
    [InlineData(365.25)]
    public void SpeedIsApproximately30KmS(double d)
    {
        var v = Aberration.EarthBarycentricVelocity(d);
        double speed = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        Assert.True(Math.Abs(speed - Aberration.VOrbKmS) < 0.01, $"day {d}: speed {speed:F4} km/s, expected ~{Aberration.VOrbKmS}");
    }

    [Fact]
    public void VernalEquinoxDirection()
    {
        // At vernal equinox (λ_Sun ≈ 0°), Earth velocity should be predominantly in -Y
        // equatorial (toward RA ≈ 18h).
        double d = (360.0 - Aberration.L0Deg) / Aberration.LRateDeg;
        var v = Aberration.EarthBarycentricVelocity(d);
        Assert.True(Math.Abs(v.X) < 1.0, $"vx at equinox: {v.X}");
        Assert.True(v.Y < -25.0, $"vy at equinox should be << 0: {v.Y}");
    }

    [Fact]
    public void HalfYearReversal()
    {
        var v1 = Aberration.EarthBarycentricVelocity(0.0);
        var v2 = Aberration.EarthBarycentricVelocity(365.25 / 2.0);
        double dot = v1.X * v2.X + v1.Y * v2.Y + v1.Z * v2.Z;
        Assert.True(dot < -800.0, $"half-year dot product should be strongly negative: {dot}"); // -v_orb² ≈ -887
    }

    // The crate's doc test on earth_barycentric_velocity (2025 July 10 ≈ J2000 + 9321 days).
    [Fact]
    public void DocExampleSpeed()
    {
        var v = Aberration.EarthBarycentricVelocity(9321.0);
        double speed = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        Assert.True(Math.Abs(speed - 29.8) < 0.5);
    }

    [Fact]
    public void NanInputPropagates()
    {
        var v = Aberration.EarthBarycentricVelocity(double.NaN);
        Assert.True(double.IsNaN(v.X) && double.IsNaN(v.Y) && double.IsNaN(v.Z));
    }
}
