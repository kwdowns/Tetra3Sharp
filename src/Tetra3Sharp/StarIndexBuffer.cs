using System.Runtime.CompilerServices;

namespace Tetra3Sharp;

/// <summary>
/// Caller-owned, reusable output buffer for <see cref="StarCatalog"/> cone queries (the C# stand-in
/// for the <c>Vec&lt;usize&gt;</c> each Rust query returns). A query clears it and appends star
/// indices; storage grows by doubling only when a query needs more room than any earlier one, so a
/// buffer reused across queries stops allocating once warm. Size it with
/// <see cref="StarIndexBuffer(int)"/> (for example to <see cref="StarCatalog.Count"/>) to never
/// allocate at all.
/// </summary>
internal sealed class StarIndexBuffer
{
    private int[] _items;

    public StarIndexBuffer()
        : this(256)
    {
    }

    public StarIndexBuffer(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        _items = capacity == 0 ? [] : new int[capacity];
    }

    /// <summary>Number of indices currently held.</summary>
    public int Count { get; private set; }

    /// <summary>Current storage size.</summary>
    public int Capacity => _items.Length;

    /// <summary>The indices currently held.</summary>
    public ReadOnlySpan<int> AsSpan() => _items.AsSpan(0, Count);

    public int this[int i]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)i, (uint)Count, nameof(i));
            return _items[i];
        }
    }

    public void Clear() => Count = 0;

    /// <summary>Grows storage to at least <paramref name="capacity"/>, keeping the contents.</summary>
    public void EnsureCapacity(int capacity)
    {
        if (capacity > _items.Length) Grow(capacity);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Add(int value)
    {
        if (Count == _items.Length) Grow(Count + 1);
        _items[Count++] = value;
    }

    /// <summary><c>sort_unstable</c> then <c>dedup</c> on the contents (ints: equal values are indistinguishable, so the order is fully determined).</summary>
    internal void SortAndDedup()
    {
        Span<int> s = _items.AsSpan(0, Count);
        if (s.Length < 2) return;
        s.Sort();
        int w = 1;
        for (int r = 1; r < s.Length; r++)
        {
            if (s[r] != s[w - 1]) s[w++] = s[r];
        }
        Count = w;
    }

    private void Grow(int min)
    {
        int next = Math.Max(min, _items.Length == 0 ? 16 : _items.Length * 2);
        if ((uint)next > (uint)Array.MaxLength) next = Math.Max(min, Array.MaxLength);
        Array.Resize(ref _items, next);
    }
}
