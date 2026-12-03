namespace Tetra3Sharp;

/// <summary>
/// One profiling bucket of <see cref="SolverProfiling.Snapshot"/>: its name (one of the
/// <see cref="SolverProfiling"/> constants), total time in nanoseconds (0 for count-only buckets)
/// and operation count. tetra3's <c>(&amp;str, u128, u64)</c> triple.
/// </summary>
public readonly record struct SolverProfilingBucket(string Bucket, ulong TotalNanoseconds, ulong Count);
