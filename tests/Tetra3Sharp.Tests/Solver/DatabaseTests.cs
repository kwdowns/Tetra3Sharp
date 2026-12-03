// Ported to C# from tetra3 0.14.0 (src/solver/database.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Buffers.Binary;
using Tetra3Sharp.Format;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Solver;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

// The `header_tests` module of database.rs. The two format-1 tests (`version_1_load_warns_...`,
// `version_1_and_legacy_files_still_load`) are replaced by `Version1AndLegacyPayloadsAreRejected`:
// this port reads format 2 only.
public class DatabaseTests
{
    /// <summary>A small but <c>Validate()</c>-clean database.</summary>
    internal static SolverDatabase TinyDb()
    {
        var stars = new Star[5];
        for (int i = 0; i < 5; i++)
        {
            stars[i] = new Star(100 + i, 0.3f * i, (0.1f * i) - 0.2f, 3.0f + i);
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
    public void Version1AndLegacyPayloadsAreRejected()
    {
        SolverDatabase db = TinyDb();
        byte[] v2 = db.ToBytes();

        // Labelled version 1: unsupported here (Rust decodes it as format 1 and fails on the v2 payload).
        byte[] asV1 = (byte[])v2.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(asV1.AsSpan(4), 1);
        var ex = Assert.Throws<PlateSolveException>(() => SolverDatabase.FromBytes(asV1));
        Assert.Equal(PlateSolveErrorKind.InvalidInput, ex.Kind);
        Assert.Contains("unsupported database format version 1", ex.Message, StringComparison.Ordinal);

        // No header: Rust reads a legacy (format 1) payload; a headerless current payload must fail.
        byte[] bare = db.ToPayloadBytes();
        Assert.Equal(v2.AsSpan(6).ToArray(), bare);
        Assert.Throws<PlateSolveException>(() => SolverDatabase.FromBytes(bare));
    }

    [Fact]
    public void ValidateRejectsStarIndexPastTheTable()
    {
        SolverDatabase db = TinyDb();
        db.Validate();
        PatternEntry[] dense = db.PatternCatalog.ToDense();
        dense[50] = new PatternEntry(0, 0, 0, 5, 0.05f, 1);
        db.PatternCatalog = PatternCatalog.FromDense(dense);
        var ex = Assert.Throws<PlateSolveException>(db.Validate);
        Assert.Contains("past the 5-star table", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsUnsupportedVersionAndTruncatedHeader()
    {
        byte[] bytes = [.. "T3DB"u8, 0, 0, .. new byte[32]];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), SolverDatabase.DbFormatVersion + 1);
        var ex = Assert.Throws<PlateSolveException>(() => SolverDatabase.FromBytes(bytes));
        Assert.Contains("unsupported database format version", ex.Message, StringComparison.Ordinal);

        ex = Assert.Throws<PlateSolveException>(() => SolverDatabase.FromBytes("T3DB"u8));
        Assert.Contains("truncated", ex.Message, StringComparison.Ordinal);
        ex = Assert.Throws<PlateSolveException>(() => SolverDatabase.FromBytes(bytes.AsSpan(0, 5)));
        Assert.Contains("truncated", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GarbagePayloadIsAnErrorNotAPanic()
    {
        byte[] bytes = [.. "T3DB"u8, 2, 0, .. Enumerable.Repeat((byte)0xFF, 40)];
        Assert.Throws<PlateSolveException>(() => SolverDatabase.FromBytes(bytes));
        // Legacy path (no magic): also an error, never a panic.
        Assert.Throws<PlateSolveException>(() => SolverDatabase.FromBytes([.. Enumerable.Repeat((byte)0xFF, 40)]));
        Assert.Throws<PlateSolveException>(() => SolverDatabase.FromBytes([]));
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
        var stars = new Star[10];
        for (int i = 0; i < stars.Length; i++) stars[i] = new Star(i, 0f, 0f, i);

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
        var stars = new Star[40];
        for (int i = 0; i < stars.Length; i++) stars[i] = new Star(1000 + i, 0.15f * i, (0.07f * (i % 20)) - 0.7f, i / 2);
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
            Assert.Throws<PlateSolveException>(() => SolverDatabase.FromBytes(bytes.AsSpan(0, n)));
        }
    }

    [Fact]
    public void OverlongSequenceReportsTheFirstFailingElementsError()
    {
        // nside, n_lat, n_lon = 0; the star count claims 127 with 20 bytes left. Postcard decodes
        // element by element, so a first star id that never terminates is a bad varint, not an end.
        byte[] badId = [.. "T3DB"u8, 2, 0, 0, 0, 0, 0x7F, .. Enumerable.Repeat((byte)0xFF, 20)];
        var ex = Assert.Throws<PlateSolveException>(() => SolverDatabase.FromBytes(badId));
        Assert.Equal(PlateSolveErrorKind.Postcard, ex.Kind);
        Assert.Equal(Postcard.BadVarint, ex.Detail);

        // Clean elements until the bytes run out: the end of the buffer.
        byte[] clean = [.. "T3DB"u8, 2, 0, 0, 0, 0, 0x7F, .. new byte[20]];
        ex = Assert.Throws<PlateSolveException>(() => SolverDatabase.FromBytes(clean));
        Assert.Equal(PlateSolveErrorKind.Postcard, ex.Kind);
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
