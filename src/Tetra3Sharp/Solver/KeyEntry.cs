// Ported to C# from tetra3 0.14.0 (src/solver/pattern_search.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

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
