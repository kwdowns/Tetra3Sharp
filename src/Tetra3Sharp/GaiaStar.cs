// Ported to C# from tetra3 0.14.0 (src/catalogs/gaia.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Buffers;
using System.Buffers.Binary;

using Tetra3Sharp.Catalogs;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Format;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>
/// One Gaia DR3 (merged with Hipparcos gap-fill) catalog record as the loader keeps it. RA and Dec
/// are narrowed to f32 from the file's f64 degrees at load time.
/// </summary>
public readonly struct GaiaStar
{
    public GaiaStar(long sourceId, float raDeg, float decDeg, float photGMeanMag, float pmra, float pmdec)
    {
        SourceId = sourceId;
        RaDeg = raDeg;
        DecDeg = decDeg;
        PhotGMeanMag = photGMeanMag;
        Pmra = pmra;
        Pmdec = pmdec;
    }

    /// <summary>Gaia <c>source_id</c>; negative values are Hipparcos gap-fill stars (<c>-HIP</c>).</summary>
    public long SourceId { get; }

    /// <summary>Right ascension, degrees (ICRS, epoch J2016.0).</summary>
    public float RaDeg { get; }

    /// <summary>Declination, degrees (ICRS, epoch J2016.0).</summary>
    public float DecDeg { get; }

    /// <summary>Gaia G magnitude.</summary>
    public float PhotGMeanMag { get; }

    /// <summary>
    /// Proper motion in RA (mas/yr, as μα·cos δ). The binary format encodes missing proper
    /// motion as 0.0, so this is never optional.
    /// </summary>
    public float Pmra { get; }

    /// <summary>Proper motion in Dec (mas/yr).</summary>
    public float Pmdec { get; }
}
