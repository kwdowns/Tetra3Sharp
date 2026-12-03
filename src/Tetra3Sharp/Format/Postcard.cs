// Ported to C# from postcard 1.1.3 (src/de/deserializer.rs, src/varint.rs, src/error.rs), MIT OR Apache-2.0; modified by Kyle Downs, 2026.
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Format;

/// <summary>
/// The subset of the postcard 1.x wire format that tetra3's T3DB v2 file uses, for import and export
/// only (the memory-mapped T3M format has its own reader).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>u16</c>/<c>u32</c>/<c>u64</c>/<c>usize</c>: unsigned LEB128 varints (low group first, high
/// bit = continue). A decoder takes at most 3/5/10 bytes and rejects a final byte carrying bits past
/// the type's width, as postcard does; non-minimal encodings are accepted.</item>
/// <item><c>i64</c>: zigzag, then a <c>u64</c> varint.</item>
/// <item><c>f32</c> / <c>f64</c>: four / eight raw little-endian bytes. <c>bool</c>: one byte, 0 or 1.</item>
/// <item>An enum: the variant index as a <c>u32</c> varint, then the variant's fields.</item>
/// <item>A sequence or byte string: a <c>usize</c> varint length, then the elements (bytes raw).</item>
/// <item>Structs, tuples and fixed arrays: their fields in order, no framing.</item>
/// </list>
/// Postcard's <c>from_bytes</c> ignores bytes left after the value, and so does this reader.
/// </remarks>
internal static class Postcard
{
    /// <summary>postcard <c>Error::DeserializeUnexpectedEnd</c> display text.</summary>
    public const string UnexpectedEnd = "Hit the end of buffer, expected more data";

    /// <summary>postcard <c>Error::DeserializeBadVarint</c> display text.</summary>
    public const string BadVarint = "Found a varint that didn't terminate. Is the usize too big for this platform?";

    /// <summary>postcard <c>Error::DeserializeBadBool</c> display text.</summary>
    public const string BadBool = "Found a bool that wasn't 0 or 1";

    /// <summary>postcard <c>Error::SerdeDeCustom</c> display text (postcard drops the custom message).</summary>
    public const string SerdeDeCustom = "Serde Deserialization Error";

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

    /// <summary>Zigzag encoding of an <c>i64</c>: <c>(n &lt;&lt; 1) ^ (n &gt;&gt; 63)</c>.</summary>
    public static ulong ZigZag(long n) => unchecked((ulong)((n << 1) ^ (n >> 63)));

    /// <summary>Inverse of <see cref="ZigZag"/>.</summary>
    public static long UnZigZag(ulong n) => unchecked((long)(n >> 1) ^ -(long)(n & 1));
}
