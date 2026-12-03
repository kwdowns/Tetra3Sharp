// Ported to C# from postcard 1.1.3 (src/de/deserializer.rs, src/varint.rs, src/error.rs), MIT OR Apache-2.0; modified by Kyle Downs, 2026.
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Format;

/// <summary>Postcard encoder appending to a growable buffer.</summary>
internal sealed class PostcardWriter
{
    private byte[] _buffer;
    private int _length;

    public PostcardWriter(int capacity = 256) => _buffer = new byte[Math.Max(capacity, 16)];

    /// <summary>Bytes written so far.</summary>
    public int Length => _length;

    public ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _length);

    /// <summary>A copy of the bytes written.</summary>
    public byte[] ToArray() => _buffer.AsSpan(0, _length).ToArray();

    public void WriteU8(byte value) => GetSpan(1)[0] = value;

    public void WriteRaw(ReadOnlySpan<byte> bytes) => bytes.CopyTo(GetSpan(bytes.Length));

    public void WriteU16(ushort value) => WriteVarint(value);

    public void WriteU32(uint value) => WriteVarint(value);

    public void WriteU64(ulong value) => WriteVarint(value);

    /// <summary>A <c>usize</c> (lengths).</summary>
    public void WriteUsize(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        WriteVarint((ulong)value);
    }

    public void WriteI64(long value) => WriteVarint(Postcard.ZigZag(value));

    public void WriteF32(float value) => BinaryPrimitives.WriteSingleLittleEndian(GetSpan(4), value);

    public void WriteF64(double value) => BinaryPrimitives.WriteDoubleLittleEndian(GetSpan(8), value);

    public void WriteBool(bool value) => WriteU8(value ? (byte)1 : (byte)0);

    /// <summary><c>serialize_bytes</c>: a length, then the raw bytes.</summary>
    public void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        WriteUsize(bytes.Length);
        WriteRaw(bytes);
    }

    /// <summary>Reserves <paramref name="n"/> bytes at the end and returns them (advanced past).</summary>
    public Span<byte> GetSpan(int n)
    {
        if (_length + n > _buffer.Length)
        {
            long next = Math.Max((long)_buffer.Length * 2, (long)_length + n);
            if (next > Array.MaxLength) next = Math.Max((long)_length + n, Array.MaxLength);
            Array.Resize(ref _buffer, checked((int)next));
        }
        Span<byte> s = _buffer.AsSpan(_length, n);
        _length += n;
        return s;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteVarint(ulong value)
    {
        Span<byte> s = GetSpan(Postcard.VarintLength(value));
        int i = 0;
        while (value >= 0x80)
        {
            s[i++] = (byte)(value | 0x80);
            value >>= 7;
        }
        s[i] = (byte)value;
    }
}
