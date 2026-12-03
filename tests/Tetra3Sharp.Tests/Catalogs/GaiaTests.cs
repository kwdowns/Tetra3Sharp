using System.Buffers.Binary;
using Tetra3Sharp.Catalogs;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Catalogs;

public sealed class GaiaTests : IDisposable
{
    private static readonly Rec[] Two =
    [
        new(-11767, 37.954560670, 89.264109347, 1.97f, 44.48f, -11.85f),
        new(4_295_806_720, 359.9999999, -45.123456789, 9.5f, 0f, 0f),
    ];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tetra3sharp-gaia-" + Guid.NewGuid().ToString("N"));

    public GaiaTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private readonly record struct Rec(long Id, double Ra, double Dec, float Mag, float Pmra, float Pmdec);

    private string Write(string name, ReadOnlySpan<byte> magic, uint version, ulong numStars, Rec[] recs, int trailing = 0)
    {
        var bytes = new byte[16 + (36 * recs.Length) + trailing];
        magic.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), version);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(8), numStars);
        for (int i = 0; i < recs.Length; i++)
        {
            Span<byte> r = bytes.AsSpan(16 + (36 * i), 36);
            BinaryPrimitives.WriteInt64LittleEndian(r, recs[i].Id);
            BinaryPrimitives.WriteDoubleLittleEndian(r[8..], recs[i].Ra);
            BinaryPrimitives.WriteDoubleLittleEndian(r[16..], recs[i].Dec);
            BinaryPrimitives.WriteSingleLittleEndian(r[24..], recs[i].Mag);
            BinaryPrimitives.WriteSingleLittleEndian(r[28..], recs[i].Pmra);
            BinaryPrimitives.WriteSingleLittleEndian(r[32..], recs[i].Pmdec);
        }
        for (int i = 0; i < trailing; i++) bytes[^(i + 1)] = 0xAB;
        string p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, bytes);
        return p;
    }

    [Fact]
    public void Load_ReadsRecordsAndNarrowsToF32()
    {
        string p = Write("ok.bin", "GDR3"u8, 1, 2, Two);
        GaiaStar[] s = GaiaCatalog.LoadGaiaBinary(p, out GaiaLoadInfo info);
        Assert.Equal(2, s.Length);
        Assert.Equal(new GaiaLoadInfo(2, 0, 0), info);
        Assert.Equal(-11767, s[0].SourceId);
        Assert.Equal((float)37.954560670, s[0].RaDeg);
        Assert.Equal((float)89.264109347, s[0].DecDeg);
        Assert.Equal(1.97f, s[0].PhotGMeanMag);
        Assert.Equal(44.48f, s[0].Pmra);
        Assert.Equal(-11.85f, s[0].Pmdec);
        Assert.Equal(4_295_806_720, s[1].SourceId);
        Assert.Equal((float)359.9999999, s[1].RaDeg);
    }

    [Fact]
    public void Load_IgnoresTrailingBytes()
    {
        string p = Write("trail.bin", "GDR3"u8, 1, 2, Two, trailing: 5);
        GaiaStar[] s = GaiaCatalog.LoadGaiaBinary(p, out GaiaLoadInfo info);
        Assert.Equal(2, s.Length);
        Assert.Equal(5UL, info.TrailingBytes);
    }

    [Fact]
    public void Load_HeaderClaimingFewerStarsReadsOnlyThose()
    {
        string p = Write("fewer.bin", "GDR3"u8, 1, 1, Two);
        GaiaStar[] s = GaiaCatalog.LoadGaiaBinary(p, out GaiaLoadInfo info);
        Assert.Single(s);
        Assert.Equal(36UL, info.TrailingBytes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Load_SkipsNonFiniteRecords(int field)
    {
        Rec bad = field switch
        {
            0 => new(7, double.NaN, 0, 5f, 0f, 0f),
            1 => new(7, 0, double.PositiveInfinity, 5f, 0f, 0f),
            2 => new(7, 0, 0, float.NaN, 0f, 0f),
            3 => new(7, 0, 0, 5f, float.NegativeInfinity, 0f),
            _ => new(7, 0, 0, 5f, 0f, float.NaN),
        };
        string p = Write("nan.bin", "GDR3"u8, 1, 3, [Two[0], bad, Two[1]]);
        GaiaStar[] s = GaiaCatalog.LoadGaiaBinary(p, out GaiaLoadInfo info);
        Assert.Equal(2, s.Length);
        Assert.Equal(1, info.NonFiniteSkipped);
        Assert.Equal(-11767, s[0].SourceId);
        Assert.Equal(4_295_806_720, s[1].SourceId);
    }

    [Fact]
    public void Load_RejectsBadMagic()
    {
        string p = Write("magic.bin", "GDR2"u8, 1, 0, []);
        var e = Assert.Throws<PlateSolveException>(() => GaiaCatalog.LoadGaiaBinary(p));
        Assert.Equal(PlateSolveErrorKind.InvalidCatalog, e.Kind);
        Assert.Equal("invalid catalog: Gaia binary: expected magic 'GDR3'", e.Message);
    }

    [Fact]
    public void Load_RejectsBadVersion()
    {
        string p = Write("ver.bin", "GDR3"u8, 2, 0, []);
        var e = Assert.Throws<PlateSolveException>(() => GaiaCatalog.LoadGaiaBinary(p));
        Assert.Equal("Gaia binary: unsupported version 2, expected 1", e.Detail);
    }

    [Fact]
    public void Load_RejectsTruncatedStarBlock()
    {
        string p = Write("short.bin", "GDR3"u8, 1, 3, Two);
        var e = Assert.Throws<PlateSolveException>(() => GaiaCatalog.LoadGaiaBinary(p));
        Assert.Equal(PlateSolveErrorKind.InvalidCatalog, e.Kind);
        Assert.Equal("Gaia binary: header claims 3 stars (108 bytes) but file has only 72 data bytes", e.Detail);
    }

    [Fact]
    public void Load_RejectsHugeOrOverflowingCount()
    {
        string huge = Write("huge.bin", "GDR3"u8, 1, 1UL << 40, Two);
        Assert.StartsWith(
            "Gaia binary: header claims 1099511627776 stars",
            Assert.Throws<PlateSolveException>(() => GaiaCatalog.LoadGaiaBinary(huge)).Detail);

        string ovf = Write("ovf.bin", "GDR3"u8, 1, ulong.MaxValue / 8, Two);
        Assert.Equal(
            "Gaia binary: num_stars * record_size overflows",
            Assert.Throws<PlateSolveException>(() => GaiaCatalog.LoadGaiaBinary(ovf)).Detail);
    }

    [Fact]
    public void Load_ShortHeaderOrMissingFileIsIo()
    {
        string p = Path.Combine(_dir, "tiny.bin");
        File.WriteAllBytes(p, "GDR3"u8.ToArray());
        Assert.Equal(PlateSolveErrorKind.Io, Assert.Throws<PlateSolveException>(() => GaiaCatalog.LoadGaiaBinary(p)).Kind);
        Assert.Equal(
            PlateSolveErrorKind.Io,
            Assert.Throws<PlateSolveException>(() => GaiaCatalog.LoadGaiaBinary(Path.Combine(_dir, "absent.bin"))).Kind);
    }

    [Fact]
    public void Load_PinnedFile()
    {
        string p = PinnedData.RequireGaia();
        GaiaStar[] s = GaiaCatalog.LoadGaiaBinary(p, out GaiaLoadInfo info);
        Assert.Equal((ulong)PinnedData.GaiaRecords, info.NumRecords);
        Assert.Equal(0UL, info.TrailingBytes);
        Assert.Equal(PinnedData.GaiaRecords - info.NonFiniteSkipped, s.Length);
    }
}
