using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Format;

/// <summary>
/// Read-only typed storage that is either a managed array or a range of memory owned by someone
/// else (a section of a memory-mapped SLDB file). A span cannot be a field, so this holds
/// the pieces and rebuilds the span on access; that costs one predictable branch and allocates
/// nothing.
/// </summary>
/// <remarks>
/// The native form records its owner (<see cref="MappedStarDb"/>). Once the owner is disposed,
/// <see cref="Span"/> throws <see cref="ObjectDisposedException"/> instead of handing out a span over
/// unmapped memory. A span taken before the dispose is not protected: disposing while another thread
/// still reads the database is the caller's error.
/// </remarks>
internal readonly unsafe struct SectionView<T>
    where T : unmanaged
{
    private readonly T[]? _array;
    private readonly MappedStarDb? _owner;
    private readonly T* _pointer;
    private readonly int _length;

    private SectionView(T[]? array, MappedStarDb? owner, T* pointer, int length)
    {
        _array = array;
        _owner = owner;
        _pointer = pointer;
        _length = length;
    }

    /// <summary>A view over a managed array (not copied).</summary>
    public static SectionView<T> Of(T[] array)
    {
        ArgumentNullException.ThrowIfNull(array);
        return new SectionView<T>(array, null, null, array.Length);
    }

    /// <summary>A view over <paramref name="length"/> elements at <paramref name="pointer"/>, memory that <paramref name="owner"/> holds until it is disposed.</summary>
    public static SectionView<T> Native(T* pointer, int length, MappedStarDb owner)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentNullException.ThrowIfNull(owner);
        if (pointer is null && length != 0) throw new ArgumentNullException(nameof(pointer));
        return new SectionView<T>(null, owner, pointer, length);
    }

    public static implicit operator SectionView<T>(T[] array) => Of(array);

    /// <summary>Number of elements.</summary>
    public int Length => _length;

    /// <summary>True when the view is over memory outside the managed heap.</summary>
    public bool IsNative => _array is null && _pointer is not null;

    /// <summary>The elements.</summary>
    /// <exception cref="ObjectDisposedException">The view's owner has been disposed (its memory is unmapped).</exception>
    public ReadOnlySpan<T> Span
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            if (_array is not null) return new ReadOnlySpan<T>(_array);
            if (_owner is not null && _owner.IsDisposed) ThrowDisposed();
            return new ReadOnlySpan<T>(_pointer, _length);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowDisposed() =>
        throw new ObjectDisposedException(nameof(MappedStarDb), "The SLDB database this view points into has been disposed.");
}
