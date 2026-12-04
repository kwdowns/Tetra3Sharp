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
