// Ported to C# from tetra3 0.14.0 (src/solver/pattern_search.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>
/// The acceptance stage a <see cref="PatternSearch"/> hands each candidate to (tetra3's
/// <c>on_hypothesis</c> callback). Returning true ends the search with the acceptor's solution.
/// </summary>
internal interface IHypothesisAcceptor
{
    bool TryAccept(in Hypothesis hypothesis);
}
