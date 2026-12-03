// Ported to C# from tetra3 0.14.0 (src/solver/pattern_search.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>A candidate attitude produced by a hypothesis source, ready for verification.</summary>
internal readonly ref struct Hypothesis
{
    /// <summary>ICRS→camera rotation (proper; parity already folded in — see <see cref="Vectors"/>).</summary>
    public Mat3f Rotation { get; init; }

    /// <summary>FOV (radians) measured from the matched pattern: the scale the refinement locks to.</summary>
    public float Fov { get; init; }

    /// <summary>Verification vectors: brightness-ordered, parity applied, at the swept or the measured scale.</summary>
    public CentroidVectors Vectors { get; init; }

    /// <summary>Local (brightness-rank) indices of the 4 hypothesis-forming centroids, in combination order.</summary>
    public ReadOnlySpan<int> Pattern { get; init; }
}
