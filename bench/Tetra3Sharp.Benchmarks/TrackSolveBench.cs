using System.Globalization;
using System.Text.Json;
using BenchmarkDotNet.Attributes;
using Tetra3Sharp;
using Tetra3Sharp.Format;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp.Benchmarks;

/// <summary>
/// Tracking re-solve (category PlateSolve): the 10 Hz path once locked. Same
/// database and golden frames as <see cref="SolveBench"/>, solvable frames only: <c>f01_sky</c>,
/// <c>f08_sky</c> (parity flipped) and <c>f15_sky</c> (1280×720). Setup solves the frame
/// lost-in-space, then each iteration re-solves it with a strict hint 0.1° off the solution (one
/// 10 Hz step of a 1°/s slew) on the solved camera model (refined focal length and parity),
/// hint uncertainty 1°. 0 B allocated per solve is expected.
/// </summary>
[MemoryDiagnoser]
[BenchmarkCategory("PlateSolve")]
public class TrackSolveBench
{
    private string _path = null!;
    private PlateSolveDatabase _db = null!;
    private PlateSolver _solver = null!;
    private ImageCentroid[] _centroids = null!;
    private SolveConfig _config = null!;

    [Params("f01_sky", "f08_sky", "f15_sky")]
    public string Frame { get; set; } = "f01_sky";

    [GlobalSetup]
    public void Setup()
    {
        (_db, _path) = SolveBenchData.OpenDatabase("tracksolvebench");
        _solver = _db.CreateSolver();
        (_centroids, uint w, uint h) = SolveBenchData.LoadFrame(Frame);
        SolveConfig lis = SolveConfig.Create(Tetra3Sharp.Numerics.RustMath.ToRadians(8.9f), w, h);
        lis.FovMaxErrorRad = Tetra3Sharp.Numerics.RustMath.ToRadians(0.5f);
        lis.SolveTimeoutMs = null;
        lis.MaxPatternsChecked = 200_000;
        SolveResult r = _solver.SolveFromCentroids(_centroids, lis);
        if (!r.IsSuccess) throw new InvalidOperationException($"{Frame}: lost-in-space setup solve failed ({r.Status})");

        // Hint: the solution rotated 0.1° about a fixed oblique axis (q_perturb · q).
        QuaternionF q = r.Solution!.Quaternion;
        float half = 0.5f * (0.1f * MathF.PI / 180.0f);
        float s = MathF.Sin(half) / MathF.Sqrt(3.0f);
        float c = MathF.Cos(half);
        var hint = new QuaternionF(
            (c * q.W) - (s * q.X) - (s * q.Y) - (s * q.Z),
            (c * q.X) + (s * q.W) + (s * q.Z) - (s * q.Y),
            (c * q.Y) + (s * q.W) + (s * q.X) - (s * q.Z),
            (c * q.Z) + (s * q.W) + (s * q.Y) - (s * q.X));
        _config = SolveConfig.WithCameraModel(r.Solution.CameraModel);
        _config.AttitudeHint = hint;
        _config.HintUncertaintyRad = Tetra3Sharp.Numerics.RustMath.ToRadians(1.0f);
        _config.StrictHint = true;
        _config.SolveTimeoutMs = null;
        if (!_solver.SolveFromCentroids(_centroids, _config).IsSuccess) throw new InvalidOperationException($"{Frame}: tracking setup solve failed");
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _db.Dispose();
        File.Delete(_path);
    }

    /// <summary>One strict hinted (tracking) solve.</summary>
    [Benchmark]
    public bool SolveTracking() => _solver.SolveFromCentroids(_centroids, _config).IsSuccess;
}
