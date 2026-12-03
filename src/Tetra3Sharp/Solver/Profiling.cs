// Ported to C# from tetra3 0.14.0 (src/solver/profiling.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Lightweight solver profiling (tetra3 <c>solver/profiling.rs</c> and the <c>timed!</c> macro).
/// Accumulation is per thread, per <see cref="ProfileBucket"/>: total nanoseconds and an operation
/// count. The public switch and reports are <see cref="SolverProfiling"/>.
/// </summary>
/// <remarks>
/// C# differences: Rust compiles the instrumentation in only with the <c>profile</c> cargo feature;
/// here it is always compiled and gated by the static <see cref="Enabled"/> switch. Off, every site
/// costs one static read and a branch, and nothing is allocated; the per-thread accumulator array is
/// created on a thread's first record while profiling is on. Rust keeps a <c>HashMap</c> keyed by
/// bucket name; here it is a fixed array indexed by bucket, with a flag for buckets that were touched.
/// </remarks>
internal static class Profiling
{
    /// <summary>The switch (<see cref="SolverProfiling.Enabled"/>).</summary>
    internal static bool Enabled;

    [ThreadStatic]
    private static Accumulator[]? t_acc;

    private const int BucketCount = (int)ProfileBucket.WcsReassocStars + 1;

    /// <summary>
    /// Start of a <c>timed!</c> span: the timestamp when profiling is on, else 0 (and
    /// <see cref="Stop"/> then records nothing, even if profiling was switched on in between).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long Start() => Enabled ? Stopwatch.GetTimestamp() : 0;

    /// <summary>End of a <c>timed!</c> span: adds the elapsed time and one operation to <paramref name="bucket"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Stop(ProfileBucket bucket, long start)
    {
        if (start != 0) RecordElapsed(bucket, start);
    }

    /// <summary><c>count</c>: increment <paramref name="bucket"/>'s operation count by <paramref name="n"/> without adding time.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Count(ProfileBucket bucket, ulong n)
    {
        if (Enabled) Record(bucket, 0, n);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RecordElapsed(ProfileBucket bucket, long start)
    {
        // Whole nanoseconds, as Rust's elapsed().as_nanos() (TimeSpan's 100 ns ticks would truncate the
        // short spans to zero where the timestamp is finer, e.g. 1 ns on Linux).
        ulong ticks = (ulong)(Stopwatch.GetTimestamp() - start);
        ulong ns = Stopwatch.Frequency == 1_000_000_000L
            ? ticks
            : (ulong)((UInt128)ticks * 1_000_000_000UL / (ulong)Stopwatch.Frequency);
        Record(bucket, ns, 1);
    }

    /// <summary><c>record</c>: add <paramref name="ns"/> nanoseconds and <paramref name="count"/> operations to <paramref name="bucket"/>.</summary>
    public static void Record(ProfileBucket bucket, ulong ns, ulong count)
    {
        Accumulator[] acc = t_acc ??= new Accumulator[BucketCount];
        ref Accumulator e = ref acc[(int)bucket];
        e.Nanoseconds += ns;
        e.Count += count;
        e.Touched = true;
    }

    /// <summary><c>reset</c>: clear all accumulated buckets on this thread.</summary>
    public static void Reset()
    {
        if (t_acc is Accumulator[] acc) Array.Clear(acc);
    }

    /// <summary><c>snapshot</c>: the touched buckets of this thread, in <see cref="ProfileBucket"/> order.</summary>
    public static SolverProfilingBucket[] Snapshot()
    {
        if (t_acc is not Accumulator[] acc) return [];
        var list = new List<SolverProfilingBucket>(acc.Length);
        for (int i = 0; i < acc.Length; i++)
        {
            if (acc[i].Touched) list.Add(new SolverProfilingBucket(SolverProfiling.BucketName((ProfileBucket)i), acc[i].Nanoseconds, acc[i].Count));
        }
        return [.. list];
    }

    private struct Accumulator
    {
        public ulong Nanoseconds;
        public ulong Count;
        public bool Touched;
    }
}
