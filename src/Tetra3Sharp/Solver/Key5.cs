using System.Runtime.CompilerServices;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>A 5-element pattern key (one uint bin per edge ratio).</summary>
[InlineArray(Pattern.NumEdgeRatios)]
internal struct Key5
{
    private uint _e0;
}
