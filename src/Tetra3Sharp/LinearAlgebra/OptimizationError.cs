namespace Tetra3Sharp.LinearAlgebra;

/// <summary>Why <see cref="LevenbergMarquardt.TrySolve"/> failed.</summary>
internal enum OptimizationError
{
    /// <summary>No error.</summary>
    None,

    /// <summary>Maximum number of iterations exceeded.</summary>
    MaxIterations,

    /// <summary>A singular or near-singular matrix.</summary>
    Singular,
}
