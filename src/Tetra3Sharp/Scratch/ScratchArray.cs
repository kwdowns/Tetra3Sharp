using System.Runtime.CompilerServices;

namespace Tetra3Sharp.Scratch;

/// <summary>
/// Grow-only scratch arrays for the solver's pooled state: an array is replaced only when a call
/// needs more room than any earlier call did, so a warm solver allocates nothing.
/// </summary>
internal static class ScratchArray
{
    /// <summary>Makes <paramref name="array"/> at least <paramref name="length"/> long (contents not kept).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T[] Ensure<T>(ref T[] array, int length)
    {
        if (array.Length < length) Grow(ref array, length, keep: 0);
        return array;
    }

    /// <summary>Makes <paramref name="array"/> at least <paramref name="length"/> long, keeping the first <paramref name="keep"/> elements.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T[] EnsureKeep<T>(ref T[] array, int length, int keep)
    {
        if (array.Length < length) Grow(ref array, length, keep);
        return array;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Grow<T>(ref T[] array, int length, int keep)
    {
        int next = Math.Max(length, Math.Max(16, array.Length * 2));
        if ((uint)next > (uint)Array.MaxLength) next = Math.Max(length, Array.MaxLength);
        var fresh = new T[next];
        array.AsSpan(0, keep).CopyTo(fresh);
        array = fresh;
    }
}
