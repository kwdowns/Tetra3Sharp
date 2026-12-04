namespace Tetra3Sharp.LinearAlgebra;

/// <summary>numeris <c>OptimizationError</c>, the variants the Levenberg–Marquardt solver returns.</summary>
internal enum OptimizationError
{
    /// <summary>No error.</summary>
    None,

    /// <summary>Maximum number of iterations exceeded.</summary>
    MaxIterations,

    /// <summary>A singular or near-singular matrix.</summary>
    Singular,
}
