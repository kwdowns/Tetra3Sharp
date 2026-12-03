using Tetra3Sharp.Catalogs;
using Xunit;

namespace Tetra3Sharp.Tests;

/// <summary>
/// Every file-system failure of the loaders and savers is <c>Error::Io</c>, as Rust's <c>std::fs</c>
/// reports it: a directory path, an empty path, a missing file.
/// </summary>
public sealed class FileErrorTests
{
    public static TheoryData<string> BadPaths => new() { "", Path.GetTempPath(), Path.Combine(Path.GetTempPath(), "tetra3sharp-missing-" + Guid.NewGuid().ToString("N")) };

    [Theory]
    [MemberData(nameof(BadPaths))]
    public void LoadersReportIo(string path)
    {
        Assert.Equal(Tetra3ErrorKind.Io, Assert.Throws<Tetra3Exception>(() => SolverDatabase.LoadFromFile(path)).Kind);
        Assert.Equal(Tetra3ErrorKind.Io, Assert.Throws<Tetra3Exception>(() => HipparcosCatalog.LoadHipparcosCatalog(path)).Kind);
        Assert.Equal(Tetra3ErrorKind.Io, Assert.Throws<Tetra3Exception>(() => GaiaCatalog.LoadGaiaBinary(path)).Kind);
    }

    [Fact]
    public void RustNaNSignBits()
    {
        Assert.True(RustParse.TryParseF64("nan", out double d));
        Assert.Equal(0x7FF8_0000_0000_0000L, BitConverter.DoubleToInt64Bits(d));
        Assert.True(RustParse.TryParseF64("-NaN", out d));
        Assert.Equal(unchecked((long)0xFFF8_0000_0000_0000UL), BitConverter.DoubleToInt64Bits(d));
        Assert.True(RustParse.TryParseF32("NAN", out float f));
        Assert.Equal(0x7FC0_0000, BitConverter.SingleToInt32Bits(f));
        Assert.True(RustParse.TryParseF32("-nan", out f));
        Assert.Equal(unchecked((int)0xFFC0_0000U), BitConverter.SingleToInt32Bits(f));
    }
}
