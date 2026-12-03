// Ported to C# from tetra3 0.14.0 (src/solver/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Diagnostics.CodeAnalysis;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp;

/// <summary>
/// Why a plate-solve attempt produced no solution. A successful solve carries a <see cref="Solution"/>
/// instead (see <see cref="SolveResult"/>). The numeric values are tetra3's postcard variant indices.
/// </summary>
public enum SolveStatus
{
    /// <summary>All pattern combinations were exhausted without a match.</summary>
    NoMatch = 0,

    /// <summary>
    /// The search budget was exhausted before a match was found: either the wall-clock
    /// <see cref="SolveConfig.SolveTimeoutMs"/> or the pattern count
    /// <see cref="SolveConfig.MaxPatternsChecked"/>, whichever tripped first.
    /// </summary>
    Timeout = 1,

    /// <summary>Too few centroids were provided to form a pattern.</summary>
    TooFew = 2,

    /// <summary>
    /// The <see cref="SolveConfig"/> failed validation; nothing was searched (see
    /// <see cref="SolveConfig.Validate"/>).
    /// </summary>
    InvalidConfig = 3,

    /// <summary>A solution was found (<see cref="SolveResult.IsSuccess"/>); not a tetra3 failure variant.</summary>
    MatchFound = 4,
}
