using Tetra3Sharp.LinearAlgebra;
using Xunit;

namespace Tetra3Sharp.Tests.Fixtures;

// Expected values from a Python transcription of tests/common/mod.rs (xorshift64*) and of the
// splitmix64 hashes in src/centroid_extraction/mod.rs, computed with exact integer arithmetic.
public class RngTests
{
    [Fact]
    public void NextU64_Seed1_First16()
    {
        ulong[] expected =
        [
            0x47E4CE4B896CDD1DUL, 0xABCFA6A8E079651DUL, 0xB9D10D8FEB731F57UL, 0x4DB418A0BB1B019DUL,
            0x0E6199B04D5AA600UL, 0xC8674BCB42E3AAD9UL, 0xD052B2D8D46E7181UL, 0xAC718CF8CE31398DUL,
            0x56B2B122E9483038UL, 0xBFFAB238424D3A95UL, 0x7FB338715EBC2CDEUL, 0x2D53666F8CDBBA9CUL,
            0x27A6C0F14FD15210UL, 0xBC752DF0C2A59AFFUL, 0xDFF1C948EC621E61UL, 0xA1E939FB928E0E31UL,
        ];
        var rng = new Rng(1);
        foreach (ulong e in expected) Assert.Equal(e, rng.NextU64());
    }

    [Fact]
    public void NextU64_Seed42_First16()
    {
        ulong[] expected =
        [
            0x56CE4AB7719BA3A0UL, 0xC841EB53EBBB2DDAUL, 0xCA466BE0C9980276UL, 0xF1ACC7334A7B70DFUL,
            0xC3AF4DD7FB900A06UL, 0xD5F30C2206DFCEA3UL, 0x3447BE26F68E2C72UL, 0x70977E1B66B10E4FUL,
            0x4D8FFB65F9EB6E50UL, 0xAC515DB7BDDB6A46UL, 0x6CB5DB471396786DUL, 0x57140032C6FCC2ABUL,
            0xE022D8E19EF55616UL, 0x303E7D218FD98E21UL, 0x12E051DE6F1D6D36UL, 0x9CCD75C4201E9984UL,
        ];
        var rng = new Rng(42);
        foreach (ulong e in expected) Assert.Equal(e, rng.NextU64());
    }

    [Fact]
    public void NextU64_GoldenSeed_First16()
    {
        // The seed of examples/profile_solve.rs and of starcatalog.rs's polar cone test.
        ulong[] expected =
        [
            0x0D83B3E29A21487AUL, 0x54C44C79F1FE9D67UL, 0xA845F342007A0E78UL, 0x7D6E0B878A794779UL,
            0x90D8D6E5A10DD485UL, 0x9DE6CF0F6D5A586EUL, 0xD566404840A2AB9DUL, 0x674BFECE098C4828UL,
            0x87D6E3D2AFC200ACUL, 0xD2F57AC518CBB99DUL, 0x002A74B4AEB82DB2UL, 0xBC858F30D87296D1UL,
            0x26D141D7B47A58A8UL, 0xEC0202237FAA74FDUL, 0x13404CD3E565DFA1UL, 0x54B07C175848B28DUL,
        ];
        var rng = new Rng(0x9E37_79B9_7F4A_7C15UL);
        foreach (ulong e in expected) Assert.Equal(e, rng.NextU64());
    }

    [Theory]
    [InlineData(1UL, new uint[] { 0x3E8FC99C, 0x3F2BCFA6, 0x3F39D10D, 0x3E9B6830 })]
    [InlineData(42UL, new uint[] { 0x3EAD9C94, 0x3F4841EB, 0x3F4A466B, 0x3F71ACC7 })]
    [InlineData(0x9E3779B97F4A7C15UL, new uint[] { 0x3D583B30, 0x3EA98898, 0x3F2845F3, 0x3EFADC16 })]
    public void Unit_Bits(ulong seed, uint[] expected)
    {
        var rng = new Rng(seed);
        foreach (uint e in expected) Assert.Equal(e, BitConverter.SingleToUInt32Bits(rng.Unit()));
    }

