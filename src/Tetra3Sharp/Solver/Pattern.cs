// Ported to C# from tetra3 0.14.0 (src/solver/pattern.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Pattern key computation, hashing, and hash-table operations.
/// </summary>
/// <remarks>
/// A "pattern" is a group of 4 stars. Its geometric signature is derived from the 6 pairwise edge
/// angles (C(4,2) = 6). The 5 smallest edges are divided by the largest to produce 5 edge ratios in
/// [0, 1], which are then quantized into bins to form the pattern key. The pattern key is hashed
/// into a compact table using open addressing with quadratic probing (following tetra3's default
/// for in-memory databases).
/// </remarks>
internal static class Pattern
{
    /// <summary>Number of stars in each pattern.</summary>
    public const int PatternSize = 4;

    /// <summary>Number of pairwise edges: C(4,2) = 6.</summary>
    public const int NumEdges = 6;

    /// <summary>Number of edge ratios (all edges except the largest): 6 - 1 = 5.</summary>
    public const int NumEdgeRatios = 5;

    /// <summary>Multiplicative hash constant from tetra3 (Knuth's golden-ratio hash).</summary>
    private const ulong MagicRand = 2654435761;

    // ── Angle / distance conversions on the unit sphere ──

    /// <summary>Euclidean distance between two points on the unit sphere → center angle (radians).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float AngleFromDistance(float dist) => 2.0f * MathF.Asin(Math.Clamp(0.5f * dist, -1.0f, 1.0f));

    // ── Edge-angle computation ──

    /// <summary>Euclidean distance between two 3-vectors (plain, not compensated).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Vec3Dist(in Vec3f a, in Vec3f b)
    {
        float dx = a.X - b.X;
        float dy = a.Y - b.Y;
        float dz = a.Z - b.Z;
        return MathF.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
    }

