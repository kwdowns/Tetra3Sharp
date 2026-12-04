using System.Diagnostics;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Monotonic clock for the solve path. All solver timing — the
/// <see cref="SolveConfig.SolveTimeoutMs"/> check and the reported solve time — goes through it.
/// A value type over <see cref="Stopwatch.GetTimestamp"/>: reading it never allocates.
/// </summary>
internal readonly struct SolveClock
{
    private readonly long _start;

    private SolveClock(long start) => _start = start;

    /// <summary>The current time.</summary>
    public static SolveClock Now() => new(Stopwatch.GetTimestamp());

    /// <summary>Milliseconds since this instant: the elapsed seconds as a float, times 1000.</summary>
    public float ElapsedMs() => (float)Stopwatch.GetElapsedTime(_start).TotalSeconds * 1000.0f;
}
