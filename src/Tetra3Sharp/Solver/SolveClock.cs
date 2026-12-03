// Ported to C# from tetra3 0.14.0 (src/solver/clock.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Diagnostics;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Monotonic clock for the solve path (tetra3 <c>Instant</c>). All solver timing — the
/// <see cref="SolveConfig.SolveTimeoutMs"/> check and the reported solve time — goes through it.
/// A value type over <see cref="Stopwatch.GetTimestamp"/>: reading it never allocates.
/// </summary>
internal readonly struct SolveClock
{
    private readonly long _start;

    private SolveClock(long start) => _start = start;

    /// <summary><c>Instant::now()</c>.</summary>
    public static SolveClock Now() => new(Stopwatch.GetTimestamp());

    /// <summary><c>elapsed_ms(t0)</c>: <c>t0.elapsed().as_secs_f32() * 1000.0</c>.</summary>
    public float ElapsedMs() => (float)Stopwatch.GetElapsedTime(_start).TotalSeconds * 1000.0f;
}
