// Ported to C# from tetra3 0.14.0 (src/solver/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Tetra3Sharp.Solver;

// ── Pattern hash table entry ──

/// <summary>
/// A single slot in the pattern hash table.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="PatternCatalog"/> stores occupied entries packed (22 bytes, see
/// <see cref="PatternCatalog.PackedEntryBytes"/>) and hands them out by value; this struct is also
/// the slot type of a dense table (<see cref="PatternCatalog.FromDense"/>).
/// </para>
/// <para>
/// Equality is Rust's derived <c>PartialEq</c>: <see cref="LargestEdge"/> is compared with
/// <c>==</c> (NaN never equal, −0 equals +0). The Rust struct's explicit <c>_pad: u16</c> is the
/// trailing two bytes of the 24-byte layout here.
/// </para>
/// </remarks>
[StructLayout(LayoutKind.Sequential, Size = 24)]
internal readonly struct PatternEntry : IEquatable<PatternEntry>
{
    /// <summary>Sentinel value for an empty slot of a dense table.</summary>
    public static PatternEntry Empty => default;

    private readonly PatternStarIndices _starIndices;

    /// <summary>Create a new pattern entry.</summary>
    public PatternEntry(uint i0, uint i1, uint i2, uint i3, float largestEdge, ushort keyHash)
    {
        _starIndices[0] = i0;
        _starIndices[1] = i1;
        _starIndices[2] = i2;
        _starIndices[3] = i3;
        LargestEdge = largestEdge;
        KeyHash = keyHash;
    }

    /// <summary>Create a new pattern entry from four star indices.</summary>
    public PatternEntry(ReadOnlySpan<uint> starIndices, float largestEdge, ushort keyHash)
        : this(starIndices[0], starIndices[1], starIndices[2], starIndices[3], largestEdge, keyHash)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(starIndices.Length, 4, nameof(starIndices));
    }

    /// <summary>Indices into the star catalog for the 4 stars in this pattern.</summary>
    [UnscopedRef]
    public ReadOnlySpan<uint> StarIndices => _starIndices;

    /// <summary>Star index <paramref name="i"/> (0..3).</summary>
    public uint StarIndex(int i) => _starIndices[i];

    /// <summary>Largest pairwise edge angle (radians) — used for FOV consistency filtering.</summary>
    public float LargestEdge { get; }

    /// <summary>Lower 16 bits of the pattern key hash — fast pre-filter.</summary>
    public ushort KeyHash { get; }

    /// <summary>Returns <c>true</c> if this slot is empty (sentinel): all four star indices are zero.</summary>
    public bool IsEmpty => _starIndices[0] == 0 && _starIndices[1] == 0 && _starIndices[2] == 0 && _starIndices[3] == 0;

    public bool Equals(PatternEntry other) =>
        _starIndices[0] == other._starIndices[0]
        && _starIndices[1] == other._starIndices[1]
        && _starIndices[2] == other._starIndices[2]
        && _starIndices[3] == other._starIndices[3]
        && LargestEdge == other.LargestEdge
        && KeyHash == other.KeyHash;

    public override bool Equals(object? obj) => obj is PatternEntry e && Equals(e);

    // + 0f folds -0 into +0 so values that compare equal hash equal.
    public override int GetHashCode() =>
        HashCode.Combine(_starIndices[0], _starIndices[1], _starIndices[2], _starIndices[3], LargestEdge + 0f, KeyHash);

    public static bool operator ==(PatternEntry left, PatternEntry right) => left.Equals(right);

    public static bool operator !=(PatternEntry left, PatternEntry right) => !left.Equals(right);

    public override string ToString() =>
        $"PatternEntry {{ star_indices: [{_starIndices[0]}, {_starIndices[1]}, {_starIndices[2]}, {_starIndices[3]}], largest_edge: {LargestEdge}, key_hash: {KeyHash} }}";
}
