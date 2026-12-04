using Tetra3Sharp.Format;
using Xunit;

namespace Tetra3Sharp.Tests.Format;

public class PostcardTests
{
    [Theory]
    [InlineData(0UL, new byte[] { 0x00 })]
    [InlineData(127UL, new byte[] { 0x7F })]
    [InlineData(128UL, new byte[] { 0x80, 0x01 })]
    [InlineData(300UL, new byte[] { 0xAC, 0x02 })]
    [InlineData(ulong.MaxValue, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01 })]
    public void U64VarintEncodingAndDecoding(ulong value, byte[] expected)
    {
        var w = new PostcardWriter();
        w.WriteUInt64(value);
        Assert.Equal(expected, w.ToArray());
        Assert.Equal(expected.Length, Postcard.VarintLength(value));
        var r = new PostcardReader(expected);
        Assert.Equal(value, r.ReadUInt64());
        Assert.Equal(0, r.Remaining);
    }

    [Theory]
    [InlineData(0L, 0UL)]
    [InlineData(-1L, 1UL)]
    [InlineData(1L, 2UL)]
    [InlineData(-2L, 3UL)]
    [InlineData(long.MaxValue, ulong.MaxValue - 1)]
    [InlineData(long.MinValue, ulong.MaxValue)]
    public void ZigZagMatchesPostcard(long n, ulong z)
    {
        Assert.Equal(z, Postcard.ZigZag(n));
        Assert.Equal(n, Postcard.UnZigZag(z));
        var w = new PostcardWriter();
        w.WriteInt64(n);
        var r = new PostcardReader(w.ToArray());
        Assert.Equal(n, r.ReadInt64());
    }

    [Fact]
    public void VarintsRejectOverflowingLastByteAndOverlongRuns()
    {
        // uint.MaxValue is FF FF FF FF 0F; a fifth byte above 0x0F carries bits past 32.
        Assert.Equal(uint.MaxValue, ReadUInt32([0xFF, 0xFF, 0xFF, 0xFF, 0x0F]));
        AssertPostcardError(Postcard.BadVarint, () => ReadUInt32([0xFF, 0xFF, 0xFF, 0xFF, 0x10]));
        AssertPostcardError(Postcard.BadVarint, () => ReadUInt32([0x80, 0x80, 0x80, 0x80, 0x80, 0x00]));
        // ushort: three bytes, the last at most 0x03.
        Assert.Equal(ushort.MaxValue, ReadUInt16([0xFF, 0xFF, 0x03]));
        AssertPostcardError(Postcard.BadVarint, () => ReadUInt16([0xFF, 0xFF, 0x04]));
        // ulong: ten bytes, the last at most 0x01.
        AssertPostcardError(Postcard.BadVarint, () => ReadUInt64([0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x02]));
        // Non-minimal encodings decode, as in postcard.
        Assert.Equal(1u, ReadUInt32([0x81, 0x00]));
    }

    [Fact]
    public void EndOfBufferIsAnError()
    {
        AssertPostcardError(Postcard.UnexpectedEnd, () => new PostcardReader([]).ReadByte());
        AssertPostcardError(Postcard.UnexpectedEnd, () => ReadUInt32([0x80]));
        AssertPostcardError(Postcard.UnexpectedEnd, () => new PostcardReader([0, 0, 0]).ReadSingle());
        AssertPostcardError(Postcard.UnexpectedEnd, () => new PostcardReader([0x05, 1, 2, 3, 4]).ReadBytes().Length);
    }

    [Fact]
    public void SeqLengthIsBoundedByRemainingBytes()
    {
        // A claimed 2^40-element sequence is reported as over-long (-1) before anything is allocated.
        var w = new PostcardWriter();
        w.WriteUInt64(1UL << 40);
        w.WriteRaw(new byte[100]);
        byte[] bytes = w.ToArray();
        Assert.Equal(-1, SeqLen(bytes, 1));
        // 100 bytes left: 8 elements of at least 12 bytes fit, 9 do not.
        Assert.Equal(8, SeqLen([0x08, .. new byte[100]], 12));
        Assert.Equal(-1, SeqLen([0x09, .. new byte[100]], 12));
    }

    [Fact]
    public void BytesAreBorrowedWithTheirOffset()
    {
        var w = new PostcardWriter();
        w.WriteByte(7);
        w.WriteBytes([1, 2, 3]);
        w.WriteSingle(1.5f);
        byte[] bytes = w.ToArray();
        Assert.Equal(new byte[] { 7, 3, 1, 2, 3, 0, 0, 0xC0, 0x3F }, bytes);
        var r = new PostcardReader(bytes);
        Assert.Equal(7, r.ReadByte());
        Assert.Equal(new byte[] { 1, 2, 3 }, r.ReadBytes(out int offset).ToArray());
        Assert.Equal(2, offset);
        Assert.Equal(1.5f, r.ReadSingle());
    }

    private static ushort ReadUInt16(byte[] b) => new PostcardReader(b).ReadUInt16();

    private static uint ReadUInt32(byte[] b) => new PostcardReader(b).ReadUInt32();

    private static ulong ReadUInt64(byte[] b) => new PostcardReader(b).ReadUInt64();

    private static int SeqLen(byte[] bytes, int minElementBytes) => new PostcardReader(bytes).ReadSeqLength(minElementBytes);

    private static void AssertPostcardError<T>(string message, Func<T> action)
    {
        var ex = Assert.Throws<Tetra3Exception>(() => action());
        Assert.Equal(Tetra3ErrorKind.Postcard, ex.Kind);
        Assert.Equal(message, ex.Detail);
    }
}
