// Ported to C# from tetra3 0.14.0 (src/solver/pattern_catalog.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Tetra3Sharp.Format;

namespace Tetra3Sharp.Solver;

/// <summary>
/// One cache line of the occupancy bitmap with its rank prefix (Rust <c>#[repr(C, align(64))]</c>).
/// The size is 64 bytes; managed arrays cannot request 64-byte alignment, so a block may straddle
/// two cache lines.
/// </summary>
[StructLayout(LayoutKind.Sequential, Size = 64)]
internal struct RankBlock : IEquatable<RankBlock>
{
    /// <summary>Occupied slots in all earlier blocks.</summary>
    public ulong Rank;

    /// <summary>Occupancy of this block's slots: bit <c>s % 64</c> of word <c>s / 64</c>.</summary>
    public RankBlockBits Bits;

    public readonly bool Equals(RankBlock other)
    {
        if (Rank != other.Rank) return false;
        for (int i = 0; i < PatternCatalog.WordsPerBlock; i++)
        {
            if (Bits[i] != other.Bits[i]) return false;
        }
        return true;
    }

    public override readonly bool Equals(object? obj) => obj is RankBlock b && Equals(b);

    public override readonly int GetHashCode() => HashCode.Combine(Rank, Bits[0], Bits[1], Bits[6]);

    public static bool operator ==(RankBlock left, RankBlock right) => left.Equals(right);

    public static bool operator !=(RankBlock left, RankBlock right) => !left.Equals(right);
}
