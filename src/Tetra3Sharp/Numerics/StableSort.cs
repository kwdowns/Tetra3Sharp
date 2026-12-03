using System.Buffers;
using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Numerics;

/// <summary>
/// Stable sorts standing in for Rust's <c>sort_by</c> / <c>sort_by_key</c>. The BCL's
/// sorts are unstable introsorts and can throw on a comparer that is inconsistent under NaN, so
/// these are our own: insertion sort up to <see cref="InsertionThreshold"/> elements, otherwise a
/// top-down merge sort that always takes the left run on ties. The result is the unique
/// (key, original index) order whenever the comparer is a consistent preorder, which is exactly
/// what Rust's stable sort produces. Comparers are pluggable struct types (see
/// <see cref="PartialOrderF32"/>), because tetra3's call sites mostly use
/// <c>partial_cmp(..).unwrap_or(Equal)</c>, which ties −0 with +0.
/// </summary>
internal static class StableSort
{
    /// <summary>Ranges up to this length are insertion-sorted.</summary>
    public const int InsertionThreshold = 20;

    /// <summary>Stable sort of <paramref name="items"/>; scratch comes from <see cref="ArrayPool{T}"/>.</summary>
    public static void Sort<T, TCmp>(Span<T> items, TCmp cmp)
        where TCmp : IComparer<T>
    {
        if (items.Length <= InsertionThreshold)
        {
            InsertionSort(items, cmp);
            return;
        }

        T[] rented = ArrayPool<T>.Shared.Rent(items.Length);
        try
        {
            MergeSort(items, rented.AsSpan(0, items.Length), cmp);
        }
        finally
        {
            ArrayPool<T>.Shared.Return(rented, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
        }
    }

    /// <summary>Stable sort using caller-owned <paramref name="scratch"/> (at least <c>items.Length</c> long); never allocates.</summary>
    public static void Sort<T, TCmp>(Span<T> items, Span<T> scratch, TCmp cmp)
        where TCmp : IComparer<T>
    {
        if (items.Length <= InsertionThreshold)
        {
            InsertionSort(items, cmp);
            return;
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(scratch.Length, items.Length);
        MergeSort(items, scratch[..items.Length], cmp);
    }

    /// <summary>Stable insertion sort: an element moves left only past strictly greater elements.</summary>
    public static void InsertionSort<T, TCmp>(Span<T> s, TCmp cmp)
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

    /// <summary>
    /// Writes 0..n−1 into <paramref name="indices"/> and sorts them by (<c>keys[i]</c> under
    /// <paramref name="keyCmp"/>, then <c>i</c>): the argsort a Rust <c>sort_by</c> over indices produces.
    /// </summary>
    public static unsafe void SortIndicesByKey<TKey, TKeyCmp>(ReadOnlySpan<TKey> keys, Span<int> indices, Span<int> scratch, TKeyCmp keyCmp)
        where TKey : unmanaged
        where TKeyCmp : IComparer<TKey>
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(indices.Length, keys.Length);
        for (int i = 0; i < indices.Length; i++) indices[i] = i;
        fixed (TKey* k = keys)
        {
            Sort(indices, scratch, new KeyThenIndex<TKey, TKeyCmp>(k, keyCmp));
        }
    }

    /// <summary><see cref="SortIndicesByKey{TKey, TKeyCmp}(ReadOnlySpan{TKey}, Span{int}, Span{int}, TKeyCmp)"/> with pooled scratch.</summary>
    public static unsafe void SortIndicesByKey<TKey, TKeyCmp>(ReadOnlySpan<TKey> keys, Span<int> indices, TKeyCmp keyCmp)
        where TKey : unmanaged
        where TKeyCmp : IComparer<TKey>
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(indices.Length, keys.Length);
        for (int i = 0; i < indices.Length; i++) indices[i] = i;
        fixed (TKey* k = keys)
        {
            Sort(indices, new KeyThenIndex<TKey, TKeyCmp>(k, keyCmp));
        }
    }

    /// <summary>
    /// Compares indices by key, then by index: a strict total order whenever the key comparer is a preorder.
    /// Holds a pointer to keys pinned by the caller (a plain struct, so it is a valid generic argument on
    /// runtimes without by-ref-like generics); indices are 0..n−1 by construction.
    /// </summary>
    public readonly unsafe struct KeyThenIndex<TKey, TKeyCmp> : IComparer<int>
        where TKey : unmanaged
        where TKeyCmp : IComparer<TKey>
    {
        private readonly TKey* _keys;
        private readonly TKeyCmp _cmp;

        public KeyThenIndex(TKey* keys, TKeyCmp cmp)
        {
            _keys = keys;
            _cmp = cmp;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Compare(int x, int y)
        {
            int c = _cmp.Compare(_keys[x], _keys[y]);
            return c != 0 ? c : x.CompareTo(y);
        }
    }

    private static void MergeSort<T, TCmp>(Span<T> s, Span<T> scratch, TCmp cmp)
        where TCmp : IComparer<T>
    {
        if (s.Length <= InsertionThreshold)
        {
            InsertionSort(s, cmp);
            return;
        }

        int mid = s.Length >> 1;
        MergeSort(s[..mid], scratch[..mid], cmp);
        MergeSort(s[mid..], scratch[mid..], cmp);

        // Already in order: the left run's last element is not greater than the right run's first.
        if (cmp.Compare(s[mid - 1], s[mid]) <= 0) return;

        s.CopyTo(scratch);
        int i = 0;
        int j = mid;
        int k = 0;
        while (i < mid && j < s.Length)
        {
            // Take from the left on ties: this is what makes the merge stable.
            if (cmp.Compare(scratch[j], scratch[i]) < 0)
            {
                s[k++] = scratch[j++];
            }
            else
            {
                s[k++] = scratch[i++];
            }
        }
        while (i < mid) s[k++] = scratch[i++];
        while (j < s.Length) s[k++] = scratch[j++];
    }
}
