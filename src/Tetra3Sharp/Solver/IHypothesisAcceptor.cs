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
