// Ported to C# from tetra3 0.14.0 (src/solver/matching.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Numerics;
using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Reusable buffers for <see cref="Matching.GreedyUniqueMatches{T}"/>: the candidate list, the two
/// used-flag arrays and the output. Contents are fully overwritten each call, so reuse is
/// behaviour-identical to fresh allocation. The candidate list has a fixed capacity
/// (<see cref="CandidateCapacity"/>); a call with more pairs within the radius takes the exact
/// batched path instead of growing it, so the memory never depends on the geometry of a call.
/// </summary>
internal sealed class MatchScratch<T>
    where T : unmanaged, IFloatingPointIeee754<T>
{
    /// <summary>Pairs held at once; beyond it the matcher works in sorted batches of this size.</summary>
    internal const int CandidateCapacity = 2048;

    internal readonly Candidate[] Candidates = new Candidate[CandidateCapacity];
    internal readonly Candidate[] SortScratch = new Candidate[CandidateCapacity];
    internal bool[] UsedPoint = new bool[64];
    internal bool[] UsedPred = new bool[64];
    internal MatchPair[] MatchesBuf = new MatchPair[64];
    internal T[] MatchedD2Buf = new T[64];

    /// <summary>Number of matches of the last call.</summary>
    public int Count { get; internal set; }

    /// <summary>The last computed match set, in acceptance (ascending distance) order.</summary>
    public ReadOnlySpan<MatchPair> Matches => MatchesBuf.AsSpan(0, Count);

    /// <summary>Squared distances of the last match set, aligned with <see cref="Matches"/>.</summary>
    public ReadOnlySpan<T> MatchedD2 => MatchedD2Buf.AsSpan(0, Count);

    /// <summary>Makes room for calls with up to <paramref name="points"/> points and <paramref name="predicted"/> predictions.</summary>
    internal void Reserve(int points, int predicted)
    {
        ScratchArray.Ensure(ref UsedPoint, points);
        ScratchArray.Ensure(ref UsedPred, predicted);
        int matches = Math.Min(points, predicted);
        ScratchArray.Ensure(ref MatchesBuf, matches);
        ScratchArray.Ensure(ref MatchedD2Buf, matches);
    }

    /// <summary><c>(dist², point_idx, pred_idx)</c>.</summary>
    internal readonly record struct Candidate(T D2, int Point, int Pred);

    /// <summary><c>a.0.partial_cmp(&amp;b.0).unwrap_or(Equal)</c>.</summary>
    internal readonly struct ByD2 : IComparer<Candidate>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Compare(Candidate x, Candidate y) => x.D2 < y.D2 ? -1 : (x.D2 > y.D2 ? 1 : 0);
    }

    /// <summary>
    /// The stable sort's order as a strict total order: distance, then generation order
    /// (point-major). Candidate distances are never NaN (a NaN fails the radius test).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool Before(in Candidate x, in Candidate y) =>
        x.D2 < y.D2 || (!(x.D2 > y.D2) && (x.Point < y.Point || (x.Point == y.Point && x.Pred < y.Pred)));
}
