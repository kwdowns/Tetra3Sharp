// Ported to C# from tetra3 0.14.0 (src/solver/pattern_search.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>A 5-element pattern key (<c>[u32; NUM_EDGE_RATIOS]</c>).</summary>
[InlineArray(Pattern.NumEdgeRatios)]
internal struct Key5
{
    private uint _e0;
}
