using System.Runtime.ExceptionServices;

namespace Tetra3Sharp;

/// <summary>
/// The parallel option that replaces tetra3's rayon <c>parallel</c> feature. Work is split into a
/// fixed number of contiguous parts, one per worker, and every reduction runs sequentially in index
/// order afterwards, so the result is bit-identical for every degree of parallelism.
/// </summary>
internal static class ParallelParts
{
    /// <summary>
    /// Validate a <c>MaxDegreeOfParallelism</c> value (≥ 1, or −1 for every core) and return the
    /// number of workers it means: at most <see cref="Environment.ProcessorCount"/>, so a huge value
    /// (e.g. <c>int.MaxValue</c>) cannot create one scratch set per row or region.
    /// </summary>
    public static int Workers(int maxDegreeOfParallelism, string paramName = "maxDegreeOfParallelism")
    {
        if (maxDegreeOfParallelism == -1) return Environment.ProcessorCount;
        if (maxDegreeOfParallelism < 1)
        {
            throw new ArgumentOutOfRangeException(paramName, maxDegreeOfParallelism, "must be at least 1, or -1 for every processor");
        }
        return Clamp(maxDegreeOfParallelism);
    }

    /// <summary>A worker count limited to <c>[1, Environment.ProcessorCount]</c>.</summary>
    public static int Clamp(int workers) => Math.Clamp(workers, 1, Math.Max(Environment.ProcessorCount, 1));

    /// <summary>
    /// Parts for <paramref name="n"/> items: at most <paramref name="workers"/> (clamped to the
    /// processor count), and few enough that each part has at least <paramref name="minPerPart"/> items.
    /// </summary>
    public static int Parts(int n, int workers, int minPerPart = 1)
    {
        long byItems = Math.Max((long)n / Math.Max(minPerPart, 1), 1);
        return (int)Math.Min(Clamp(workers), byItems);
    }

    /// <summary>Part <paramref name="i"/> of <paramref name="parts"/> of the range <c>[0, n)</c>: <c>[start, end)</c>.</summary>
    public static (int Start, int End) Chunk(int n, int parts, int i) =>
        ((int)((long)n * i / parts), (int)((long)n * (i + 1) / parts));

    /// <summary>
    /// Run <c>body(i)</c> for <c>i</c> in <c>[0, parts)</c> on up to <paramref name="parts"/> threads
    /// (at most the processor count). An exception thrown by a part is rethrown as itself (the first
    /// one, with its stack trace), not wrapped in an <see cref="AggregateException"/>.
    /// </summary>
    public static void For(int parts, Action<int> body)
    {
        if (parts <= 1)
        {
            if (parts == 1) body(0);
            return;
        }
        try
        {
            Parallel.For(0, parts, new ParallelOptions { MaxDegreeOfParallelism = Clamp(parts) }, body);
        }
        catch (AggregateException e) when (e.InnerExceptions.Count > 0)
        {
            ExceptionDispatchInfo.Capture(e.InnerExceptions[0]).Throw();
            throw;
        }
    }

    /// <summary>Grow <paramref name="a"/> to hold at least <paramref name="n"/> slots (contents not kept).</summary>
    public static void EnsureSlots<T>(ref T[] a, int n)
        where T : class, new()
    {
        if (a.Length >= n) return;
        int old = a.Length;
        Array.Resize(ref a, n);
        for (int i = old; i < n; i++) a[i] = new T();
    }
}
