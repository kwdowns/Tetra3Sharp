using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>One entry of the candidate-key list: <c>(dist², key)</c>.</summary>
internal struct KeyEntry
{
    public uint Dist;
    public Key5 Key;
}
