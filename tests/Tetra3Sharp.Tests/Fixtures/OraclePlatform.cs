using System.Runtime.InteropServices;
using Xunit;

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>
/// The goldens that depend on the platform's maths library. They were made with tetra3rs on Windows
/// x86-64, and both tetra3rs and .NET call the C runtime's <c>sin</c>, <c>cos</c>, <c>atan2</c>,
/// <c>pow</c> and so on, whose last bits differ between Windows and glibc. On Linux the same
/// generation already gives a different database (band-g8.0: 759,067 patterns instead of 759,062),
/// so every solve on it differs from the Windows goldens. The database gates
/// (<c>DatabaseOracleTests</c>, <c>StarDbOracleTests</c>) still compare the port with tetra3rs on
/// the same platform, so they run everywhere.
/// </summary>
internal static class OraclePlatform
{
    public static bool IsGoldenPlatform =>
        OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64;

    /// <summary>Skips the calling test unless this is the platform the goldens were made on.</summary>
    public static void RequireGoldenPlatform()
    {
        if (!IsGoldenPlatform)
        {
            Assert.Skip($"bit-level golden made on Windows x86-64; this is {RuntimeInformation.OSDescription} {RuntimeInformation.ProcessArchitecture}, whose maths library rounds differently");
        }
    }
}
