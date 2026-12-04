using System.Runtime.CompilerServices;
using Tetra3Sharp.LinearAlgebra;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Maps a pattern element (a star index of some integer type) to its unit vector, for
/// <see cref="Pattern.SortPatternByCentroidDistance{T, TSource}(Span{T}, TSource)"/>. Implemented by
/// structs so the call is devirtualised and allocation-free.
/// </summary>
internal interface IPatternVectorSource<in T>
{
    Float3 VectorOf(T index);
}
