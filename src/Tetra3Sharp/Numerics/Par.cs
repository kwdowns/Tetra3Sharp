namespace Tetra3Sharp.Numerics;

/// <summary>
/// The parallel option that replaces tetra3's rayon <c>parallel</c> feature. Work is split into a
/// fixed number of contiguous parts, one per worker, and every reduction runs sequentially in index
/// order afterwards, so the result is bit-identical for every degree of parallelism.
/// </summary>
internal static class Par
{
    /// <summary>
    /// Validate a <c>MaxDegreeOfParallelism</c> value (≥ 1, or −1 for every core) and return the
    /// number of workers it means.
    /// </summary>
    public static int Workers(int maxDegreeOfParallelism, string paramName = "maxDegreeOfParallelism")
    {
        if (maxDegreeOfParallelism == -1) return Environment.ProcessorCount;
        if (maxDegreeOfParallelism < 1)
        {
            throw new ArgumentOutOfRangeException(paramName, maxDegreeOfParallelism, "must be at least 1, or -1 for every processor");
        }
        return maxDegreeOfParallelism;
    }

    /// <summary>Part <paramref name="i"/> of <paramref name="parts"/> of the range <c>[0, n)</c>: <c>[start, end)</c>.</summary>
    public static (int Start, int End) Chunk(int n, int parts, int i) =>
        ((int)((long)n * i / parts), (int)((long)n * (i + 1) / parts));

    /// <summary>Run <c>body(i)</c> for <c>i</c> in <c>[0, parts)</c> on up to <paramref name="parts"/> threads.</summary>
    public static void For(int parts, Action<int> body)
    {
        if (parts <= 1)
        {
            if (parts == 1) body(0);
            return;
        }
        Parallel.For(0, parts, new ParallelOptions { MaxDegreeOfParallelism = parts }, body);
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
