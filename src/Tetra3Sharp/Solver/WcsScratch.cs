// Ported to C# from tetra3 0.14.0 (src/solver/wcs_refine.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>Pooled buffers of one <see cref="WcsRefine.Refine"/> call, reused across calls.</summary>
internal sealed class WcsScratch
{
    internal WcsScratch()
        : this(new StarIndexBuffer(1024))
    {
    }

    /// <summary>Refinement scratch whose cone queries go to <paramref name="query"/> (copied out to <see cref="Cache"/> at once).</summary>
    internal WcsScratch(StarIndexBuffer query) => Query = query;

    internal readonly ScratchList<MatchPair> Current = new(64);
    internal readonly ScratchList<MatchPair> Keep = new(64);
    internal readonly ScratchList<(int MatchIdx, double Residual)> Residuals = new(64);
    internal double[] ResVals = new double[64];
    internal readonly ScratchList<Predicted<double>> Predicted = new(256);
    internal readonly MatchScratch<double> Match = new();
    internal readonly StarIndexBuffer Query;
    internal int[] Cache = new int[1024];
    internal ulong[] SortedA = new ulong[64];
    internal ulong[] SortedB = new ulong[64];
}
