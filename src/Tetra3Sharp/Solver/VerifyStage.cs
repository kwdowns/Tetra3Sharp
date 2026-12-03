// Ported to C# from tetra3 0.14.0 (src/solver/verify.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Which attitude estimate is being verified: sets the expected residual scale σ and the matching
/// cutoff radius. <see cref="Coarse"/> is a search-stage attitude (σ = radius / 2.5, cutoff = the
/// search radius); a refined attitude carries its own σ (cutoff = 5σ, never beyond the search radius).
/// </summary>
internal readonly struct VerifyStage
{
    private VerifyStage(bool refined, float sigmaRad)
    {
        IsRefined = refined;
        SigmaRad = sigmaRad;
    }

    /// <summary><c>VerifyStage::Coarse</c>.</summary>
    public static VerifyStage Coarse => default;

    public bool IsRefined { get; }

    public float SigmaRad { get; }

    /// <summary><c>VerifyStage::Refined { sigma_rad }</c>.</summary>
    public static VerifyStage Refined(float sigmaRad) => new(true, sigmaRad);
}
