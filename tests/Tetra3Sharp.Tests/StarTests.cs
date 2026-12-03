using System.Text.Json;
using Tetra3Sharp.Catalogs;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests;

public class StarTests
{
    // Gate: star_from_gaia against Oracle/gaia_stars.json, bit for bit, on
    // every row of both samples. Rows store the file's f64 degrees; the loader narrows them to
    // f32 (gaia.rs `ra as f32`) before star_from_gaia widens them back.
    [Fact]
    public void FromGaia_MatchesGoldenBitForBit()
    {
        using JsonDocument doc = OracleData.Load("gaia_stars.json");
        JsonElement root = doc.RootElement;
        Assert.Equal("gaia_stars/1", root.GetProperty("schema").GetString());
        double epoch = root.GetProperty("epoch_year").GetDouble();

        int rows = 0;
        int poles = 0;
        var mismatches = new List<string>();
        foreach (string sample in new[] { "first", "spaced" })
        {
            foreach (JsonElement r in root.GetProperty(sample).EnumerateArray())
            {
                long id = r[1].GetInt64();
                double raDeg = OracleData.F64(r[2].GetString()!);
                double decDeg = OracleData.F64(r[3].GetString()!);
                uint magBits = OracleData.F32Bits(r[4].GetString()!);
                float pmra = OracleData.F32(r[5].GetString()!);
                float pmdec = OracleData.F32(r[6].GetString()!);
                uint wantRa = OracleData.F32Bits(r[7].GetString()!);
                uint wantDec = OracleData.F32Bits(r[8].GetString()!);
                bool pole = r[9].GetInt32() != 0;

                var g = new GaiaStar(id, (float)raDeg, (float)decDeg, BitConverter.UInt32BitsToSingle(magBits), pmra, pmdec);
                CatalogStar s = StarConversions.FromGaia(g, epoch);

                // Pole branch as star.rs decides it: |cos dec| > 0.05 applies proper motion.
                bool ourPole = !(Math.Abs(Math.Cos(Tetra3Sharp.Numerics.RustMath.ToRadians((double)g.DecDeg))) > 0.05);
                Assert.Equal(pole, ourPole);
                if (pole)
                {
                    poles++;
                }

                uint gotRa = BitConverter.SingleToUInt32Bits(s.RaRad);
                uint gotDec = BitConverter.SingleToUInt32Bits(s.DecRad);
                if (s.Id != id || BitConverter.SingleToUInt32Bits(s.Mag) != magBits || gotRa != wantRa || gotDec != wantDec)
                {
                    mismatches.Add($"{sample}[{r[0].GetInt64()}] id {id}: ra {gotRa:x8} want {wantRa:x8}, dec {gotDec:x8} want {wantDec:x8}");
                }

                rows++;
            }
        }

        Assert.Equal(4000, rows);
        Assert.Equal(root.GetProperty("pole_branch_rows").GetInt32(), poles);
        Assert.True(poles > 0, "golden exercises the pole branch");
        Assert.True(mismatches.Count == 0, $"{mismatches.Count} mismatches:\n" + string.Join('\n', mismatches.Take(20)));
    }

    [Fact]
    public void FromGaia_NoEpochKeepsJ2016Position()
    {
        var g = new GaiaStar(-42, 123.25f, -33.5f, 4.5f, 1000f, -2000f);
        CatalogStar s = StarConversions.FromGaia(g, null);
        Assert.Equal(-42, s.Id);
        Assert.Equal((float)(123.25 * (Math.PI / 180.0)), s.RaRad);
        Assert.Equal((float)(-33.5 * (Math.PI / 180.0)), s.DecRad);
        Assert.Equal(4.5f, s.Mag);
    }

    [Fact]
    public void FromGaia_PoleSkipsProperMotion()
    {
        // cos(88°) ≈ 0.035 ≤ 0.05: proper motion is ignored even with a large pm and dt.
        var g = new GaiaStar(7, 10f, 88f, 1f, 5e5f, 5e5f);
        CatalogStar withEpoch = StarConversions.FromGaia(g, 2100.0);
        CatalogStar noEpoch = StarConversions.FromGaia(g, null);
        Assert.Equal(noEpoch.RaRad, withEpoch.RaRad);
        Assert.Equal(noEpoch.DecRad, withEpoch.DecRad);
    }

    [Fact]
    public void UVec_IsRadecToUvec()
    {
        var s = new CatalogStar(1, 0.7f, -0.3f, 5f);
        var u = s.UVec();
        Assert.Equal(MathF.Cos(-0.3f) * MathF.Cos(0.7f), u.X);
        Assert.Equal(MathF.Cos(-0.3f) * MathF.Sin(0.7f), u.Y);
        Assert.Equal(MathF.Sin(-0.3f), u.Z);

        var x = new CatalogStar(2, 0f, 0f, 0f).UVec();
        Assert.Equal((1f, 0f, 0f), (x.X, x.Y, x.Z));
    }

    [Fact]
    public void Equality_IsPartialEq()
    {
        Assert.Equal(new CatalogStar(1, 0f, 1f, 2f), new CatalogStar(1, -0f, 1f, 2f));
        Assert.NotEqual(new CatalogStar(1, float.NaN, 1f, 2f), new CatalogStar(1, float.NaN, 1f, 2f));
        Assert.True(new CatalogStar(1, 0f, 1f, 2f) != new CatalogStar(2, 0f, 1f, 2f));
    }
}
