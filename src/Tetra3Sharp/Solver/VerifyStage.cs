using System.Runtime.CompilerServices;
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

    /// <summary>The coarse stage (no refined sigma).</summary>
    public static VerifyStage Coarse => default;

    public bool IsRefined { get; }

    public float SigmaRad { get; }

    /// <summary>The refined stage with the given match sigma.</summary>
    public static VerifyStage Refined(float sigmaRad) => new(true, sigmaRad);
}
