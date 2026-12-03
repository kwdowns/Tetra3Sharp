// Ported to C# from tetra3 0.14.0 (src/solver/database.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Buffers.Binary;
using Tetra3Sharp.Format;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Solver;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

// The `header_tests` module of database.rs. `version_1_load_warns_and_version_2_does_not` is not
// ported: logging is not (the format-1 file still loads). Format-1 images come from the test-only
// `LegacyDatabaseWriter` (Rust's test-only `Serialize` of `SolverDatabaseV1`).
public class DatabaseTests
{
    /// <summary>A small but <c>Validate()</c>-clean database.</summary>
    internal static SolverDatabase TinyDb()
    {
        var stars = new CatalogStar[5];
        for (int i = 0; i < 5; i++)
        {
            stars[i] = new CatalogStar(100 + i, 0.3f * i, (0.1f * i) - 0.2f, 3.0f + i);
        }
        var starVectors = new Vec3f[5];
        long[] ids = new long[5];
        for (int i = 0; i < 5; i++)
        {
            starVectors[i] = stars[i].UVec();
            ids[i] = stars[i].Id;
        }
        var starCatalog = new StarCatalog(1, stars);
        var dense = new PatternEntry[101];
        dense[7] = new PatternEntry(0, 1, 2, 3, 0.05f, 0xabcd);
        dense[100] = new PatternEntry(1, 2, 3, 4, 0.06f, 0x1234);
        return new SolverDatabase(starCatalog, starVectors, ids, PatternCatalog.FromDense(dense), new DatabaseProperties
        {
            PatternBins = 250,
            PatternMaxError = 0.001f,
            MaxFovRad = 0.2f,
            MinFovRad = 0.05f,
            StarMaxMagnitude = 8.0f,
            NumPatterns = 2,
            EpochEquinox = 2000,
            EpochProperMotionYear = 2026.0f,
            VerificationStarsPerFov = 20,
            LatticeFieldOversampling = 100,
            PatternsPerLatticeField = 50,
        });
    }

    internal static void AssertSame(SolverDatabase a, SolverDatabase b)
    {
        Assert.True(a.StarCatalog.Stars.SequenceEqual(b.StarCatalog.Stars));
        Assert.Equal(a.StarVectors.Length, b.StarVectors.Length);
        for (int i = 0; i < a.StarVectors.Length; i++)
        {
            Assert.True(a.StarVectors[i].X == b.StarVectors[i].X && a.StarVectors[i].Y == b.StarVectors[i].Y && a.StarVectors[i].Z == b.StarVectors[i].Z);
        }
        Assert.Equal(a.StarCatalogIds, b.StarCatalogIds);
        Assert.Equal(a.PatternCatalog, b.PatternCatalog);
        Assert.Equal(a.Props, b.Props);
    }

