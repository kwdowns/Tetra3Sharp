// Ported to C# from tetra3 0.14.0 (src/solver/matching.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Numerics;
using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Greedy 1-to-1 nearest-neighbour matching, shared by verification (f32, tangent-plane angles) and
/// the WCS refinement loop (f64, pixels): collect all pairs within a radius, sort by distance, then
/// assign greedily so each point and each prediction is used at most once.
/// </summary>
internal static class Matching
{
    /// <summary>
    /// <c>greedy_unique_matches</c>: considers the first <paramref name="maxPoints"/> entries of
    /// <paramref name="points"/> against every prediction, keeps pairs with
    /// <c>dx·dx + dy·dy ≤ radius_sq</c> (generated point-major), stably sorts them by distance and
    /// accepts each pair whose point and prediction are both unused. The matches
    /// <c>(point_idx, catalog_star_idx)</c> land in <paramref name="scratch"/> in acceptance order.
    /// </summary>
    public static ReadOnlySpan<MatchPair> GreedyUniqueMatches<T>(
        ReadOnlySpan<(T X, T Y)> points,
        int maxPoints,
        ReadOnlySpan<Predicted<T>> predicted,
        T radiusSq,
        MatchScratch<T> scratch)
        where T : unmanaged, IFloatingPointIeee754<T>
    {
        int nPoints = Math.Min(points.Length, maxPoints);

        // Candidate pairs within radius, tracked by position in `predicted` (a bijection with the
        // distinct catalog ids it holds).
        int nCand = 0;
        MatchScratch<T>.Candidate[] candidates = scratch.Candidates;
        bool overflow = false;
        for (int pt = 0; pt < nPoints && !overflow; pt++)
        {
            T cx = points[pt].X;
            T cy = points[pt].Y;
            for (int pr = 0; pr < predicted.Length; pr++)
            {
                T dx = cx - predicted[pr].X;
                T dy = cy - predicted[pr].Y;
                T d2 = (dx * dx) + (dy * dy);
                if (d2 <= radiusSq)
                {
                    if (nCand == candidates.Length)
                    {
                        overflow = true;
                        break;
                    }
                    candidates[nCand++] = new MatchScratch<T>.Candidate(d2, pt, pr);
                }
            }
        }

        Span<bool> usedPoint = ScratchArray.Ensure(ref scratch.UsedPoint, nPoints).AsSpan(0, nPoints);
        usedPoint.Clear();
        Span<bool> usedPred = ScratchArray.Ensure(ref scratch.UsedPred, predicted.Length).AsSpan(0, predicted.Length);
        usedPred.Clear();
        MatchPair[] matches = ScratchArray.Ensure(ref scratch.MatchesBuf, Math.Min(nPoints, predicted.Length));
        T[] d2s = ScratchArray.Ensure(ref scratch.MatchedD2Buf, Math.Min(nPoints, predicted.Length));
        int m = 0;
        if (!overflow)
        {
            // Sort by distance (closest first), stable.
            Span<MatchScratch<T>.Candidate> cand = candidates.AsSpan(0, nCand);
            StableSort.Sort(cand, scratch.SortScratch, default(MatchScratch<T>.ByD2));
            Accept(cand, predicted, usedPoint, usedPred, matches, d2s, ref m);
        }
        else
        {
            m = BatchedMatches(points, nPoints, predicted, radiusSq, scratch.Candidates, usedPoint, usedPred, matches, d2s);
        }
        scratch.Count = m;
        return scratch.Matches;
    }

