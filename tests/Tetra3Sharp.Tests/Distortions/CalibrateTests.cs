// Ported to C# from tetra3 0.14.0 (src/distortion/calibrate.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Distortions;

/// <summary>The <c>calibrate.rs</c> unit test, plus C#-only checks of the input validation.</summary>
public sealed class CalibrateTests
{
    [Fact]
    public void CalibrateConfigDefaults()
    {
        var cfg = new CalibrateConfig();
        Assert.Equal(DistortionModelType.Polynomial(4), cfg.Model);
        Assert.Equal(20u, cfg.MaxIterations);
        Assert.True(Math.Abs(cfg.SigmaClip - 3.0) < 1e-12);
        Assert.True(Math.Abs(cfg.ConvergenceThresholdPx - 0.01) < 1e-12);
    }

    // ── C#-only ──

    [Fact]
    public void ModelTypeDebugText()
    {
        Assert.Equal("Polynomial { order: 4 }", DistortionModelType.Default.ToString());
        Assert.Equal("Radial", DistortionModelType.Radial.ToString());
        Assert.Equal(DistortionModelKind.Radial, DistortionModelType.Radial.Kind);
        Assert.Equal(3u, DistortionModelType.Polynomial(3).Order);
    }

    [Fact]
    public void RejectsBadInputBeforeFitting()
    {
        OracleDatabases.Require();
        SolverDatabase db = OracleDatabases.T3db;
        var failed = new SolveResult(null, SolveStatus.NoMatch, 0.0f);
        var e = Assert.Throws<Tetra3Exception>(() => db.CalibrateCamera([failed], [[]], 1280, 720));
        Assert.Equal("calibrate_camera: no successful solves in input", e.Detail);
        e = Assert.Throws<Tetra3Exception>(() => db.CalibrateCamera([failed, failed], [[]], 1280, 720));
        Assert.Equal("calibrate_camera: solve_results (2) and centroids (1) must have the same length", e.Detail);
        e = Assert.Throws<Tetra3Exception>(() => db.CalibrateCamera([failed], [[]], 1280, 720, new CalibrateConfig { Model = DistortionModelType.Polynomial(7) }));
        Assert.Equal("calibrate_camera: polynomial order must be in [2, 6], got 7", e.Detail);
        Assert.Throws<ArgumentOutOfRangeException>(() => db.CalibrateCamera([failed], [[]], 0, 720));
    }
}
