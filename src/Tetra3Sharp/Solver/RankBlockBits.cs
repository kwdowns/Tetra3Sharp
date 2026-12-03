// Ported to C# from tetra3 0.14.0 (src/solver/pattern_catalog.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Tetra3Sharp.Format;

namespace Tetra3Sharp.Solver;

/// <summary>Occupancy bits of one <see cref="RankBlock"/>: bit <c>s % 64</c> of word <c>s / 64</c>.</summary>
[InlineArray(PatternCatalog.WordsPerBlock)]
internal struct RankBlockBits
{
    private ulong _e0;
}
