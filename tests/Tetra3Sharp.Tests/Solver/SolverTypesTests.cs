// Ported to C# from tetra3 0.14.0 (src/solver/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Solver;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

// The GenerateDatabaseConfig tests of mod.rs. `solve_config_validate` arrives with SolveConfig
// (it needs CameraModel).
public class SolverTypesTests
{
    [Fact]
    public void GenerateConfigValidateAcceptsDefault() => new GenerateDatabaseConfig().Validate();

    public static TheoryData<string> BadConfigs => new()
    {
        "multiscale_step = 1.0", // ln(1) == 0 → infinite divisions
        "pattern_max_error = 0.0", // bins → ∞
        "pattern_max_error = -0.001",
        "verification_stars_per_fov = 0", // divide by zero
        "catalog_nside = 0",
        "max_fov_deg = 0.0",
        "min_fov_deg = Some(40.0)", // > max_fov_deg (30)
        // Ours: the remaining rules.
        "max_fov_deg = 180.0",
        "max_fov_deg = NaN",
        "pattern_max_error = 0.26",
        "catalog_nside = 1025",
        "epoch_proper_motion_year = Some(999.0)",
        "epoch_proper_motion_year = Some(NaN)",
    };

    [Theory]
    [MemberData(nameof(BadConfigs))]
    public void GenerateConfigValidateRejectsBadValues(string change)
    {
        var c = new GenerateDatabaseConfig();
        switch (change)
        {
            case "multiscale_step = 1.0": c.MultiscaleStep = 1.0f; break;
            case "pattern_max_error = 0.0": c.PatternMaxError = 0.0f; break;
            case "pattern_max_error = -0.001": c.PatternMaxError = -0.001f; break;
            case "verification_stars_per_fov = 0": c.VerificationStarsPerFov = 0; break;
            case "catalog_nside = 0": c.CatalogNside = 0; break;
            case "max_fov_deg = 0.0": c.MaxFovDeg = 0.0f; break;
            case "min_fov_deg = Some(40.0)": c.MinFovDeg = 40.0f; break;
            case "max_fov_deg = 180.0": c.MaxFovDeg = 180.0f; break;
            case "max_fov_deg = NaN": c.MaxFovDeg = float.NaN; break;
            case "pattern_max_error = 0.26": c.PatternMaxError = 0.26f; break;
            case "catalog_nside = 1025": c.CatalogNside = 1025; break;
            case "epoch_proper_motion_year = Some(999.0)": c.EpochProperMotionYear = 999.0; break;
            case "epoch_proper_motion_year = Some(NaN)": c.EpochProperMotionYear = double.NaN; break;
            default: throw new ArgumentOutOfRangeException(nameof(change), change, null);
        }
        var ex = Assert.Throws<PlateSolveException>(c.Validate);
        Assert.Equal(PlateSolveErrorKind.InvalidInput, ex.Kind);
    }

    [Fact]
    public void GenerateConfigDefaultsMatchTheCrate()
    {
        var c = new GenerateDatabaseConfig();
        Assert.Equal(30.0f, c.MaxFovDeg);
        Assert.Null(c.MinFovDeg);
        Assert.Null(c.StarMaxMagnitude);
        Assert.Equal(0.001f, c.PatternMaxError);
        Assert.Equal(100u, c.LatticeFieldOversampling);
        Assert.Equal(50u, c.PatternsPerLatticeField);
        Assert.Equal(150u, c.VerificationStarsPerFov);
        Assert.Equal(1.5f, c.MultiscaleStep);
        Assert.Equal(2025.0, c.EpochProperMotionYear);
        Assert.Equal(16u, c.CatalogNside);
    }
}