    [Fact]
    public void CurrentFormatRoundtrips()
    {
        SolverDatabase db = TinyDb();
        byte[] bytes = db.ToBytes();
        Assert.Equal("T3DB"u8.ToArray(), bytes[..4]);
        Assert.Equal(2, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4)));
        AssertSame(SolverDatabase.FromBytes(bytes), db);
    }

    [Fact]
    public void FromArraySharesTheBuffer()
    {
        SolverDatabase db = TinyDb();
        byte[] bytes = db.ToBytes();
        SolverDatabase copied = SolverDatabase.FromBytes(bytes);
        SolverDatabase shared = SolverDatabase.FromArray(bytes);
        Assert.False(copied.PatternCatalog.SharesBuffer);
        Assert.True(shared.PatternCatalog.SharesBuffer);
        AssertSame(shared, db);
        AssertSame(copied, db);
    }

    [Fact]
    public void Version1AndLegacyFilesStillLoad()
    {
        SolverDatabase db = TinyDb();
        byte[] payload = LegacyDatabaseWriter.V1Payload(db);

        byte[] withHeader = LegacyDatabaseWriter.WithHeader(payload, 1);
        AssertSame(SolverDatabase.FromBytes(withHeader), db);

        // Pre-0.13: no header, bare v1 payload.
        AssertSame(SolverDatabase.FromBytes(payload), db);

        // A v1 payload labelled v2 (or vice versa) is an error, not a panic.
        BinaryPrimitives.WriteUInt16LittleEndian(withHeader.AsSpan(4), 2);
        Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes(withHeader));
        byte[] v2AsV1 = db.ToBytes();
        BinaryPrimitives.WriteUInt16LittleEndian(v2AsV1.AsSpan(4), 1);
        Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes(v2AsV1));
    }

    [Fact]
    public void ValidateRejectsStarIndexPastTheTable()
    {
        SolverDatabase db = TinyDb();
        db.Validate();
        PatternEntry[] dense = db.PatternCatalog.ToDense();
        dense[50] = new PatternEntry(0, 0, 0, 5, 0.05f, 1);
        db.PatternCatalog = PatternCatalog.FromDense(dense);
        var ex = Assert.Throws<Tetra3Exception>(db.Validate);
        Assert.Contains("past the 5-star table", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsUnsupportedVersionAndTruncatedHeader()
    {
        byte[] bytes = [.. "T3DB"u8, 0, 0, .. new byte[32]];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), SolverDatabase.DbFormatVersion + 1);
        var ex = Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes(bytes));
        Assert.Contains("unsupported database format version", ex.Message, StringComparison.Ordinal);
        Assert.Equal("unsupported database format version 3 (this crate reads versions 1 and 2)", ex.Detail);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 0);
        ex = Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes(bytes));
        Assert.Equal("unsupported database format version 0 (this crate reads versions 1 and 2)", ex.Detail);

        ex = Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes("T3DB"u8));
        Assert.Contains("truncated", ex.Message, StringComparison.Ordinal);
        ex = Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes(bytes.AsSpan(0, 5)));
        Assert.Contains("truncated", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GarbagePayloadIsAnErrorNotAPanic()
    {
        byte[] bytes = [.. "T3DB"u8, 2, 0, .. Enumerable.Repeat((byte)0xFF, 40)];
        Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes(bytes));
        // Legacy path (no magic): also an error, never a panic.
        Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes([.. Enumerable.Repeat((byte)0xFF, 40)]));
        Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes([]));
    }

    // ── Ours ──

    [Fact]
    public void NumFieldsForSkyTilesTheSphere()
    {
        Assert.Equal(864, SolverDatabase.NumFieldsForSky(RustMath.ToRadians(7.8f)));
        Assert.Equal(5, SolverDatabase.NumFieldsForSky(2.0f)); // ceil(4π / 2π(1 − cos 1)) = ceil(4.35)
        Assert.Equal(1, SolverDatabase.NumFieldsForSky(0.0f)); // degenerate cone
    }

    [Fact]
    public void MagnitudeCutoffIsTheMagnitudeOfTheNeededStar()
    {
        var stars = new CatalogStar[10];
        for (int i = 0; i < stars.Length; i++) stars[i] = new CatalogStar(i, 0f, 0f, i);

        Assert.Equal(10.0f, SolverDatabase.ComputeMagnitudeCutoff([], 2.0f, 1));
        // 5 fields × 1 star × 0.7 → 3 stars needed: the cutoff is star 3's magnitude.
        Assert.Equal(3.0f, SolverDatabase.ComputeMagnitudeCutoff(stars, 2.0f, 1));
        // 5 × 2 × 0.7 = 7 (truncated).
        Assert.Equal(7.0f, SolverDatabase.ComputeMagnitudeCutoff(stars, 2.0f, 2));
        // Needing at least every star gives the faintest.
        Assert.Equal(2.0f, SolverDatabase.ComputeMagnitudeCutoff(stars.AsSpan(0, 3), 2.0f, 1));
        Assert.Equal(9.0f, SolverDatabase.ComputeMagnitudeCutoff(stars, 2.0f, 100));
    }

    [Fact]
    public void AutoCutoffGenerationKeepsTiesAtTheCutoff()
    {
        // 40 stars spread over the sky, magnitudes 0,0,1,1,2,2,...; cutoff = mag of star 3 = 1,
        // and both stars of magnitude 1 are kept (retain mag <= cutoff).
        var stars = new CatalogStar[40];
        for (int i = 0; i < stars.Length; i++) stars[i] = new CatalogStar(1000 + i, 0.15f * i, (0.07f * (i % 20)) - 0.7f, i / 2);
        var config = new GenerateDatabaseConfig { MaxFovDeg = 115.0f, VerificationStarsPerFov = 1, PatternsPerLatticeField = 5, LatticeFieldOversampling = 2 };
        Assert.Equal(5, SolverDatabase.NumFieldsForSky(RustMath.ToRadians(115.0f)));
        SolverDatabase db = SolverDatabase.GenerateFromStarList(stars, config, 2016.0);
        Assert.Equal(1.0f, db.Props.StarMaxMagnitude);
        Assert.Equal(4, db.StarCatalog.Count);
        Assert.Equal(new long[] { 1000, 1001, 1002, 1003 }, db.StarCatalogIds);
        Assert.Equal(2025.0f, db.Props.EpochProperMotionYear);
        db.Validate();
    }

    [Fact]
    public void EveryTruncationOfAValidFileIsRejected()
    {
        byte[] bytes = TinyDb().ToBytes();
        for (int n = 0; n < bytes.Length; n++)
        {
            Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes(bytes.AsSpan(0, n)));
        }
    }

    [Fact]
    public void OverlongSequenceReportsTheFirstFailingElementsError()
    {
        // nside, n_lat, n_lon = 0; the star count claims 127 with 20 bytes left. Postcard decodes
        // element by element, so a first star id that never terminates is a bad varint, not an end.
        byte[] badId = [.. "T3DB"u8, 2, 0, 0, 0, 0, 0x7F, .. Enumerable.Repeat((byte)0xFF, 20)];
        var ex = Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes(badId));
        Assert.Equal(Tetra3ErrorKind.Postcard, ex.Kind);
        Assert.Equal(Postcard.BadVarint, ex.Detail);

        // Clean elements until the bytes run out: the end of the buffer.
        byte[] clean = [.. "T3DB"u8, 2, 0, 0, 0, 0, 0x7F, .. new byte[20]];
        ex = Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes(clean));
        Assert.Equal(Tetra3ErrorKind.Postcard, ex.Kind);
        Assert.Equal(Postcard.UnexpectedEnd, ex.Detail);
    }

    [Fact]
    public void EveryTruncationOfAVersion1FileIsRejected()
    {
        byte[] payload = LegacyDatabaseWriter.V1Payload(TinyDb());
        byte[] withHeader = LegacyDatabaseWriter.WithHeader(payload);
        for (int n = 0; n < payload.Length; n++)
        {
            Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes(payload.AsSpan(0, n)));
        }
        for (int n = 0; n < withHeader.Length; n++)
        {
            Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes(withHeader.AsSpan(0, n)));
        }
    }

    [Fact]
    public void Version1PadIsDroppedAndEmptySlotsStayEmpty()
    {
        SolverDatabase db = TinyDb();
        SolverDatabase loaded = SolverDatabase.FromArray(LegacyDatabaseWriter.V1Payload(db, pad: 0xBEEF));
        AssertSame(loaded, db);
        Assert.False(loaded.PatternCatalog.SharesBuffer);
        Assert.Equal(101, loaded.PatternCatalog.Length);
        Assert.Equal(db.ToBytes(), loaded.ToBytes()); // re-saved as format 2
    }

    [Fact]
    public void Version1OverlongPatternTableReportsTheElementError()
    {
        // A legacy payload whose pattern table claims more entries than the bytes left: postcard
        // decodes element by element and runs out of buffer.
        SolverDatabase db = TinyDb();
        byte[] payload = LegacyDatabaseWriter.V1Payload(db);
        byte[] tableOnly = LegacyDatabaseWriter.V1Payload(new SolverDatabase(
            db.StarCatalog, db.StarVectors, db.StarCatalogIds, PatternCatalog.FromDense([]), db.Props));
        // The empty-table payload differs from the full one only from the table's length byte on;
        // the prefix up to it is the shared star section.
        int lenAt = 0;
        while (payload[lenAt] == tableOnly[lenAt]) lenAt++;
        byte[] claim = [.. payload.AsSpan(0, lenAt), 0x7F, .. new byte[20]];
        var ex = Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromBytes(claim));
        Assert.Equal(Tetra3ErrorKind.Postcard, ex.Kind);
        Assert.Equal(Postcard.UnexpectedEnd, ex.Detail);
    }

    [Fact]
    public void TrailingBytesAreIgnoredAsByPostcard()
    {
        SolverDatabase db = TinyDb();
        AssertSame(SolverDatabase.FromBytes([.. db.ToBytes(), 1, 2, 3]), db);
    }

    [Fact]
    public void SaveAndLoadFileRoundtrips()
    {
        SolverDatabase db = TinyDb();
        string path = Path.Combine(Path.GetTempPath(), "tetra3sharp-tinydb-" + Guid.NewGuid().ToString("N") + ".t3db");
        try
        {
            db.SaveToFile(path);
            Assert.Equal(db.ToBytes(), File.ReadAllBytes(path));
            SolverDatabase loaded = SolverDatabase.LoadFromFile(path);
            Assert.True(loaded.PatternCatalog.SharesBuffer);
            AssertSame(loaded, db);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
