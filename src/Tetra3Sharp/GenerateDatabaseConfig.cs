// Ported to C# from tetra3 0.14.0 (src/solver/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Tetra3Sharp.Catalogs;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Format;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

// ── Configuration for database generation ──

/// <summary>Parameters controlling database generation.</summary>
public sealed record GenerateDatabaseConfig
{
    /// <summary>Maximum FOV in degrees.</summary>
    public float MaxFovDeg { get; set; } = 30.0f;

    /// <summary>Minimum FOV in degrees. If null, equals max_fov (single-scale database).</summary>
    public float? MinFovDeg { get; set; }

    /// <summary>Faintest star magnitude to include. Null = auto-compute from star density.</summary>
    public float? StarMaxMagnitude { get; set; }

    /// <summary>
    /// Maximum edge-ratio error for pattern matching. Determines bin count:
    /// <c>bins = round(0.25 / pattern_max_error)</c>. Default 0.001 → 250 bins.
    /// </summary>
    public float PatternMaxError { get; set; } = 0.001f;

    /// <summary>Oversampling factor for lattice field distribution. Default 100.</summary>
    public uint LatticeFieldOversampling { get; set; } = 100;

    /// <summary>Patterns to generate per lattice field. Default 50.</summary>
    public uint PatternsPerLatticeField { get; set; } = 50;

    /// <summary>Max catalog stars per FOV for verification. Default 150.</summary>
    public uint VerificationStarsPerFov { get; set; } = 150;

    /// <summary>Multiscale FOV step ratio. Default 1.5.</summary>
    public float MultiscaleStep { get; set; } = 1.5f;

    /// <summary>Year for proper motion propagation. Null = don't propagate. Default 2025.0.</summary>
    public double? EpochProperMotionYear { get; set; } = 2025.0;

    /// <summary>HEALPix nside for the spatial star catalog index. Default 16.</summary>
    public uint CatalogNside { get; set; } = 16;

    /// <summary>
    /// Validate that the generation parameters are self-consistent, before they drive index arithmetic
    /// that would otherwise overflow, divide by zero, or silently corrupt every pattern key.
    /// </summary>
    /// <exception cref="Tetra3Exception">
    /// <see cref="Tetra3ErrorKind.InvalidInput"/> with a specific message for the first offending field.
    /// </exception>
    public void Validate()
    {
        if (!(float.IsFinite(MaxFovDeg) && MaxFovDeg > 0.0f && MaxFovDeg < 180.0f))
        {
            throw Tetra3Exception.InvalidInput($"max_fov_deg must be in (0, 180), got {MaxFovDeg}");
        }
        if (MinFovDeg is float minFov && !(float.IsFinite(minFov) && minFov > 0.0f && minFov <= MaxFovDeg))
        {
            throw Tetra3Exception.InvalidInput($"min_fov_deg must be in (0, max_fov_deg={MaxFovDeg}], got {minFov}");
        }
        // bins = round(0.25 / pattern_max_error). Values above 0.25 round to a single bin (degenerate
        // hash — every key dimension collapses), so the documented valid range is (0, 0.25].
        if (!(float.IsFinite(PatternMaxError) && PatternMaxError > 0.0f && PatternMaxError <= 0.25f))
        {
            throw Tetra3Exception.InvalidInput($"pattern_max_error must be finite and in (0, 0.25], got {PatternMaxError}");
        }
        // fov_divisions uses ln(multiscale_step) as a divisor; step <= 1 gives a zero/negative log and
        // an infinite/NaN division count.
        if (!(float.IsFinite(MultiscaleStep) && MultiscaleStep > 1.0f))
        {
            throw Tetra3Exception.InvalidInput($"multiscale_step must be finite and > 1.0, got {MultiscaleStep}");
        }
        if (VerificationStarsPerFov == 0)
        {
            throw Tetra3Exception.InvalidInput("verification_stars_per_fov must be >= 1");
        }
        if (CatalogNside == 0 || CatalogNside > StarCatalog.MaxNside)
        {
            throw Tetra3Exception.InvalidInput($"catalog_nside must be in [1, {StarCatalog.MaxNside}], got {CatalogNside}");
        }
        // The epoch multiplies proper motions (star.ra + μ·Δt); NaN/absurd years silently produce NaN
        // star positions and a useless database.
        if (EpochProperMotionYear is double year && !(double.IsFinite(year) && year >= 1000.0 && year <= 3000.0))
        {
            throw Tetra3Exception.InvalidInput($"epoch_proper_motion_year must be a plausible year in [1000, 3000], got {year}");
        }
    }
}
