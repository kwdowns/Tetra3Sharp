using System.Globalization;
using System.Text;
using System.Text.Json;
using Tetra3Sharp.Format;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Solver;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>
/// Gates against the oracle databases in <c>data/db/</c> (tetra3rs 0.14.1,
/// <c>generate_from_gaia</c> on the pinned <c>gaia_merged.bin</c>, then <c>save_to_file</c>).
/// Gate A: import → re-export is byte-identical, validation passes, tampering is rejected.
/// Gate B: our generator with the recorded config reproduces the oracle file exactly.
/// </summary>
[Trait("Category", "Slow")]
public class DatabaseOracleTests
{
    /// <summary>The three lens-band candidates (single scale), and a 6–12° build with three FOV scales.</summary>
    public static TheoryData<string> OracleDbs => new() { "band-g8.0.t3db", "band-g8.5.t3db", "band-g9.0.t3db", "ms-g7.0.t3db" };

    // ── Gate A ──

    [Theory]
    [MemberData(nameof(OracleDbs))]
    public void GateA_ImportReexportIsByteIdentical(string name)
    {
        string path = PinnedData.RequireOracleDb(name);
        byte[] original = File.ReadAllBytes(path);
        SolverDatabase db = SolverDatabase.LoadFromFile(path); // validates
        Assert.True(db.PatternCatalog.SharesBuffer);

        byte[] exported = db.ToBytes();
        Assert.True(original.AsSpan().SequenceEqual(exported), FirstDifference(original, exported));

        // The copying decoder gives the same database.
        DatabaseTests.AssertSame(SolverDatabase.FromBytes(original), db);

        // Matches the build record.
        using JsonDocument meta = JsonDocument.Parse(File.ReadAllText(path + ".json"));
        JsonElement root = meta.RootElement;
        Assert.Equal(root.GetProperty("num_stars").GetInt32(), db.StarCatalog.Count);
        Assert.Equal(root.GetProperty("num_patterns").GetUInt32(), db.Props.NumPatterns);
        Assert.Equal(root.GetProperty("file_bytes").GetInt64(), original.LongLength);
        Assert.Equal((int)db.Props.NumPatterns, db.PatternCatalog.NumOccupied);
    }

    /// <summary>Validation rejects each tampered field (mismatched array lengths, corrupted pattern entries) of an imported oracle database.</summary>
    [Theory]
    [MemberData(nameof(OracleDbs))]
    public void GateA_TamperedImportsAreRejected(string name)
    {
        string path = PinnedData.RequireOracleDb(name);
        SolverDatabase db = SolverDatabase.LoadFromFile(path);
        uint nStars = (uint)db.StarCatalog.Count;
        Float3[] vectors = db.StarVectors;
        long[] ids = db.StarCatalogIds;
        PatternCatalog patterns = db.PatternCatalog;
        DatabaseProperties props = db.Props;

        // Each tamper is applied alone and undone, so each rejection is proven by its own check.
        db.StarVectors = vectors[..(vectors.Length / 2)];
        AssertRejected(db, "must both match"); // truncated star_vectors
        db.StarVectors = vectors;

        db.StarCatalogIds = [.. ids, 0];
        AssertRejected(db, "must both match"); // over-long star_catalog_ids
        db.StarCatalogIds = ids;

        PatternEntry[] dense = patterns.ToDense();
        int slot = Array.FindIndex(dense, e => !e.IsEmpty);
        Assert.True(slot >= 0, "database has at least one pattern");
        PatternEntry old = dense[slot];
        dense[slot] = new PatternEntry(nStars, 0, 0, 0, old.LargestEdge, old.KeyHash);
        db.PatternCatalog = PatternCatalog.FromDense(dense);
        AssertRejected(db, "past the"); // pattern entry indexing past the star table
        db.PatternCatalog = patterns;

        db.Props = props with { PatternBins = uint.MaxValue }; // would explode key enumeration
        AssertRejected(db, "pattern_bins");
        db.Props = props;

        db.Validate();

        // End to end: a tampered database serializes, but the file is rejected at load.
        db.StarVectors = vectors[..3];
        byte[] bytes = db.ToBytes();
        var ex = Assert.Throws<Tetra3Exception>(() => SolverDatabase.FromArray(bytes));
        Assert.Contains("must both match", ex.Message, StringComparison.Ordinal);
        db.StarVectors = vectors;
    }

    private static void AssertRejected(SolverDatabase db, string fragment)
    {
        var ex = Assert.Throws<Tetra3Exception>(db.Validate);
        Assert.Equal(Tetra3ErrorKind.InvalidInput, ex.Kind);
        Assert.Contains(fragment, ex.Message, StringComparison.Ordinal);
    }

    // ── Gate B ──

