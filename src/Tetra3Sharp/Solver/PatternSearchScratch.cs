using System.Runtime.CompilerServices;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Pooled state of the lost-in-space search, reused across solves: every buffer grows to the
/// largest input seen and is never released.
/// </summary>
internal sealed class PatternSearchScratch
{
    internal float[] FovValues = new float[64];
    internal int FovCount;
    internal Float3[] CentroidVectors = new Float3[256];
    internal Float3[] Flipped = new Float3[256];
    internal Float3[] Rebuilt = new Float3[256];
    internal bool[] Keep = new bool[256];
    internal int[] PatternInds = new int[256];
    internal KeyEntry[] Keys = new KeyEntry[64];
    internal KeyEntry[] KeySortScratch = new KeyEntry[64];
    internal readonly BreadthFirstCombinations Combos = new(Pattern.PatternSize);
}
