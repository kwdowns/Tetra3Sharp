using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Scratch;

/// <summary>
/// A grow-only list over a scratch array (<see cref="List{T}"/> without the bounds checks and with a
/// mutable span): <see cref="Clear"/> keeps the storage.
/// </summary>
internal sealed class ScratchList<T>
{
    private T[] _items;

    public ScratchList(int capacity = 16) => _items = new T[Math.Max(capacity, 1)];

    public int Count { get; private set; }

    public Span<T> Span => _items.AsSpan(0, Count);

    public ref T this[int i] => ref _items[i];

    public void Clear() => Count = 0;

    /// <summary>Makes room for <paramref name="capacity"/> elements, keeping the contents.</summary>
    public void Reserve(int capacity) => ScratchArray.EnsureKeep(ref _items, capacity, Count);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(in T item)
    {
        if (Count == _items.Length) ScratchArray.EnsureKeep(ref _items, Count + 1, Count);
        _items[Count++] = item;
    }

    /// <summary>Drops every element past <paramref name="count"/>.</summary>
    public void Truncate(int count)
    {
        if (count < Count) Count = count;
    }

    /// <summary>Replaces the contents with <paramref name="items"/>.</summary>
    public void CopyFrom(ReadOnlySpan<T> items)
    {
        ScratchArray.Ensure(ref _items, items.Length);
        items.CopyTo(_items);
        Count = items.Length;
    }

    /// <summary>Sets the count to <paramref name="count"/> (growing the storage; new elements are unspecified).</summary>
    public Span<T> Resize(int count)
    {
        ScratchArray.EnsureKeep(ref _items, count, Count);
        Count = count;
        return Span;
    }
}
