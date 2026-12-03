// Ported to C# from tetra3 0.14.0 (src/star.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Catalogs;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp;

/// <summary>Conversions from raw catalog records to <see cref="CatalogStar"/> (<c>star.rs</c>).</summary>
internal static class StarConversions
{
    /// <summary>Gaia DR3 reference epoch is J2016.0.</summary>
    private const double GaiaEpochYear = 2016.0;

    /// <summary>Gaia proper motions are in mas/yr.</summary>
    private const double MasPerYrToRadPerYr = 2.0 * Math.PI / (3600.0 * 1000.0 * 360.0);

    /// <summary>
    /// <c>star_from_gaia</c>: converts a Gaia record to a <see cref="CatalogStar"/>, propagating proper
    /// motion to <paramref name="epochYear"/> when given (else the J2016.0 position is used).
    /// Proper motion is skipped where <c>|cos δ| ≤ 0.05</c> (near the poles), as tetra3 and
    /// cedar-solve do. The source id is stored directly.
    /// </summary>
    internal static CatalogStar FromGaia(in GaiaStar star, double? epochYear)
    {
        double raRad = RustMath.ToRadians((double)star.RaDeg);
        double decRad = RustMath.ToRadians((double)star.DecDeg);

        float ra;
        float dec;
        if (epochYear is double targetYear)
        {
            double dtYears = targetYear - GaiaEpochYear;
            double cosDec = Math.Cos(decRad);

            double muRa;
            double muDec;
            if (Math.Abs(cosDec) > 0.05)
            {
                // Gaia pmra is mu_alpha*cos(delta), same convention as Hipparcos
                double muAlphaCosDelta = (double)star.Pmra * MasPerYrToRadPerYr;
                muDec = (double)star.Pmdec * MasPerYrToRadPerYr;
                muRa = muAlphaCosDelta / cosDec;
            }
            else
            {
                muRa = 0.0;
                muDec = 0.0;
            }

            ra = (float)(raRad + muRa * dtYears);
            dec = (float)(decRad + muDec * dtYears);
        }
        else
        {
            ra = (float)raRad;
            dec = (float)decRad;
        }

        return new CatalogStar(star.SourceId, ra, dec, star.PhotGMeanMag);
    }
}
