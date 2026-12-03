// Ported to C# from tetra3 0.14.0 (tests/integration_test.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Solver;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

// `test_save_and_load_database`. The InvalidConfig solve checks in the middle of the Rust test arrive
// with SolveConfig (step 6+).
[Trait("Category", "Slow")]
public class SaveAndLoadDatabaseTests
{
    [Fact]
    public void SaveAndLoadDatabase()
    {
        var config = new GenerateDatabaseConfig
        {
            MaxFovDeg = 12.0f,
            MinFovDeg = null,
            StarMaxMagnitude = 7.0f,
            PatternMaxError = 0.005f,
            LatticeFieldOversampling = 100,
            PatternsPerLatticeField = 60,
            VerificationStarsPerFov = 50,
            MultiscaleStep = 1.5f,
            EpochProperMotionYear = 2025.0,
            CatalogNside = 16,
        };

        SolverDatabase db = SolverDatabase.GenerateFromGaia(PinnedData.RequireGaia(), config);

        string dir = Path.Combine(Path.GetTempPath(), "tetra3sharp-t3db-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // Save to a temporary file, load it back
            string tmpPath = Path.Combine(dir, "temp_db.bin");
            db.SaveToFile(tmpPath);
            SolverDatabase loadedDb = SolverDatabase.LoadFromFile(tmpPath);

            // Verify properties match
            Assert.Equal(db.StarCatalog.Count, loadedDb.StarCatalog.Count);
            Assert.Equal(db.Props.NumPatterns, loadedDb.Props.NumPatterns);
            Assert.Equal(db.PatternCatalog.Length, loadedDb.PatternCatalog.Length);

            // The file carries the format header (version 2); a headerless current payload is not a
            // loadable file.
            byte[] bytes = File.ReadAllBytes(tmpPath);
            Assert.True(bytes.AsSpan(0, 4).SequenceEqual("T3DB"u8), "saved database must start with the magic");
            SolverDatabase fromHeader = SolverDatabase.FromBytes(bytes);
            Assert.Equal(db.PatternCatalog.Length, fromHeader.PatternCatalog.Length);
            byte[] bare = db.ToPayloadBytes();
            Assert.Throws<PlateSolveException>(() => SolverDatabase.FromBytes(bare));

            // ── Corruption is rejected at load, not deferred to a mid-solve failure ──
            uint nStars = (uint)db.StarCatalog.Count;

            SolverDatabase tampered = Clone(db);
            tampered.StarVectors = db.StarVectors[..(db.StarVectors.Length / 2)];
            Assert.Throws<PlateSolveException>(tampered.Validate); // truncated star_vectors must fail validation

            tampered = Clone(db);
            tampered.StarCatalogIds = [.. db.StarCatalogIds, 0];
            Assert.Throws<PlateSolveException>(tampered.Validate); // over-long star_catalog_ids must fail validation

            tampered = Clone(db);
            PatternEntry[] dense = tampered.PatternCatalog.ToDense();
            int slot = Array.FindIndex(dense, e => !e.IsEmpty);
            Assert.True(slot >= 0, "generated database has at least one pattern");
            dense[slot] = new PatternEntry(nStars, 0, 0, 0, dense[slot].LargestEdge, dense[slot].KeyHash);
            tampered.PatternCatalog = PatternCatalog.FromDense(dense);
            Assert.Throws<PlateSolveException>(tampered.Validate); // pattern entry indexing past the star table

            SolverDatabase binsTampered = Clone(db);
            binsTampered.Props = db.Props with { PatternBins = uint.MaxValue }; // would explode key enumeration
            Assert.Throws<PlateSolveException>(binsTampered.Validate);

            // And end-to-end: a corrupt file either fails to decode or fails validation — it must
            // never load successfully with corrupt indices.
            string badPath = Path.Combine(dir, "temp_db_corrupt.bin");
            tampered.StarVectors = tampered.StarVectors[..3];
            File.WriteAllBytes(badPath, tampered.ToBytes());
            Assert.Throws<PlateSolveException>(() => SolverDatabase.LoadFromFile(badPath));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>Rust <c>db.clone()</c>: the fields a test replaces are swapped, never mutated in place, so a shallow copy suffices.</summary>
    private static SolverDatabase Clone(SolverDatabase db) =>
        new(db.StarCatalog, db.StarVectors, db.StarCatalogIds, db.PatternCatalog, db.Props);
}
