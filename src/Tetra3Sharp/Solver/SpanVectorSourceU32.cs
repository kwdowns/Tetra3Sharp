// Ported to C# from tetra3 0.14.0 (src/solver/pattern.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Unit vectors looked up by <c>uint</c> index in a span (a star-vector table), pinned by the caller. A plain struct holding a pointer, so it
/// is a valid generic argument on runtimes without by-ref-like generics; lookups stay bounds-checked.
/// </summary>
internal readonly unsafe struct SpanVectorSourceU32 : IPatternVectorSource<uint>
{
    private readonly Vec3f* _vectors;
    private readonly int _length;

    public SpanVectorSourceU32(Vec3f* vectors, int length)
    {
        _vectors = vectors;
        _length = length;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vec3f VectorOf(uint index)
    {
        int i = (int)index;
        if ((uint)i >= (uint)_length) ThrowOutOfRange();
        return _vectors[i];
    }

    private static void ThrowOutOfRange() => throw new ArgumentOutOfRangeException("index");
}
