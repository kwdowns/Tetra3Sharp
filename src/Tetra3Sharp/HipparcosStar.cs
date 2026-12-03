// Ported to C# from tetra3 0.14.0 (src/catalogs/hipparcos.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

namespace Tetra3Sharp;

/// <summary>
/// A star from the Hipparcos catalog (new reduction, I/311, <c>hip2.dat</c>), as
/// <see cref="HipparcosCatalog.LoadHipparcosCatalog(string)"/> reads it.
/// </summary>
/// <remarks>
/// Only the fields the solver consumes (position, proper motion, and the magnitude/colour used for
/// the Hp→V transform) are parsed and stored; the catalog's per-field uncertainties, parallax, and
/// V−I colour are skipped.
/// </remarks>
public readonly struct HipparcosStar
{
    public HipparcosStar(uint hip, double raRad, double decRad, double pmRa, double pmDec, float hpmag, float bV)
    {
        Hip = hip;
        RaRad = raRad;
        DecRad = decRad;
        PmRa = pmRa;
        PmDec = pmDec;
        Hpmag = hpmag;
        BV = bV;
    }

    /// <summary>Hipparcos identifier (HIP number).</summary>
    public uint Hip { get; }

    /// <summary>Right ascension, radians (ICRS, epoch J1991.25).</summary>
    public double RaRad { get; }

    /// <summary>Declination, radians (ICRS, epoch J1991.25).</summary>
    public double DecRad { get; }

    /// <summary>Proper motion in RA (mas/yr, as μα·cos δ).</summary>
    public double PmRa { get; }

    /// <summary>Proper motion in Dec (mas/yr).</summary>
    public double PmDec { get; }

    /// <summary>Hipparcos Hp magnitude.</summary>
    public float Hpmag { get; }

    /// <summary>Johnson B−V colour.</summary>
    public float BV { get; }

    /// <summary>
    /// <c>hp_to_v</c>: converts the Hipparcos Hp magnitude and Johnson B−V colour to Johnson V using the
    /// standard 4th-order polynomial (ESA SP-1200, Volume 1, Table 1.3.5). Valid for roughly
    /// −0.2 &lt; (B−V) &lt; 1.8. Computed in f32, as tetra3 does.
    /// </summary>
    public float HpToV()
    {
        float b = BV;
        float delta = (0.304f * b) - (0.202f * b * b) + (0.107f * b * b * b) - (0.045f * b * b * b * b);
        return Hpmag - delta;
    }
}
