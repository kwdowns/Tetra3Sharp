using System.Text;
using Tetra3Sharp.Catalogs;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Catalogs;

// The Hipparcos reader: the record cases of tetra3rs's own Hipparcos tests (loading the real
// hip2.dat is not tested), plus checks of the loader, the star conversion and database generation
// from Hipparcos against hand-derived values (the tetra3rs Python binding exposes no Hipparcos
// function to use as an oracle).
public sealed class HipparcosTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tetra3sharp-hip-" + Guid.NewGuid().ToString("N"));

    public HipparcosTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>
    /// One hip2.dat-style record: fields right-aligned in their byte columns (HIP 0..6, RA 15..28,
    /// Dec 29..42, pmRA 51..59, pmDE 60..68, Hp 129..136, B−V 152..158), the rest spaces, 276 bytes.
    /// </summary>
    internal static string Record(string hip, string ra, string dec, string pmRa, string pmDec, string hp, string bv, int length = 276)
    {
        char[] line = new string(' ', Math.Max(length, 158)).ToCharArray();
        Put(line, hip, 0, 6);
        Put(line, ra, 15, 28);
        Put(line, dec, 29, 42);
        Put(line, pmRa, 51, 59);
        Put(line, pmDec, 60, 68);
        Put(line, "0.0020", 137, 143); // e_Hpmag (not parsed)
        Put(line, hp, 129, 136);
        Put(line, bv, 152, 158);
        Put(line, "0.550", 165, 171); // V-I (not parsed)
        return new string(line, 0, length);
    }

    private static void Put(char[] line, string value, int start, int end)
    {
        Assert.True(value.Length <= end - start, $"'{value}' does not fit {start}..{end}");
        value.CopyTo(0, line, end - value.Length, value.Length);
    }

    private static readonly string StarA = Record("1", "0.0000159148", "0.0190163996", "-4.55", "-1.19", "9.2043", "0.482");
    private static readonly string StarB = Record("2", "1.2345678901", "1.5500000000", "100.00", "200.00", "5.5000", "1.000");
    private static readonly string StarC = Record("118322", "6.2831000000", "-0.7853981634", "1000.50", "-2000.25", "1.0000", "-0.200");

    private string WriteFile(string name, string text) => WriteFile(name, Encoding.UTF8.GetBytes(text));

    private string WriteFile(string name, byte[] bytes)
    {
        string p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, bytes);
        return p;
    }

    private static bool Parse(string line, out HipparcosStar star) =>
        HipparcosCatalog.TryParseRecord(Encoding.UTF8.GetBytes(line), out star);

    private static float Single(uint bits) => BitConverter.UInt32BitsToSingle(bits);

    // ── Record parsing ──

    [Fact]
    public void MultibyteUtf8LineIsSkipped()
    {
        // Regression: byte-range slicing must not split a multi-byte character straddling a
        // fixed-width column boundary (e.g. at byte 5).
        string line = "  12é" + new string(' ', 160); // 'é' spans bytes 4..6 — across the 0..6 boundary
        Assert.False(Parse(line, out _));

        // A fully multi-byte line long enough to pass the length gate.
        Assert.False(Parse(string.Concat(Enumerable.Repeat("é", 100)), out _));
    }

    // ── Ours ──

    [Fact]
    public void ParsesEachFieldFromItsColumns()
    {
        Assert.True(Parse(StarA, out HipparcosStar a));
        Assert.Equal(1u, a.Hip);
        Assert.Equal(0.0000159148, a.RaRad);
        Assert.Equal(0.0190163996, a.DecRad);
        Assert.Equal(-4.55, a.PmRa);
        Assert.Equal(-1.19, a.PmDec);
        Assert.Equal(9.2043f, a.Hpmag);
        Assert.Equal(0.482f, a.BV);

        Assert.True(Parse(StarC, out HipparcosStar c));
        Assert.Equal(118322u, c.Hip);
        Assert.Equal(6.2831, c.RaRad);
        Assert.Equal(-0.7853981634, c.DecRad);
        Assert.Equal(1000.5, c.PmRa);
        Assert.Equal(-2000.25, c.PmDec);
        Assert.Equal(1.0f, c.Hpmag);
        Assert.Equal(-0.2f, c.BV);
    }

    [Fact]
    public void LengthGateIs158Bytes()
    {
        string full = StarA;
        Assert.True(Parse(full[..158], out HipparcosStar s));
        Assert.Equal(0.482f, s.BV);
        Assert.False(Parse(full[..157], out _));
        Assert.False(Parse("", out _));
    }

    [Theory]
    [InlineData("+7", true)] // a leading '+' is accepted
    [InlineData("-7", false)] // ... but not '-'
    [InlineData("999999", true)]
    [InlineData("+00001", true)]
    [InlineData("1e3", false)]
    [InlineData("", false)] // blank column
    [InlineData("1 2", false)] // inner space survives the trim
    public void HipColumnParsesAsUnsignedInteger(string hip, bool ok)
    {
        string line = Record("1", "0.5", "0.5", "1", "1", "5", "0.5");
        line = new string(' ', 6 - hip.Length) + hip + line[6..];
        Assert.Equal(ok, Parse(line, out _));
    }

    [Theory]
    [InlineData("1.", true)]
    [InlineData(".5", true)]
    [InlineData("+1e-3", true)]
    [InlineData("INF", true)]
    [InlineData("-inf", true)]
    [InlineData("NaN", true)]
    [InlineData(".", false)]
    [InlineData("1e", false)]
    [InlineData("--1", false)]
    [InlineData("0x10", false)]
    [InlineData("1,5", false)]
    [InlineData("Infini", false)]
    public void FloatColumnsFollowTheStrictGrammar(string value, bool ok)
    {
        Assert.Equal(ok, Parse(Record("1", value, "0.5", "1", "1", "5", "0.5"), out _)); // double (RA)
        Assert.Equal(ok, Parse(Record("1", "0.5", "0.5", "1", "1", "5", value), out _)); // float (B−V)
    }

    [Fact]
    public void NumberParsersHandleEdgeCases()
    {
        Assert.True(CatalogNumberParser.TryParseUInt32("4294967295", out uint max));
        Assert.Equal(uint.MaxValue, max);
        Assert.False(CatalogNumberParser.TryParseUInt32("4294967296", out _)); // overflow
        Assert.False(CatalogNumberParser.TryParseUInt32("-0", out _));
        Assert.False(CatalogNumberParser.TryParseUInt32("+", out _));
        Assert.False(CatalogNumberParser.TryParseUInt32(" 1", out _)); // no implicit trim

        Assert.True(CatalogNumberParser.TryParseDouble("1e400", out double big));
        Assert.Equal(double.PositiveInfinity, big);
        Assert.True(CatalogNumberParser.TryParseSingle("3.4028236e38", out float f)); // rounds past float.MaxValue
        Assert.Equal(float.PositiveInfinity, f);
        Assert.True(CatalogNumberParser.TryParseSingle("0.1", out f));
        Assert.Equal(0x3dcccccdu, BitConverter.SingleToUInt32Bits(f)); // straight to float, not via double
        Assert.True(CatalogNumberParser.TryParseDouble("-0", out double negZero));
        Assert.True(double.IsNegative(negZero));
        Assert.True(CatalogNumberParser.TryParseDouble("-InFiNiTy", out double negInf));
        Assert.Equal(double.NegativeInfinity, negInf);
        foreach (string form in new[] { "1.e5", ".5e5", "+.5", "1E+05", "-.0e-0", "00012.50" })
        {
            Assert.True(CatalogNumberParser.TryParseDouble(form, out double d), form);
            Assert.Equal(double.Parse(form, System.Globalization.CultureInfo.InvariantCulture), d);
            Assert.True(CatalogNumberParser.TryParseSingle(form, out _), form);
        }
        Assert.True(CatalogNumberParser.TryParseDouble("1e999999999999", out double hugeExp));
        Assert.Equal(double.PositiveInfinity, hugeExp);
        Assert.True(CatalogNumberParser.TryParseDouble("1e-999999999999", out double tinyExp));
        Assert.Equal(0.0, tinyExp);
        Assert.True(CatalogNumberParser.TryParseSingle("1e999999999999", out float hugeExpF));
        Assert.Equal(float.PositiveInfinity, hugeExpF);
        Assert.False(CatalogNumberParser.TryParseDouble("1_000", out _));
        Assert.False(CatalogNumberParser.TryParseDouble("Infinity ", out _));

        // White_Space, not .NET's broader or narrower notions: U+001C..U+001F and U+FEFF are not trimmed.
        string ws = new([(char)0xA0, (char)0x2003]);
        string tail = new([(char)0x3000, (char)0x85]);
        Assert.Equal("a", CatalogNumberParser.Trim(ws + "a" + tail).ToString());
        string fs = new((char)0x1C, 1);
        Assert.Equal(fs + "a", CatalogNumberParser.Trim(fs + "a").ToString());
        string bom = new((char)0xFEFF, 1);
        Assert.Equal(bom + "a", CatalogNumberParser.Trim(bom + "a").ToString());
    }

    [Fact]
    public void NonFiniteValuesAreKept()
    {
        // Unlike the Gaia loader, the Hipparcos parser has no finite filter.
        Assert.True(Parse(Record("9", "nan", "inf", "-inf", "1", "5", "0.5"), out HipparcosStar s));
        Assert.True(double.IsNaN(s.RaRad));
        Assert.Equal(double.PositiveInfinity, s.DecRad);
        Assert.Equal(double.NegativeInfinity, s.PmRa);
    }

    [Fact]
    public void HpToVMatchesTheSinglePrecisionPolynomial()
    {
        // Bits from an independent numpy float32 evaluation of 0.304b − 0.202b² + 0.107b³ − 0.045b⁴,
        // left to right.
        Assert.True(Parse(StarA, out HipparcosStar a));
        Assert.True(Parse(StarB, out HipparcosStar b));
        Assert.True(Parse(StarC, out HipparcosStar c));
        Assert.Equal(Single(0x411185ba), a.HpToV());
        Assert.Equal(Single(0x40aac083), b.HpToV());
        Assert.Equal(Single(0x3f88ef78), c.HpToV());
        Assert.Equal(7.25f, new HipparcosStar(1, 0, 0, 0, 0, 7.25f, 0f).HpToV()); // B−V = 0: V = Hp
    }

    [Fact]
    public void FromHipparcosPropagatesProperMotionFrom1991_25()
    {
        Assert.True(Parse(StarA, out HipparcosStar a));
        Assert.True(Parse(StarB, out HipparcosStar b));
        Assert.True(Parse(StarC, out HipparcosStar c));

        // Catalog epoch: the double radians narrowed to float.
        AssertStar(StarConversions.FromHipparcos(a, null), 1, 0x378580c6, 0x3c9bc848, 0x411185ba);
        AssertStar(StarConversions.FromHipparcos(c, null), 118322, 0x40c90f28, 0xbf490fdb, 0x3f88ef78);

        // 2026.0: Δt = 34.75 yr; RA motion divided by cos δ (bits from a numpy/CRT replication).
        AssertStar(StarConversions.FromHipparcos(a, 2026.0), 1, 0x377e24a3, 0x3c9bc7dc, 0x411185ba);
        AssertStar(StarConversions.FromHipparcos(c, 2026.0), 118322, 0x40c9111c, 0xbf4925f0, 0x3f88ef78);

        // |cos δ| = 0.0208 ≤ 0.05: proper motion is ignored near the pole.
        AssertStar(StarConversions.FromHipparcos(b, null), 2, 0x3f9e0652, 0x3fc66666, 0x40aac083);
        AssertStar(StarConversions.FromHipparcos(b, 2026.0), 2, 0x3f9e0652, 0x3fc66666, 0x40aac083);
    }

    private static void AssertStar(CatalogStar s, long id, uint ra, uint dec, uint mag)
    {
        Assert.Equal(id, s.Id);
        Assert.Equal(ra, BitConverter.SingleToUInt32Bits(s.RaRad));
        Assert.Equal(dec, BitConverter.SingleToUInt32Bits(s.DecRad));
        Assert.Equal(mag, BitConverter.SingleToUInt32Bits(s.Mag));
    }

    [Fact]
    public void LoadSplitsLinesLikeStrLines()
    {
        // CRLF and LF mixed, blank and whitespace-only lines, a short line, a junk line, and a final
        // line without a terminator. Blank lines don't count as skipped; the short and junk lines do.
        string text = StarA + "\r\n" + "\r\n" + "   \t \n" + StarB[..157] + "\n" + new string('x', 200) + "\r\n" + StarC;
        HipparcosStar[] stars = HipparcosCatalog.LoadHipparcosCatalog(WriteFile("mixed.dat", text), out int skipped);
        Assert.Equal(new uint[] { 1, 118322 }, stars.Select(s => s.Hip));
        Assert.Equal(2, skipped);

        // A trailing newline adds no line; a bare '\r' is not a line break (the record with an
        // embedded '\r' fails to parse as one line).
        stars = HipparcosCatalog.LoadHipparcosCatalog(WriteFile("lf.dat", StarA + "\n" + StarB + "\n"), out skipped);
        Assert.Equal(2, stars.Length);
        Assert.Equal(0, skipped);
        stars = HipparcosCatalog.LoadHipparcosCatalog(WriteFile("cr.dat", StarA + "\r" + StarB), out skipped);
        Assert.Single(stars); // the first 276 bytes are StarA; StarB's fields sit past the columns
        Assert.Equal(0, skipped);
    }

    [Fact]
    public void ByteOrderMarkIsKeptAndSpoilsTheFirstRecord()
    {
        // read_to_string keeps a BOM (U+FEFF, not whitespace), so the first record's HIP column fails.
        byte[] bytes = [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(StarA + "\n" + StarB)];
        HipparcosStar[] stars = HipparcosCatalog.LoadHipparcosCatalog(WriteFile("bom.dat", bytes), out int skipped);
        Assert.Equal(2u, Assert.Single(stars).Hip);
        Assert.Equal(1, skipped);
    }

    [Fact]
    public void WrongFormatFileIsAnInvalidCatalogError()
    {
        string p = WriteFile("wrong.dat", "HIP|RA|Dec\n1|2|3\n\n4|5|6\n");
        var ex = Assert.Throws<Tetra3Exception>(() => HipparcosCatalog.LoadHipparcosCatalog(p));
        Assert.Equal(Tetra3ErrorKind.InvalidCatalog, ex.Kind);
        Assert.Equal("Hipparcos catalog: parsed 0 stars from 3 non-empty lines (wrong format?)", ex.Detail);
        Assert.Equal("invalid catalog: Hipparcos catalog: parsed 0 stars from 3 non-empty lines (wrong format?)", ex.Message);
    }

    [Fact]
    public void EmptyOrBlankFileLoadsNoStarsWithoutError()
    {
        Assert.Empty(HipparcosCatalog.LoadHipparcosCatalog(WriteFile("empty.dat", "")));
        Assert.Empty(HipparcosCatalog.LoadHipparcosCatalog(WriteFile("blank.dat", "\n  \r\n\t\n")));
    }

    [Fact]
    public void InvalidUtf8AndMissingFilesAreIoErrors()
    {
        byte[] bad = [.. Encoding.UTF8.GetBytes(StarA + "\n"), 0xFF, 0xFE, (byte)'\n'];
        var ex = Assert.Throws<Tetra3Exception>(() => HipparcosCatalog.LoadHipparcosCatalog(WriteFile("bad.dat", bad)));
        Assert.Equal(Tetra3ErrorKind.Io, ex.Kind);
        Assert.Equal("stream did not contain valid UTF-8", ex.Detail);

        ex = Assert.Throws<Tetra3Exception>(() => HipparcosCatalog.LoadHipparcosCatalog(Path.Combine(_dir, "missing.dat")));
        Assert.Equal(Tetra3ErrorKind.Io, ex.Kind);
    }

    /// <summary>
    /// A deterministic synthetic catalog: <paramref name="n"/> stars uniform on the sphere with
    /// proper motions up to ±500 mas/yr, Hp 1–7, B−V −0.2–1.8, a few near the poles; plus a header
    /// line, a blank line and a short line the loader skips.
    /// </summary>
    internal static string SyntheticCatalog(int n, ulong seed)
    {
        var rng = new Rng(seed);
        var sb = new StringBuilder();
        sb.Append("HIP catalogue (synthetic)\n\n");
        for (int i = 0; i < n; i++)
        {
            double z = (2.0 * rng.UnitF64()) - 1.0;
            if (i % 50 == 7) z = 0.9995; // |cos δ| < 0.05: proper motion ignored
            double ra = rng.UnitF64() * 2.0 * Math.PI;
            double dec = Math.Asin(z);
            double pmRa = (rng.UnitF64() * 1000.0) - 500.0;
            double pmDec = (rng.UnitF64() * 1000.0) - 500.0;
            double hp = 1.0 + (rng.UnitF64() * 6.0);
            double bv = -0.2 + (rng.UnitF64() * 2.0);
            sb.Append(Record(
                (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                ra.ToString("F10", System.Globalization.CultureInfo.InvariantCulture),
                dec.ToString("F10", System.Globalization.CultureInfo.InvariantCulture),
                pmRa.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
                pmDec.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
                hp.ToString("F4", System.Globalization.CultureInfo.InvariantCulture),
                bv.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)));
            sb.Append(i % 3 == 0 ? "\r\n" : "\n");
            if (i == n / 2) sb.Append("too short\n");
        }
        return sb.ToString();
    }

    private static GenerateDatabaseConfig SmallConfig(double? epoch) => new()
    {
        MaxFovDeg = 60.0f,
        StarMaxMagnitude = 6.5f,
        VerificationStarsPerFov = 10,
        PatternsPerLatticeField = 10,
        LatticeFieldOversampling = 4,
        CatalogNside = 4,
        EpochProperMotionYear = epoch,
    };

    [Fact]
    public void GenerateFromHipparcosEqualsTheStarListBuild()
    {
        string path = WriteFile("synthetic.dat", SyntheticCatalog(400, 0x4849_5050));
        HipparcosStar[] hip = HipparcosCatalog.LoadHipparcosCatalog(path, out int skipped);
        Assert.Equal(400, hip.Length);
        Assert.Equal(2, skipped); // the header and the short line

        foreach (double? epoch in new double?[] { null, 2026.0 })
        {
            GenerateDatabaseConfig config = SmallConfig(epoch);
            CatalogStar[] converted = hip.Select(h => StarConversions.FromHipparcos(h, epoch)).ToArray();

            SolverDatabase fromFile = SolverDatabase.GenerateFromHipparcos(path, config);
            SolverDatabase fromList = SolverDatabase.GenerateFromStarList(converted, config, 1991.25);
            Assert.True(fromFile.Props.NumPatterns > 0);
            Assert.Equal(fromList.ToBytes(), fromFile.ToBytes());
            Assert.Equal(epoch is null ? 1991.25f : 2026.0f, fromFile.Props.EpochProperMotionYear);

            if (epoch is null)
            {
                // The default year is the Hipparcos epoch, not Gaia's.
                SolverDatabase gaiaDefault = SolverDatabase.GenerateFromStarList(converted, config, 2016.0);
                Assert.Equal(2016.0f, gaiaDefault.Props.EpochProperMotionYear);
                Assert.NotEqual(gaiaDefault.ToBytes(), fromFile.ToBytes());
            }
        }

        // Propagation moved the stars: the two epochs give different star tables.
        SolverDatabase at1991 = SolverDatabase.GenerateFromHipparcos(path, SmallConfig(null));
        SolverDatabase at2026 = SolverDatabase.GenerateFromHipparcos(path, SmallConfig(2026.0));
        Assert.Equal(at1991.StarCatalogIds, at2026.StarCatalogIds);
        Assert.NotEqual(at1991.StarVectors, at2026.StarVectors);
    }

    [Fact]
    public void GenerateFromHipparcosChecksItsArguments()
    {
        Assert.Throws<ArgumentNullException>(() => SolverDatabase.GenerateFromHipparcos(Path.Combine(_dir, "x.dat"), null!));
        var ex = Assert.Throws<Tetra3Exception>(() => SolverDatabase.GenerateFromHipparcos(Path.Combine(_dir, "missing.dat"), SmallConfig(null)));
        Assert.Equal(Tetra3ErrorKind.Io, ex.Kind);
        string wrong = WriteFile("wrong.dat", "not a catalog\n");
        ex = Assert.Throws<Tetra3Exception>(() => SolverDatabase.GenerateFromHipparcos(wrong, SmallConfig(null)));
        Assert.Equal(Tetra3ErrorKind.InvalidCatalog, ex.Kind);
    }
}
