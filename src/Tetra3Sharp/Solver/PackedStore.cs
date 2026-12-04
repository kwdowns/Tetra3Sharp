using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Tetra3Sharp.Format;

namespace Tetra3Sharp.Solver;

/// <summary>
/// The packed section: owned, or a range of a shared buffer — the database file's bytes, kept as
/// the table's backing store so loading does not copy the section. Equality compares the bytes.
/// </summary>
internal readonly struct PackedStore : IEquatable<PackedStore>
{
    private readonly byte[] _buffer;
    private readonly int _start;
    private readonly int _length;

    private PackedStore(byte[] buffer, int start, int length, bool shared)
    {
        _buffer = buffer;
        _start = start;
        _length = length;
        IsShared = shared;
    }

    /// <summary>A store that owns all of <paramref name="bytes"/>.</summary>
    public static PackedStore Owned(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return new PackedStore(bytes, 0, bytes.Length, shared: false);
    }

    /// <summary>A store over <paramref name="length"/> bytes of a shared <paramref name="buffer"/> from <paramref name="start"/>.</summary>
    public static PackedStore Shared(byte[] buffer, int start, int length)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((long)start + length, buffer.Length, nameof(length));
        return new PackedStore(buffer, start, length, shared: true);
    }

    /// <summary>True for a range of a shared buffer.</summary>
    public bool IsShared { get; }

    /// <summary>Length in bytes.</summary>
    public int Length => _length;

    /// <summary>The bytes.</summary>
    public ReadOnlySpan<byte> Span
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _buffer is null ? default : new ReadOnlySpan<byte>(_buffer, _start, _length);
    }

    public bool Equals(PackedStore other) => Span.SequenceEqual(other.Span);

    public override bool Equals(object? obj) => obj is PackedStore p && Equals(p);

    public override int GetHashCode() => _length;

    public static bool operator ==(PackedStore left, PackedStore right) => left.Equals(right);

    public static bool operator !=(PackedStore left, PackedStore right) => !left.Equals(right);

    public override string ToString() => $"PackedStore({(IsShared ? "shared" : "owned")}, {_length} bytes)";
}
