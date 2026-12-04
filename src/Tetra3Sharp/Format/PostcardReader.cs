using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Format;

/// <summary>Sequential postcard decoder over a byte span. Every failure throws a <see cref="Tetra3ErrorKind.Postcard"/> error.</summary>
internal ref struct PostcardReader
{
    private readonly ReadOnlySpan<byte> _buffer;
    private int _pos;

    public PostcardReader(ReadOnlySpan<byte> buffer)
    {
        _buffer = buffer;
        _pos = 0;
    }

    /// <summary>Offset of the next unread byte from the start of the buffer.</summary>
    public readonly int Position => _pos;

    /// <summary>Bytes not yet read.</summary>
    public readonly int Remaining => _buffer.Length - _pos;

    public byte ReadByte()
    {
        if (_pos >= _buffer.Length) throw End();
        return _buffer[_pos++];
    }

    public ushort ReadUInt16() => (ushort)ReadVarint(3, 16);

    public uint ReadUInt32() => (uint)ReadVarint(5, 32);

    public ulong ReadUInt64() => ReadVarint(10, 64);

    public long ReadInt64() => Postcard.UnZigZag(ReadUInt64());

    public float ReadSingle() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));

    public double ReadDouble() => BinaryPrimitives.ReadDoubleLittleEndian(Take(8));

    /// <summary><c>deserialize_bool</c>: one byte, 0 or 1; anything else is <c>DeserializeBadBool</c>.</summary>
    public bool ReadBool() => ReadByte() switch
    {
        0 => false,
        1 => true,
        _ => throw Tetra3Exception.Postcard(Postcard.BadBool),
    };

    /// <summary>
    /// A sequence length (<c>usize</c>), checked against the bytes left: each element takes at least
    /// <paramref name="minElementBytes"/>, so a longer claim cannot decode. Returns -1 for such a
    /// claim, and nothing should be allocated from it; the caller then decodes elements until one
    /// fails, so the error is the one postcard's element-by-element decode reports.
    /// </summary>
    public int ReadSeqLength(int minElementBytes)
    {
        ulong len = ReadUInt64();
        if (len > (ulong)(Remaining / minElementBytes)) return -1;
        return (int)len;
    }

    /// <summary><c>deserialize_bytes</c>: a length, then that many bytes, borrowed from the input.</summary>
    public ReadOnlySpan<byte> ReadBytes() => ReadBytes(out _);

    /// <summary><see cref="ReadBytes()"/>, also giving the section's offset in the buffer.</summary>
    public ReadOnlySpan<byte> ReadBytes(out int offset)
    {
        ulong len = ReadUInt64();
        if (len > (ulong)Remaining) throw End();
        offset = _pos;
        return Take((int)len);
    }

    private ReadOnlySpan<byte> Take(int n)
    {
        if (n > Remaining) throw End();
        ReadOnlySpan<byte> s = _buffer.Slice(_pos, n);
        _pos += n;
        return s;
    }

    private ulong ReadVarint(int maxBytes, int bits)
    {
        byte maxOfLastByte = (byte)((1 << (bits % 7)) - 1);
        ulong output = 0;
        for (int i = 0; i < maxBytes; i++)
        {
            byte val = ReadByte();
            output |= (ulong)(val & 0x7F) << (7 * i);
            if ((val & 0x80) == 0)
            {
                if (i == maxBytes - 1 && val > maxOfLastByte) throw Tetra3Exception.Postcard(Postcard.BadVarint);
                return output;
            }
        }
        throw Tetra3Exception.Postcard(Postcard.BadVarint);
    }

    private static Tetra3Exception End() => Tetra3Exception.Postcard(Postcard.UnexpectedEnd);
}