    [Theory]
    [InlineData(1UL, new ulong[] { 0x3FD1F93392E25B36, 0x3FE579F4D51C0F2C, 0x3FE73A21B1FD6E63, 0x3FD36D06282EC6C0 })]
    [InlineData(42UL, new ulong[] { 0x3FD5B392ADDC66E8, 0x3FE9083D6A7D7765, 0x3FE948CD7C193300, 0x3FEE3598E6694F6E })]
    [InlineData(0x9E3779B97F4A7C15UL, new ulong[] { 0x3FAB0767C5344290, 0x3FD531131E7C7FA6, 0x3FE508BE68400F41, 0x3FDF5B82E1E29E50 })]
    public void UnitDouble_Bits(ulong seed, ulong[] expected)
    {
        var rng = new Rng(seed);
        foreach (ulong e in expected) Assert.Equal(e, BitConverter.DoubleToUInt64Bits(rng.UnitF64()));
    }

    [Fact]
    public void Gauss_Seed42_MatchesBoxMuller()
    {
        // libm-dependent (ln, sqrt, cos in f64, then rounded to f32); computed with CPython on the same machine.
        uint[] expected = [0x3E9791A4, 0x3F24F5F5, 0x3EC08D00, 0xBFD4082D];
        var rng = new Rng(42);
        foreach (uint e in expected) Assert.Equal(e, BitConverter.SingleToUInt32Bits(rng.Gauss()));
    }

    [Fact]
    public void Direction_IsUnitAndUniformish()
    {
        var rng = new Rng(5);
        double sx = 0, sy = 0, sz = 0;
        const int n = 20000;
        for (int i = 0; i < n; i++)
        {
            var d = rng.Direction();
            Assert.InRange(MathF.Abs(d.Norm() - 1f), 0f, 2e-7f);
            sx += d.X;
            sy += d.Y;
            sz += d.Z;
        }
        Assert.InRange(Math.Abs(sx / n), 0, 0.02);
        Assert.InRange(Math.Abs(sy / n), 0, 0.02);
        Assert.InRange(Math.Abs(sz / n), 0, 0.02);
    }

    [Fact]
    public void SplitMix64_BothVariants()
    {
        ulong[] full =
        [
            0xE220A8397B1DCDAFUL, 0xE4D971771B652C20UL, 0x975835DE1C9756CEUL, 0x910A2DEC89025CC1UL,
            0xC164BB7B2B9B3E3AUL, 0x16B1CBA95FC60262UL, 0xF3203E9039F4A821UL, 0xF75F04CBB5A1A1DDUL,
        ];
        ulong[] noFinal =
        [
            0xE220A838BF5C9DDEUL, 0xE4D97176D2D7CECDUL, 0x975835DF32273D70UL, 0x910A2DEDAB16071AUL,
            0xC164BB7AA95248CFUL, 0x16B1CBA972A59530UL, 0xF3203E91DFB4D502UL, 0xF75F04CA5B1FA849UL,
        ];
        for (ulong i = 0; i < 8; i++)
        {
            Assert.Equal(full[i], SplitMix64.Hash(i));
            Assert.Equal(noFinal[i], SplitMix64.HashNoFinalShift(i));
        }
        float dither = SplitMix64.Dither(0);
        Assert.Equal(((float)(full[0] >> 40) / 16_777_216.0f) - 0.5f, dither);
        Assert.InRange(dither, -0.5f, 0.5f);
    }

    [Fact]
    public void SyntheticSky_RotationAndPixelScale()
    {
        Float3x3 r = SyntheticSky.RotationFromRaDecRoll(0f, 0f, 0f);
        // Boresight +X (ICRS) maps to camera +Z; camera +X = north × boresight = +Y (ICRS).
        Assert.InRange(MathF.Abs(r.M20 - 1f), 0f, 1e-7f);
        Assert.InRange(MathF.Abs(r.M01 - 1f), 0f, 1e-7f);
        Assert.InRange(MathF.Abs(r.Det() - 1f), 0f, 1e-6f);

        Float3x3 pole = SyntheticSky.RotationFromRaDecRoll(0f, MathF.PI / 2f, 0.3f);
        Assert.InRange(MathF.Abs(pole.Det() - 1f), 0f, 1e-5f);

        float ps = SyntheticSky.PixelScale(0.1f, 1000);
        Assert.Equal(1f / (500f / MathF.Tan(0.05f)), ps);
    }
}
