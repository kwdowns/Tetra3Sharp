using System.Runtime.CompilerServices;
using Tetra3Sharp.LinearAlgebra;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Unit vectors looked up by <c>int</c> index in a span (a local pattern-vector array), pinned by the caller. A plain struct holding a pointer, so it
/// is a valid generic argument on runtimes without by-ref-like generics; lookups stay bounds-checked.
/// </summary>
internal readonly unsafe struct SpanVectorSourceI32 : IPatternVectorSource<int>
{
    private readonly Float3* _vectors;
    private readonly int _length;

    public SpanVectorSourceI32(Float3* vectors, int length)
    {
        _vectors = vectors;
        _length = length;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Float3 VectorOf(int index)
    {
        int i = index;
        if ((uint)i >= (uint)_length) ThrowOutOfRange();
        return _vectors[i];
    }

    private static void ThrowOutOfRange() => throw new ArgumentOutOfRangeException("index");
}