    /// <summary>
    /// Compute the 6 pairwise edge angles between 4 star unit-vectors into <paramref name="edges"/>,
    /// sorted ascending.
    /// </summary>
    /// <remarks>
    /// Rust's <c>sort_unstable_by</c> on 6 elements ends in <c>insertion_sort_shift_left</c> (slices of
    /// 20 or fewer; an already-sorted or strictly descending run gives the same result), shifting while
    /// <c>partial_cmp == Less</c>. The stable insertion sort with <see cref="PartialOrderF32"/> makes the
    /// same comparisons, so the order is identical for every input, NaN included.
    /// </remarks>
    public static void ComputeSortedEdgeAngles(ReadOnlySpan<Vec3f> vectors, Span<float> edges)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(vectors.Length, PatternSize, nameof(vectors));
        ArgumentOutOfRangeException.ThrowIfNotEqual(edges.Length, NumEdges, nameof(edges));
        int idx = 0;
        for (int i = 0; i < PatternSize; i++)
        {
            for (int j = i + 1; j < PatternSize; j++)
            {
                edges[idx] = AngleFromDistance(Vec3Dist(vectors[i], vectors[j]));
                idx++;
            }
        }
        // Sort ascending (smallest edge first, largest last).
        StableSort.InsertionSort(edges, default(PartialOrderF32));
    }

    /// <summary>Given 6 sorted edge angles, compute 5 edge ratios (each divided by the largest).</summary>
    public static void ComputeEdgeRatios(ReadOnlySpan<float> sortedEdges, Span<float> ratios)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(sortedEdges.Length, NumEdges, nameof(sortedEdges));
        ArgumentOutOfRangeException.ThrowIfNotEqual(ratios.Length, NumEdgeRatios, nameof(ratios));
        float largest = sortedEdges[NumEdges - 1];
        ratios.Clear();
        if (largest > 0.0f)
        {
            for (int i = 0; i < NumEdgeRatios; i++)
            {
                ratios[i] = sortedEdges[i] / largest;
            }
        }
    }

    // ── Pattern key quantization and hashing ──

    /// <summary>
    /// Quantize edge ratios into integer bins, forming the pattern key. <c>(r * bins as f32) as u32</c>:
    /// an f32 multiply, then Rust's saturating truncation (NaN and negatives → 0).
    /// </summary>
    public static void ComputePatternKey(ReadOnlySpan<float> edgeRatios, uint bins, Span<uint> key)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(edgeRatios.Length, NumEdgeRatios, nameof(edgeRatios));
        ArgumentOutOfRangeException.ThrowIfNotEqual(key.Length, NumEdgeRatios, nameof(key));
        float binsF = bins;
        for (int i = 0; i < NumEdgeRatios; i++)
        {
            key[i] = RustMath.ToU32Sat(edgeRatios[i] * binsF);
        }
    }

    /// <summary>
    /// Hash a pattern key to a u64 using the polynomial hash from tetra3:
    /// <c>hash = sum(key[i] * bins^i)</c> (wrapping u64 arithmetic).
    /// </summary>
    public static ulong ComputePatternKeyHash(ReadOnlySpan<uint> key, uint bins)
    {
        ulong bins64 = bins;
        ulong hash = 0;
        ulong factor = 1;
        foreach (uint k in key)
        {
            hash = unchecked(hash + (k * factor));
            factor = unchecked(factor * bins64);
        }
        return hash;
    }

    /// <summary>
    /// Map a pattern key hash to a table index: <c>(hash * MAGIC_RAND) % table_size</c>, with a
    /// wrapping multiply. Throws <see cref="DivideByZeroException"/> for a zero table size (Rust panics).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong HashToIndex(ulong hash, ulong tableSize) => unchecked(hash * MagicRand) % tableSize;

    // ── Pattern centroid ordering ──

    /// <summary>
    /// Sort a pattern's star indices by each star's Euclidean distance from the pattern centroid
    /// (average position). This produces a canonical ordering that is invariant to the input star
    /// order, allowing image patterns to be matched against catalog patterns.
    /// <paramref name="vecOf"/> maps an index to its unit vector (e.g. into a star-vector table or a
    /// local 4-vector array).
    /// </summary>
    /// <remarks>
    /// The sort is stable (Rust <c>sort_by</c>): equal distances keep the input order. Rust recomputes
    /// each distance inside the comparator; the values are deterministic, so precomputing the four
    /// squared distances and insertion-sorting (what Rust's stable sort does for 4 elements) gives the
    /// same permutation for every input, NaN included (the shift test is <c>d &lt; dist[j]</c>, i.e.
    /// Rust's <c>partial_cmp == Less</c>).
    /// </remarks>
    public static void SortPatternByCentroidDistance<T, TSource>(Span<T> pattern, TSource vecOf)
        where TSource : IPatternVectorSource<T>
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(pattern.Length, PatternSize, nameof(pattern));
        float cx = 0.0f;
        float cy = 0.0f;
        float cz = 0.0f;
        for (int i = 0; i < PatternSize; i++)
        {
            Vec3f v = vecOf.VectorOf(pattern[i]);
            cx += v.X;
            cy += v.Y;
            cz += v.Z;
        }
        cx /= PatternSize;
        cy /= PatternSize;
        cz /= PatternSize;

        Span<float> dist = stackalloc float[PatternSize];
        for (int i = 0; i < PatternSize; i++)
        {
            Vec3f v = vecOf.VectorOf(pattern[i]);
            float ex = v.X - cx;
            float ey = v.Y - cy;
            float ez = v.Z - cz;
            dist[i] = (ex * ex) + (ey * ey) + (ez * ez);
        }

        // Stable insertion sort of (dist, element) by dist under partial_cmp(..).unwrap_or(Equal).
        for (int i = 1; i < PatternSize; i++)
        {
            float d = dist[i];
            T x = pattern[i];
            int j = i - 1;
            while (j >= 0 && d < dist[j])
            {
                dist[j + 1] = dist[j];
                pattern[j + 1] = pattern[j];
                j--;
            }
            dist[j + 1] = d;
            pattern[j + 1] = x;
        }
    }

    /// <summary>Convenience overload: <c>uint</c> star indices into a star-vector table.</summary>
    public static unsafe void SortPatternByCentroidDistance(Span<uint> pattern, ReadOnlySpan<Vec3f> vectors)
    {
        fixed (Vec3f* v = vectors)
        {
            SortPatternByCentroidDistance(pattern, new SpanVectorSourceU32(v, vectors.Length));
        }
    }

    // ── Prime utilities for hash table sizing ──

    /// <summary>6k±1 trial division.</summary>
    public static bool IsPrime(ulong n)
    {
        if (n < 2) return false;
        if (n == 2 || n == 3) return true;
        if (n % 2 == 0 || n % 3 == 0) return false;
        ulong i = 5;
        while (unchecked(i * i) <= n)
        {
            if (n % i == 0 || n % (i + 2) == 0) return false;
            i += 6;
        }
        return true;
    }

    /// <summary>Return the smallest prime ≥ n.</summary>
    public static ulong NextPrime(ulong n)
    {
        if (n <= 2) return 2;
        ulong candidate = n | 1; // ensure odd
        while (!IsPrime(candidate))
        {
            candidate += 2;
        }
        return candidate;
    }
}
