// Ported to C# from numeris 0.6.0 (src/optim/mod.rs), MIT; modified by Kyle Downs, 2026.

namespace Tetra3Sharp.Numerics;

/// <summary>numeris <c>OptimError</c>, the variants the Levenberg–Marquardt solver returns.</summary>
internal enum OptimError
{
    /// <summary>No error.</summary>
    None,

    /// <summary>Maximum number of iterations exceeded.</summary>
    MaxIterations,

    /// <summary>A singular or near-singular matrix.</summary>
    Singular,
}
