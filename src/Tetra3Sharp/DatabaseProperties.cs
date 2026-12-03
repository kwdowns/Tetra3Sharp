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

// ── Database properties ──

/// <summary>Metadata describing how a solver database was built.</summary>
/// <remarks>
/// Field order is the postcard wire order. Equality is Rust's derived <c>PartialEq</c> (floats
/// compared with <c>==</c>); tests tamper with a copy through <c>with</c>.
/// </remarks>
public sealed record DatabaseProperties
{
    /// <summary>Number of quantization bins per edge-ratio dimension. Computed as <c>round(0.25 / pattern_max_error)</c>.</summary>
    public uint PatternBins { get; init; }

    /// <summary>Maximum tolerated error in edge ratios for a match.</summary>
    public float PatternMaxError { get; init; }

    /// <summary>Maximum FOV the database was built for (radians).</summary>
    public float MaxFovRad { get; init; }

    /// <summary>Minimum FOV the database was built for (radians).</summary>
    public float MinFovRad { get; init; }

    /// <summary>Faintest star magnitude included.</summary>
    public float StarMaxMagnitude { get; init; }

    /// <summary>Total number of distinct patterns stored.</summary>
    public uint NumPatterns { get; init; }

    /// <summary>Catalog coordinate epoch (e.g. 2000 for J2000/ICRS).</summary>
    public ushort EpochEquinox { get; init; }

    /// <summary>Year to which proper motions were propagated.</summary>
    public float EpochProperMotionYear { get; init; }

    /// <summary>Max catalog stars per FOV used for verification.</summary>
    public uint VerificationStarsPerFov { get; init; }

    /// <summary>Lattice field oversampling factor during generation.</summary>
    public uint LatticeFieldOversampling { get; init; }

    /// <summary>Number of patterns generated per lattice field.</summary>
    public uint PatternsPerLatticeField { get; init; }

    public bool Equals(DatabaseProperties? other) =>
        other is not null
        && PatternBins == other.PatternBins
        && PatternMaxError == other.PatternMaxError
        && MaxFovRad == other.MaxFovRad
        && MinFovRad == other.MinFovRad
        && StarMaxMagnitude == other.StarMaxMagnitude
        && NumPatterns == other.NumPatterns
        && EpochEquinox == other.EpochEquinox
        && EpochProperMotionYear == other.EpochProperMotionYear
        && VerificationStarsPerFov == other.VerificationStarsPerFov
        && LatticeFieldOversampling == other.LatticeFieldOversampling
        && PatternsPerLatticeField == other.PatternsPerLatticeField;

    public override int GetHashCode() => HashCode.Combine(PatternBins, NumPatterns, VerificationStarsPerFov, LatticeFieldOversampling, PatternsPerLatticeField);
}
