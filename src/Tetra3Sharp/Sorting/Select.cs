using System.Numerics;
using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Sorting;

/// <summary>
/// In-place selection, the counterpart of Rust's <c>select_nth_unstable_by</c>.
/// After <c>Nth(v, k)</c>, <c>v[k]</c> is the element a full sort would put there, everything left of
/// it compares ≤ and everything right of it compares ≥. The permutation inside each side is not
/// Rust's: it cannot be bit-identical by
/// construction. Most callers read only <c>v[k]</c> and side extrema, where it is unobservable, but
/// two read the whole permuted slice in order: the f64 σ sums of the CCL background
/// (<c>Ccl.EstimateBackgroundFinite</c>, ccl.rs) and of the fast-path grid
/// (<c>BackgroundGrid.Build</c>, mod.rs). There the summation order differs from Rust, so σ can
/// differ in the last f64 bit (and, at a rounding boundary, by 1 f32 ulp). The centroid gates
/// (extract_synth, extract_sizes) assert σ to 1e-6 relative and measure it bit-equal on their
/// frames; that is evidence on those frames, not a guarantee.
/// Introselect: median-of-three quickselect with a three-way partition (linear on all-equal
/// input), insertion sort on short ranges, and a heapsort fallback once the depth budget is spent.
/// </summary>
internal static class Select
{
    private const int SmallRange = 16;

    /// <summary><c>v.select_nth_unstable_by(k, f32::total_cmp)</c>; returns <c>v[k]</c>.</summary>
    public static float Nth(Span<float> v, int k) => Nth(v, k, default(TotalOrderComparer));

    /// <summary><c>v.select_nth_unstable_by(k, f64::total_cmp)</c>; returns <c>v[k]</c>.</summary>
    public static double Nth(Span<double> v, int k) => Nth(v, k, default(TotalOrderComparer));

    /// <summary>Selects index <paramref name="k"/> under <paramref name="cmp"/>, which must be a total order.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="k"/> is not an index of <paramref name="v"/> (Rust panics).</exception>
    public static T Nth<T, TCmp>(Span<T> v, int k, TCmp cmp)
        where TCmp : IComparer<T>
    {
        ArgumentOutOfRangeException.ThrowIfNegative(k);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(k, v.Length);

        int lo = 0;
        int hi = v.Length - 1;
        int depth = 2 * BitOperations.Log2((uint)v.Length);

        while (hi - lo > SmallRange)
        {
            if (depth-- == 0)
            {
                HeapSort(v.Slice(lo, hi - lo + 1), cmp);
                return v[k];
            }

            T pivot = MedianOfThree(v, lo, lo + ((hi - lo) >> 1), hi, cmp);

            // Three-way partition: [lo, lt) < pivot, [lt, gt] == pivot, (gt, hi] > pivot.
            int lt = lo;
            int gt = hi;
            int i = lo;
            while (i <= gt)
            {
                int c = cmp.Compare(v[i], pivot);
                if (c < 0)
                {
                    (v[lt], v[i]) = (v[i], v[lt]);
                    lt++;
                    i++;
                }
                else if (c > 0)
                {
                    (v[gt], v[i]) = (v[i], v[gt]);
                    gt--;
                }
                else
                {
                    i++;
                }
            }

            if (k < lt)
            {
                hi = lt - 1;
            }
            else if (k > gt)
            {
                lo = gt + 1;
            }
            else
            {
                return v[k];
            }
        }

        InsertionSort(v.Slice(lo, hi - lo + 1), cmp);
        return v[k];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static T MedianOfThree<T, TCmp>(Span<T> v, int a, int b, int c, TCmp cmp)
        where TCmp : IComparer<T>
    {
        if (cmp.Compare(v[b], v[a]) < 0) (v[a], v[b]) = (v[b], v[a]);
        if (cmp.Compare(v[c], v[b]) < 0)
        {
            (v[b], v[c]) = (v[c], v[b]);
            if (cmp.Compare(v[b], v[a]) < 0) (v[a], v[b]) = (v[b], v[a]);
        }
        return v[b];
    }

    private static void InsertionSort<T, TCmp>(Span<T> s, TCmp cmp)
        where TCmp : IComparer<T>
    {
        for (int i = 1; i < s.Length; i++)
        {
            T x = s[i];
            int j = i - 1;
            while (j >= 0 && cmp.Compare(s[j], x) > 0)
            {
                s[j + 1] = s[j];
                j--;
            }
            s[j + 1] = x;
        }
    }

    private static void HeapSort<T, TCmp>(Span<T> s, TCmp cmp)
        where TCmp : IComparer<T>
    {
        int n = s.Length;
        for (int i = (n >> 1) - 1; i >= 0; i--) SiftDown(s, i, n, cmp);
        for (int end = n - 1; end > 0; end--)
        {
            (s[0], s[end]) = (s[end], s[0]);
            SiftDown(s, 0, end, cmp);
        }
    }

    private static void SiftDown<T, TCmp>(Span<T> s, int root, int n, TCmp cmp)
        where TCmp : IComparer<T>
    {
        while (true)
        {
            int child = (2 * root) + 1;
            if (child >= n) return;
            if (child + 1 < n && cmp.Compare(s[child], s[child + 1]) < 0) child++;
            if (cmp.Compare(s[root], s[child]) >= 0) return;
            (s[root], s[child]) = (s[child], s[root]);
            root = child;
        }
    }
}