    [Theory]
    [MemberData(nameof(OracleDbs))]
    public void GateB_GeneratorReproducesTheOracleDatabase(string name)
    {
        string path = PinnedData.RequireOracleDb(name);
        string gaia = PinnedData.RequireGaia();
        _ = PinnedData.Gaia; // sha256 check of the pinned input

        using JsonDocument meta = JsonDocument.Parse(File.ReadAllText(path + ".json"));
        JsonElement root = meta.RootElement;
        Assert.Equal(PinnedData.GaiaSha256, root.GetProperty("gaia_sha256").GetString());
        JsonElement p = root.GetProperty("params");

        // The four recorded parameters, as the Python binding passes them (float degrees, double year);
        // everything else is the tetra3rs default.
        var config = new GenerateDatabaseConfig
        {
            MaxFovDeg = (float)p.GetProperty("max_fov_deg").GetDouble(),
            MinFovDeg = (float)p.GetProperty("min_fov_deg").GetDouble(),
            StarMaxMagnitude = (float)p.GetProperty("star_max_magnitude").GetDouble(),
            EpochProperMotionYear = p.GetProperty("epoch_proper_motion_year").GetDouble(),
        };

        byte[] oracleBytes = File.ReadAllBytes(path);
        SolverDatabase oracle = SolverDatabase.FromArray(oracleBytes);
        // The defaults the oracle used, read back from the file rather than assumed.
        Assert.Equal(config.PatternMaxError, oracle.Props.PatternMaxError);
        Assert.Equal(config.LatticeFieldOversampling, oracle.Props.LatticeFieldOversampling);
        Assert.Equal(config.PatternsPerLatticeField, oracle.Props.PatternsPerLatticeField);
        Assert.Equal(config.VerificationStarsPerFov, oracle.Props.VerificationStarsPerFov);
        Assert.Equal(config.CatalogNside, oracle.StarCatalog.Nside);

        SolverDatabase ours = SolverDatabase.GenerateFromGaia(gaia, config);
        ours.Validate();

        var report = new StringBuilder();
        CompareStars(ours, oracle, report);
        ComparePatternLists(ours, oracle, report);
        if (ours.PatternCatalog.Length != oracle.PatternCatalog.Length)
        {
            report.Append(CultureInfo.InvariantCulture, $"n_slots: ours {ours.PatternCatalog.Length}, oracle {oracle.PatternCatalog.Length}\n");
        }
        else
        {
            CompareSlots(ours, oracle, report);
        }
        if (ours.Props != oracle.Props)
        {
            report.Append(CultureInfo.InvariantCulture, $"props: ours {ours.Props}, oracle {oracle.Props}\n");
        }
        byte[] ourBytes = ours.ToBytes();
        if (!ourBytes.AsSpan().SequenceEqual(oracleBytes))
        {
            report.Append(FirstDifference(oracleBytes, ourBytes)).Append(" in section ").Append(SectionAt(oracle, FirstDiffOffset(oracleBytes, ourBytes))).Append('\n');
        }

        Assert.True(report.Length == 0, name + " generator differs from the oracle:\n" + report);
    }

    // ── Staged comparison helpers ──

    private static void CompareStars(SolverDatabase ours, SolverDatabase oracle, StringBuilder report)
    {
        ReadOnlySpan<CatalogStar> a = ours.StarCatalog.Stars;
        ReadOnlySpan<CatalogStar> b = oracle.StarCatalog.Stars;
        if (a.Length != b.Length)
        {
            report.Append(CultureInfo.InvariantCulture, $"stars: ours {a.Length}, oracle {b.Length}\n");
        }
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
        {
            if (a[i].Id != b[i].Id || Bits(a[i].RaRad) != Bits(b[i].RaRad) || Bits(a[i].DecRad) != Bits(b[i].DecRad) || Bits(a[i].Mag) != Bits(b[i].Mag))
            {
                report.Append(CultureInfo.InvariantCulture, $"stars: first difference at index {i}: ours {a[i]}, oracle {b[i]}\n");
                break;
            }
        }
        for (int i = 0; i < Math.Min(ours.StarVectors.Length, oracle.StarVectors.Length); i++)
        {
            Float3 u = ours.StarVectors[i];
            Float3 v = oracle.StarVectors[i];
            if (Bits(u.X) != Bits(v.X) || Bits(u.Y) != Bits(v.Y) || Bits(u.Z) != Bits(v.Z))
            {
                report.Append(CultureInfo.InvariantCulture, $"star_vectors: first difference at index {i}\n");
                break;
            }
        }
        if (!ours.StarCatalogIds.AsSpan().SequenceEqual(oracle.StarCatalogIds)) report.Append("star_catalog_ids differ\n");
        if (!ours.StarCatalog.CellOffsets.SequenceEqual(oracle.StarCatalog.CellOffsets)) report.Append("cell_offsets differ\n");
        if (!ours.StarCatalog.StarIndices.SequenceEqual(oracle.StarCatalog.StarIndices)) report.Append("star_indices differ\n");
    }

