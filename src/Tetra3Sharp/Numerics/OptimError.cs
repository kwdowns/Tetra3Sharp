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
