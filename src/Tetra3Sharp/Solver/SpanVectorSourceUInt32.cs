using System.Runtime.CompilerServices;
using Tetra3Sharp.LinearAlgebra;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Unit vectors looked up by <c>uint</c> index in a span (a star-vector table), pinned by the caller. A plain struct holding a pointer, so it
/// is a valid generic argument on runtimes without by-ref-like generics; lookups stay bounds-checked.
/// </summary>
internal readonly unsafe struct SpanVectorSourceUInt32 : IPatternVectorSource<uint>
{
    private readonly Float3* _vectors;
    private readonly int _length;

    public SpanVectorSourceUInt32(Float3* vectors, int length)
    {
        _vectors = vectors;
        _length = length;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Float3 VectorOf(uint index)
    {
        int i = (int)index;
        if ((uint)i >= (uint)_length) ThrowOutOfRange();
        return _vectors[i];
    }

    private static void ThrowOutOfRange() => throw new ArgumentOutOfRangeException("index");
}