    /// <summary>The canonical pattern list (each entry's indices ascending, the list sorted), derived the same way from both tables.</summary>
    private static UInt128[] CanonicalPatterns(PatternCatalog cat)
    {
        var list = new UInt128[cat.NumOccupied];
        int k = 0;
        Span<uint> s = stackalloc uint[4];
        foreach (PatternEntry e in cat.PackedEntries())
        {
            e.StarIndices.CopyTo(s);
            s.Sort();
            list[k++] = new UInt128(((ulong)s[0] << 32) | s[1], ((ulong)s[2] << 32) | s[3]);
        }
        Array.Sort(list);
        return list;
    }

    private static void ComparePatternLists(SolverDatabase ours, SolverDatabase oracle, StringBuilder report)
    {
        UInt128[] a = CanonicalPatterns(ours.PatternCatalog);
        UInt128[] b = CanonicalPatterns(oracle.PatternCatalog);
        if (a.Length != b.Length)
        {
            report.Append(CultureInfo.InvariantCulture, $"pattern list: ours {a.Length} patterns, oracle {b.Length}\n");
        }
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
        {
            if (a[i] != b[i])
            {
                report.Append(CultureInfo.InvariantCulture, $"pattern list: first difference at rank {i}: ours {Fmt(a[i])}, oracle {Fmt(b[i])}\n");
                return;
            }
        }
    }

    private static void CompareSlots(SolverDatabase ours, SolverDatabase oracle, StringBuilder report)
    {
        for (int i = 0; i < ours.PatternCatalog.Length; i++)
        {
            bool ha = ours.PatternCatalog.TryGet(i, out PatternEntry ea);
            bool hb = oracle.PatternCatalog.TryGet(i, out PatternEntry eb);
            if (ha != hb || ea != eb || Bits(ea.LargestEdge) != Bits(eb.LargestEdge))
            {
                report.Append(CultureInfo.InvariantCulture, $"slots: first difference at slot {i}: ours {(ha ? ea.ToString() : "empty")}, oracle {(hb ? eb.ToString() : "empty")}\n");
                return;
            }
        }
    }

    private static int FirstDiffOffset(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
        {
            if (a[i] != b[i]) return i;
        }
        return n;
    }

    private static string FirstDifference(byte[] expected, byte[] actual) =>
        string.Create(CultureInfo.InvariantCulture, $"bytes: first difference at offset {FirstDiffOffset(expected, actual)} (lengths: expected {expected.Length}, actual {actual.Length})");

    /// <summary>Names the T3DB section holding <paramref name="offset"/>, from the layout of <paramref name="db"/>.</summary>
    private static string SectionAt(SolverDatabase db, int offset)
    {
        var w = new PostcardWriter();
        var ends = new List<(string Name, int End)> { ("header", 6) };
        int at = 6;
        w.WriteUInt32(db.StarCatalog.Nside);
        w.WriteUInt32(db.StarCatalog.NLat);
        w.WriteUInt32(db.StarCatalog.NLon);
        w.WriteLength(db.StarCatalog.Count);
        foreach (CatalogStar s in db.StarCatalog.Stars)
        {
            w.WriteInt64(s.Id);
            w.WriteSingle(s.RaRad);
            w.WriteSingle(s.DecRad);
            w.WriteSingle(s.Mag);
        }
        ends.Add(("star_catalog.stars", at + w.Length));
        w.WriteLength(db.StarCatalog.CellOffsets.Length);
        foreach (uint v in db.StarCatalog.CellOffsets) w.WriteUInt32(v);
        w.WriteLength(db.StarCatalog.StarIndices.Length);
        foreach (uint v in db.StarCatalog.StarIndices) w.WriteUInt32(v);
        ends.Add(("star_catalog.cells", at + w.Length));
        w.WriteLength(db.StarVectors.Length);
        foreach (Float3 v in db.StarVectors)
        {
            w.WriteSingle(v.X);
            w.WriteSingle(v.Y);
            w.WriteSingle(v.Z);
        }
        ends.Add(("star_vectors", at + w.Length));
        w.WriteLength(db.StarCatalogIds.Length);
        foreach (long id in db.StarCatalogIds) w.WriteInt64(id);
        ends.Add(("star_catalog_ids", at + w.Length));
        w.WriteUInt64((ulong)db.PatternCatalog.Length);
        w.WriteBytes(db.PatternCatalog.BitmapBytes());
        ends.Add(("pattern_catalog.bitmap", at + w.Length));
        w.WriteBytes(db.PatternCatalog.PackedBytes);
        ends.Add(("pattern_catalog.packed", at + w.Length));
        foreach ((string section, int end) in ends)
        {
            if (offset < end) return section;
        }
        return "props";
    }

    private static uint Bits(float f) => BitConverter.SingleToUInt32Bits(f);

    private static string Fmt(UInt128 k)
    {
        ulong hi = (ulong)(k >> 64);
        ulong lo = (ulong)k;
        return string.Create(CultureInfo.InvariantCulture, $"[{hi >> 32}, {(uint)hi}, {lo >> 32}, {(uint)lo}]");
    }
}