    /// <summary>Greedy unique 1-to-1 assignment over candidates in acceptance order.</summary>
    private static void Accept<T>(
        ReadOnlySpan<MatchScratch<T>.Candidate> cand,
        ReadOnlySpan<Predicted<T>> predicted,
        Span<bool> usedPoint,
        Span<bool> usedPred,
        MatchPair[] matches,
        T[] d2s,
        ref int m)
        where T : unmanaged, IFloatingPointIeee754<T>
    {
        foreach (ref readonly MatchScratch<T>.Candidate c in cand)
        {
            if (!usedPoint[c.Point] && !usedPred[c.Pred])
            {
                usedPoint[c.Point] = true;
                usedPred[c.Pred] = true;
                matches[m] = new MatchPair(c.Point, predicted[c.Pred].CatIdx);
                d2s[m] = c.D2;
                m++;
            }
        }
    }

    /// <summary>
    /// The same greedy assignment when more pairs lie within the radius than the candidate buffer
    /// holds: repeatedly select the buffer-full of smallest pairs (in the stable sort's order)
    /// after the previous batch, skipping pairs with an endpoint already used (greedy rejects
    /// those), and assign them in order. The matches are identical; each batch rescans the pairs,
    /// which costs time only on this rare path, never memory.
    /// </summary>
    internal static int BatchedMatches<T>(
        ReadOnlySpan<(T X, T Y)> points,
        int nPoints,
        ReadOnlySpan<Predicted<T>> predicted,
        T radiusSq,
        Span<MatchScratch<T>.Candidate> heap,
        Span<bool> usedPoint,
        Span<bool> usedPred,
        MatchPair[] matches,
        T[] d2s)
        where T : unmanaged, IFloatingPointIeee754<T>
    {
        int capacity = heap.Length; // a max-heap under Before while collecting
        int m = 0;
        bool haveLast = false;
        MatchScratch<T>.Candidate last = default;
        while (true)
        {
            int count = 0;
            for (int pt = 0; pt < nPoints; pt++)
            {
                if (usedPoint[pt]) continue;
                T cx = points[pt].X;
                T cy = points[pt].Y;
                for (int pr = 0; pr < predicted.Length; pr++)
                {
                    if (usedPred[pr]) continue;
                    T dx = cx - predicted[pr].X;
                    T dy = cy - predicted[pr].Y;
                    T d2 = (dx * dx) + (dy * dy);
                    if (!(d2 <= radiusSq)) continue;
                    var c = new MatchScratch<T>.Candidate(d2, pt, pr);
                    if (haveLast && !MatchScratch<T>.Before(last, c)) continue;
                    if (count < capacity)
                    {
                        heap[count] = c;
                        SiftUp(heap, count++);
                    }
                    else if (MatchScratch<T>.Before(c, heap[0]))
                    {
                        heap[0] = c;
                        SiftDown(heap, 0, count);
                    }
                }
            }
            if (count == 0) return m;

            // Heap sort in place: ascending acceptance order.
            for (int end = count - 1; end > 0; end--)
            {
                (heap[0], heap[end]) = (heap[end], heap[0]);
                SiftDown(heap, 0, end);
            }
            Accept(heap[..count], predicted, usedPoint, usedPred, matches, d2s, ref m);
            if (count < capacity) return m;
            last = heap[count - 1];
            haveLast = true;
        }
    }

    private static void SiftUp<T>(Span<MatchScratch<T>.Candidate> h, int i)
        where T : unmanaged, IFloatingPointIeee754<T>
    {
        MatchScratch<T>.Candidate x = h[i];
        while (i > 0)
        {
            int parent = (i - 1) >> 1;
            if (!MatchScratch<T>.Before(h[parent], x)) break;
            h[i] = h[parent];
            i = parent;
        }
        h[i] = x;
    }

    private static void SiftDown<T>(Span<MatchScratch<T>.Candidate> h, int i, int count)
        where T : unmanaged, IFloatingPointIeee754<T>
    {
        MatchScratch<T>.Candidate x = h[i];
        while (true)
        {
            int child = (2 * i) + 1;
            if (child >= count) break;
            if (child + 1 < count && MatchScratch<T>.Before(h[child], h[child + 1])) child++;
            if (!MatchScratch<T>.Before(x, h[child])) break;
            h[i] = h[child];
            i = child;
        }
        h[i] = x;
    }
}
