// Ported to C# from tetra3 0.14.0 (src/solver/pattern.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Unit vectors looked up by <c>int</c> index in a span (a local pattern-vector array), pinned by the caller. A plain struct holding a pointer, so it
/// is a valid generic argument on runtimes without by-ref-like generics; lookups stay bounds-checked.
/// </summary>
internal readonly unsafe struct SpanVectorSourceI32 : IPatternVectorSource<int>
{
    private readonly Vec3f* _vectors;
    private readonly int _length;

    public SpanVectorSourceI32(Vec3f* vectors, int length)
    {
        _vectors = vectors;
        _length = length;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vec3f VectorOf(int index)
    {
        int i = index;
        if ((uint)i >= (uint)_length) ThrowOutOfRange();
        return _vectors[i];
    }

    private static void ThrowOutOfRange() => throw new ArgumentOutOfRangeException("index");
}
