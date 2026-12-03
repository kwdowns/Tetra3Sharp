// Ported to C# from tetra3 0.14.0 (src/solver/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Tetra3Sharp.Solver;

/// <summary>The four catalog star indices of a <see cref="PatternEntry"/> (<c>[u32; 4]</c>).</summary>
[InlineArray(4)]
internal struct PatternStarIndices
{
    private uint _e0;
}
