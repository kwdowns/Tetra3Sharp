using System.Runtime.CompilerServices;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>
/// The acceptance stage a <see cref="PatternSearch"/> hands each candidate to.
/// Returning true ends the search with the acceptor's solution.
/// </summary>
internal interface IHypothesisAcceptor
{
    bool TryAccept(in Hypothesis hypothesis);
}
