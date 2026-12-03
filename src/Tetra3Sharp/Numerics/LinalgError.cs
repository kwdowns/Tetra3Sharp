// Ported to C# from numeris 0.6.0 (src/linalg/mod.rs), MIT; modified by Kyle Downs, 2026.

namespace Tetra3Sharp.Numerics;

/// <summary>numeris <c>LinalgError</c>: why a decomposition failed.</summary>
internal enum LinalgError
{
    /// <summary>No error.</summary>
    None,

    /// <summary>The matrix is singular or nearly singular.</summary>
    Singular,

    /// <summary>The matrix is not positive definite (Cholesky).</summary>
    NotPositiveDefinite,
}
