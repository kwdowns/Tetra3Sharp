// Ported to C# from tetra3 0.14.0 (src/solver/pattern_search.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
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
    internal Vec3f[] CentroidVectors = new Vec3f[256];
    internal Vec3f[] Flipped = new Vec3f[256];
    internal Vec3f[] Rebuilt = new Vec3f[256];
    internal bool[] Keep = new bool[256];
    internal int[] PatternInds = new int[256];
    internal KeyEntry[] Keys = new KeyEntry[64];
    internal KeyEntry[] KeySortScratch = new KeyEntry[64];
    internal readonly BreadthFirstCombinations Combos = new(Pattern.PatternSize);
}
