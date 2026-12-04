using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Format;

/// <summary>
/// The subset of the postcard 1.x wire format that the T3DB v2 database file (and the camera-model
/// file) uses, for import and export only (the memory-mapped T3M format has its own reader).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><see cref="ushort"/>, <see cref="uint"/>, <see cref="ulong"/> and lengths: unsigned LEB128
/// varints (low group first, high bit = continue). A decoder takes at most 3/5/10 bytes and rejects
/// a final byte carrying bits past the type's width; non-minimal encodings are accepted.</item>
/// <item><see cref="long"/>: zigzag, then a <see cref="ulong"/> varint.</item>
/// <item><see cref="float"/> / <see cref="double"/>: four / eight raw little-endian bytes. <see cref="bool"/>: one byte, 0 or 1.</item>
/// <item>A tagged union: the variant index as a <see cref="uint"/> varint, then the variant's fields.</item>
/// <item>A sequence or byte string: a varint length, then the elements (bytes raw).</item>
/// <item>Records, tuples and fixed-size arrays: their fields in order, no framing.</item>
/// </list>
/// Bytes left after the value are ignored.
/// </remarks>
internal static class Postcard
{
    /// <summary>Error text for input that ends inside a value (the same text tetra3rs reports).</summary>
    public const string UnexpectedEnd = "Hit the end of buffer, expected more data";

    /// <summary>Error text for a varint longer than its type allows (the same text tetra3rs reports).</summary>
    public const string BadVarint = "Found a varint that didn't terminate. Is the usize too big for this platform?";

    /// <summary>Error text for a bool byte other than 0 or 1 (the same text tetra3rs reports).</summary>
    public const string BadBool = "Found a bool that wasn't 0 or 1";

    /// <summary>
    /// Error text for a value that decodes but is invalid (an unknown variant, an inconsistent
    /// pattern table). It carries no detail, so it is the same text tetra3rs reports.
    /// </summary>
    public const string CustomError = "Serde Deserialization Error";

    /// <summary>Encoded length of <paramref name="value"/> as a minimal varint.</summary>
    public static int VarintLength(ulong value)
    {
        int n = 1;
        while (value >= 0x80)
        {
            value >>= 7;
            n++;
        }
        return n;
    }

    /// <summary>Zigzag encoding of a <see cref="long"/>: <c>(n &lt;&lt; 1) ^ (n &gt;&gt; 63)</c>.</summary>
    public static ulong ZigZag(long n) => unchecked((ulong)((n << 1) ^ (n >> 63)));

    /// <summary>Inverse of <see cref="ZigZag"/>.</summary>
    public static long UnZigZag(ulong n) => unchecked((long)(n >> 1) ^ -(long)(n & 1));
}
