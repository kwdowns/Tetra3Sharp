// Ported to C# from tetra3 0.14.0 (src/star.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Catalogs;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp;

/// <summary>Conversions from raw catalog records to <see cref="CatalogStar"/> (<c>star.rs</c>).</summary>
internal static class StarConversions
{
    /// <summary>Gaia DR3 reference epoch is J2016.0.</summary>
    private const double GaiaEpochYear = 2016.0;

    /// <summary>Converts milliarcseconds/year to radians/year (Gaia and Hipparcos proper motions are in mas/yr).</summary>
    private const double MasPerYrToRadPerYr = 2.0 * Math.PI / (3600.0 * 1000.0 * 360.0);

    /// <summary>Hipparcos reference epoch is J1991.25.</summary>
    internal const double HipparcosEpochYear = 1991.25;

    /// <summary>
    /// <c>star_from_hipparcos</c>: converts a Hipparcos record to a <see cref="CatalogStar"/>, propagating
    /// proper motion to <paramref name="epochYear"/> when given (else the J1991.25 position is used).
    /// Proper motion near the celestial poles (<c>|cos δ| ≤ 0.05</c>, |δ| &gt; ~87°) is ignored because
    /// the cos δ divisor becomes numerically unstable, following tetra3/cedar-solve. The magnitude is
    /// Johnson V (<see cref="HipparcosStar.HpToV"/>), the id the HIP number.
    /// </summary>
    internal static CatalogStar FromHipparcos(in HipparcosStar star, double? epochYear)
    {
        float ra;
        float dec;
        if (epochYear is double targetYear)
        {
            double dtYears = targetYear - HipparcosEpochYear;
            double cosDec = Math.Cos(star.DecRad);

            // Near the poles, cos(dec) -> 0 makes the RA correction blow up.
            // Following tetra3: skip proper motion for |dec| > ~87 degrees.
            double muRa;
            double muDec;
            if (Math.Abs(cosDec) > 0.05)
            {
                double muAlphaCosDelta = star.PmRa * MasPerYrToRadPerYr;
                muDec = star.PmDec * MasPerYrToRadPerYr;
                // pm_ra from Hipparcos is mu_alpha*cos(delta), so divide by cos(dec)
                muRa = muAlphaCosDelta / cosDec;
            }
            else
            {
                muRa = 0.0;
                muDec = 0.0;
            }

            ra = (float)(star.RaRad + (muRa * dtYears));
            dec = (float)(star.DecRad + (muDec * dtYears));
        }
        else
        {
            ra = (float)star.RaRad;
            dec = (float)star.DecRad;
        }

        return new CatalogStar(star.Hip, ra, dec, star.HpToV());
    }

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
