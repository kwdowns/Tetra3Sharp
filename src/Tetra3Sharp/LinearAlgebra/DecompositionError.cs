namespace Tetra3Sharp.LinearAlgebra;

/// <summary>Why a decomposition failed.</summary>
internal enum DecompositionError
{
    /// <summary>No error.</summary>
    None,

    /// <summary>The matrix is singular or nearly singular.</summary>
    Singular,

    /// <summary>The matrix is not positive definite (Cholesky).</summary>
    NotPositiveDefinite,
}
