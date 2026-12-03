using System.Globalization;
using System.Text.Json;
using BenchmarkDotNet.Attributes;
using Tetra3Sharp;
using Tetra3Sharp.Format;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp.Benchmarks;

/// <summary>
/// Lost-in-space solve from centroids (category PlateSolve) on the
/// memory-mapped oracle database <c>band-g8.0</c> (converted to SLDB in setup), with the oracle's
/// centroids for frames of <c>tests/Tetra3Sharp.Tests/Oracle/solve_fresh30.json</c>: clean
/// sky (<c>f01_sky</c>), parity-flipped (<c>f08_sky</c>), and two unsolvable random-dot fields that
/// exhaust the search (<c>g05_dots20</c>: C(22,4) patterns; <c>g06_dots60</c>: C(24,4) = 10 626) — the
/// give-up time the second pass bounds. Gate kwargs (fov 8.9° ± 0.5°, 200 000-pattern budget, no
/// wall-clock limit); 0 B allocated per solve is expected. Overrides: <c>TETRA3_BENCH_T3DB</c>,
/// <c>TETRA3_BENCH_SOLVE_GOLDEN</c> (the golden's path, e.g. on the Pi).
/// </summary>
[MemoryDiagnoser]
[BenchmarkCategory("PlateSolve")]
public class SolveBench
{
    private string _path = null!;
    private PlateSolveDatabase _db = null!;
    private PlateSolver _solver = null!;
    private ImageCentroid[] _centroids = null!;
    private SolveConfig _config = null!;

    [Params("f01_sky", "f08_sky", "g05_dots20", "g06_dots60")]
    public string Frame { get; set; } = "f01_sky";

    [GlobalSetup]
    public void Setup()
    {
        (_db, _path) = SolveBenchData.OpenDatabase("solvebench");
        _solver = _db.CreateSolver();

        (_centroids, uint w, uint h) = SolveBenchData.LoadFrame(Frame);
        _config = SolveConfig.Create(Tetra3Sharp.Numerics.RustMath.ToRadians(8.9f), w, h);
        _config.FovMaxErrorRad = Tetra3Sharp.Numerics.RustMath.ToRadians(0.5f);
        _config.SolveTimeoutMs = null;
        _config.MaxPatternsChecked = 200_000;
        // Warm the solver's pooled buffers.
        _solver.SolveFromCentroids(_centroids, _config);
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _db.Dispose();
        File.Delete(_path);
    }

    /// <summary>One lost-in-space solve (success, or the full no-match exhaustion).</summary>
    [Benchmark]
    public bool SolveFromCentroids() => _solver.SolveFromCentroids(_centroids, _config).IsSuccess;
}
