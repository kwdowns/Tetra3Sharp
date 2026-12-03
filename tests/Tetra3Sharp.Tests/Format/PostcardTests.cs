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
        w.WriteU64(value);
        Assert.Equal(expected, w.ToArray());
        Assert.Equal(expected.Length, Postcard.VarintLength(value));
        var r = new PostcardReader(expected);
        Assert.Equal(value, r.ReadU64());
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
        w.WriteI64(n);
        var r = new PostcardReader(w.ToArray());
        Assert.Equal(n, r.ReadI64());
    }

    [Fact]
    public void VarintsRejectOverflowingLastByteAndOverlongRuns()
    {
        // u32::MAX is FF FF FF FF 0F; a fifth byte above 0x0F carries bits past 32.
        Assert.Equal(uint.MaxValue, ReadU32([0xFF, 0xFF, 0xFF, 0xFF, 0x0F]));
        AssertPostcardError(Postcard.BadVarint, () => ReadU32([0xFF, 0xFF, 0xFF, 0xFF, 0x10]));
        AssertPostcardError(Postcard.BadVarint, () => ReadU32([0x80, 0x80, 0x80, 0x80, 0x80, 0x00]));
        // u16: three bytes, the last at most 0x03.
        Assert.Equal(ushort.MaxValue, ReadU16([0xFF, 0xFF, 0x03]));
        AssertPostcardError(Postcard.BadVarint, () => ReadU16([0xFF, 0xFF, 0x04]));
        // u64: ten bytes, the last at most 0x01.
        AssertPostcardError(Postcard.BadVarint, () => ReadU64([0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x02]));
        // Non-minimal encodings decode, as in postcard.
        Assert.Equal(1u, ReadU32([0x81, 0x00]));
    }

    [Fact]
    public void EndOfBufferIsAnError()
    {
        AssertPostcardError(Postcard.UnexpectedEnd, () => new PostcardReader([]).ReadU8());
        AssertPostcardError(Postcard.UnexpectedEnd, () => ReadU32([0x80]));
        AssertPostcardError(Postcard.UnexpectedEnd, () => new PostcardReader([0, 0, 0]).ReadF32());
        AssertPostcardError(Postcard.UnexpectedEnd, () => new PostcardReader([0x05, 1, 2, 3, 4]).ReadBytes().Length);
    }

    [Fact]
    public void SeqLengthIsBoundedByRemainingBytes()
    {
        // A claimed 2^40-element sequence is reported as over-long (-1) before anything is allocated.
        var w = new PostcardWriter();
        w.WriteU64(1UL << 40);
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
        w.WriteU8(7);
        w.WriteBytes([1, 2, 3]);
        w.WriteF32(1.5f);
        byte[] bytes = w.ToArray();
        Assert.Equal(new byte[] { 7, 3, 1, 2, 3, 0, 0, 0xC0, 0x3F }, bytes);
        var r = new PostcardReader(bytes);
        Assert.Equal(7, r.ReadU8());
        Assert.Equal(new byte[] { 1, 2, 3 }, r.ReadBytes(out int offset).ToArray());
        Assert.Equal(2, offset);
        Assert.Equal(1.5f, r.ReadF32());
    }

    private static ushort ReadU16(byte[] b) => new PostcardReader(b).ReadU16();

    private static uint ReadU32(byte[] b) => new PostcardReader(b).ReadU32();

    private static ulong ReadU64(byte[] b) => new PostcardReader(b).ReadU64();

    private static int SeqLen(byte[] bytes, int minElementBytes) => new PostcardReader(bytes).ReadSeqLength(minElementBytes);

    private static void AssertPostcardError<T>(string message, Func<T> action)
    {
        var ex = Assert.Throws<PlateSolveException>(() => action());
        Assert.Equal(PlateSolveErrorKind.Postcard, ex.Kind);
        Assert.Equal(message, ex.Detail);
    }
}
