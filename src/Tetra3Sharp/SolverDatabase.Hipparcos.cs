// Ported to C# from tetra3 0.14.0 (src/solver/database.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Microsoft.Extensions.Logging;

namespace Tetra3Sharp;

public sealed partial class SolverDatabase
{
    /// <summary>
    /// <c>generate_from_hipparcos</c>: generates a solver database from a Hipparcos catalog file
    /// (<c>hip2.dat</c>, see <see cref="HipparcosCatalog.LoadHipparcosCatalog(string)"/>). Each star is
    /// converted with its V magnitude (from Hp and B−V) and propagated to
    /// <see cref="GenerateDatabaseConfig.EpochProperMotionYear"/>; when that is null the catalog
    /// positions are used as they are and the database records the Hipparcos epoch, 1991.25.
    /// </summary>
    /// <exception cref="Tetra3Exception">An unreadable or wrong-format catalog, an invalid config, or a lattice over the size limit.</exception>
    public static SolverDatabase GenerateFromHipparcos(string catalogPath, GenerateDatabaseConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (Log.For(LogLevel.Information) is { } log) Log.LoadingHipparcos(log, catalogPath);
        HipparcosStar[] hipStars = HipparcosCatalog.LoadHipparcosCatalog(catalogPath);
        if (Log.For(LogLevel.Information) is { } log2) Log.LoadedHipparcos(log2, hipStars.Length);
        var stars = new CatalogStar[hipStars.Length];
        for (int i = 0; i < hipStars.Length; i++)
        {
            stars[i] = StarConversions.FromHipparcos(hipStars[i], config.EpochProperMotionYear);
        }
        return GenerateFromStarList(stars, config, StarConversions.HipparcosEpochYear);
    }
}
