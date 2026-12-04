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
