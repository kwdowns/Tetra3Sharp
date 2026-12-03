// Ported to C# from tetra3 0.14.0 (tests/integration_test.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Solver;

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>
/// The databases tetra3's integration tests build from <c>data/gaia_merged.bin</c>, generated once
/// per test run with the C# generator (byte-identical to the oracle's, step 5) and the Rust tests'
/// configurations.
/// </summary>
internal static class GeneratedDatabases
{
    private static readonly Lazy<SolverDatabase> Small20Lazy = new(() => Generate(new GenerateDatabaseConfig
    {
        MaxFovDeg = 20.0f,
        MinFovDeg = null,
        StarMaxMagnitude = 6.0f,
        PatternMaxError = 0.005f,
        LatticeFieldOversampling = 30,
        PatternsPerLatticeField = 25,
        VerificationStarsPerFov = 50,
        MultiscaleStep = 1.5f,
        EpochProperMotionYear = 2025.0,
        CatalogNside = 8,
    }));

    private static readonly Lazy<SolverDatabase> Stat12Lazy = new(() => Generate(Fov12(verificationStarsPerFov: 40, nside: 8)));

    private static readonly Lazy<SolverDatabase> Noisy12Lazy = new(() => Generate(Fov12(verificationStarsPerFov: 60, nside: 16)));

    /// <summary>
    /// The 20° single-scale database of <c>test_generate_and_solve</c>, <c>small_test_db</c>,
    /// the parity and the pattern-budget tests (G ≤ 6, pattern_max_error 0.005).
    /// </summary>
    public static SolverDatabase Small20 => Get(Small20Lazy);

    /// <summary>The 10°-FOV database of <c>test_statistical_1000_random_orientations</c> (<c>profiler_db_config</c>).</summary>
    public static SolverDatabase Stat12 => Get(Stat12Lazy);

    /// <summary>The database of <c>test_statistical_1000_noisy_centroids</c> (verification 60, nside 16).</summary>
    public static SolverDatabase Noisy12 => Get(Noisy12Lazy);

    private static GenerateDatabaseConfig Fov12(uint verificationStarsPerFov, uint nside) => new()
    {
        MaxFovDeg = 12.0f,
        MinFovDeg = null,
        StarMaxMagnitude = 7.0f,
        PatternMaxError = 0.003f,
        LatticeFieldOversampling = 50,
        PatternsPerLatticeField = 100,
        VerificationStarsPerFov = verificationStarsPerFov,
        MultiscaleStep = 1.5f,
        EpochProperMotionYear = 2025.0,
        CatalogNside = nside,
    };

    private static SolverDatabase Get(Lazy<SolverDatabase> db)
    {
        PinnedData.RequireGaia();
        return db.Value;
    }

    private static SolverDatabase Generate(GenerateDatabaseConfig config) =>
        SolverDatabase.GenerateFromGaia(PinnedData.GaiaPath!, config);
}
