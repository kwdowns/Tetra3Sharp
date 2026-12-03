using System.Numerics;
using Tetra3Sharp.Solver;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>
/// The greedy matcher's fixed candidate buffer: a call with more pairs within the radius than
/// <see cref="MatchScratch{T}.CandidateCapacity"/> takes the batched path, which must give exactly
/// the matches (and order) of sorting every pair stably, and must not allocate.
/// </summary>
public sealed class MatchingOverflowTests
{
    [Theory]
    [InlineData(10, 10, 1)]          // fits: the plain path
    [InlineData(80, 90, 2)]          // 7 200 pairs: several batches
    [InlineData(150, 300, 3)]        // the verification maximum (m = 150, 2m predictions)
    [InlineData(64, 2048, 4)]        // ties: points on a coarse grid
    public void Batched_EqualsFullStableSort_Float(int nPoints, int nPred, int seed) =>
        Check<float>(nPoints, nPred, seed);

    [Theory]
    [InlineData(80, 90, 5)]
    [InlineData(150, 300, 6)]
    public void Batched_EqualsFullStableSort_Double(int nPoints, int nPred, int seed) =>
        Check<double>(nPoints, nPred, seed);

    [Fact]
    public void Batched_WarmCall_AllocatesNothing()
    {
        (var points, var predicted) = Field<float>(150, 300, 7);
        var scratch = new MatchScratch<float>();
        float radiusSq = 1e9f;
        Matching.GreedyUniqueMatches<float>(points, points.Length, predicted, radiusSq, scratch);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Matching.GreedyUniqueMatches<float>(points, points.Length, predicted, radiusSq, scratch);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(150, scratch.Count);
    }

    private static void Check<T>(int nPoints, int nPred, int seed)
        where T : unmanaged, IFloatingPointIeee754<T>
    {
        (var points, var predicted) = Field<T>(nPoints, nPred, seed);
        foreach (double radius in new[] { 3.0, 40.0, 1e6 })
        {
            T radiusSq = T.CreateChecked(radius * radius);
            int maxPoints = nPoints - 3;
            var scratch = new MatchScratch<T>();
            ReadOnlySpan<MatchPair> got = Matching.GreedyUniqueMatches(points, maxPoints, predicted, radiusSq, scratch);
            (List<MatchPair> want, List<T> wantD2, int pairs) = Reference(points, maxPoints, predicted, radiusSq);
            Assert.Equal(want, got.ToArray());
            Assert.Equal(wantD2, scratch.MatchedD2.ToArray());
            if (radius == 1e6) Assert.True(pairs > MatchScratch<T>.CandidateCapacity || nPoints * nPred <= MatchScratch<T>.CandidateCapacity);
        }
    }

    /// <summary>tetra3's algorithm verbatim: every pair, a stable sort by distance, greedy acceptance.</summary>
    private static (List<MatchPair> Matches, List<T> D2, int Pairs) Reference<T>(
        (T X, T Y)[] points, int maxPoints, Predicted<T>[] predicted, T radiusSq)
        where T : unmanaged, IFloatingPointIeee754<T>
    {
        var pairs = new List<(T D2, int Pt, int Pr)>();
        for (int pt = 0; pt < Math.Min(points.Length, maxPoints); pt++)
        {
            for (int pr = 0; pr < predicted.Length; pr++)
            {
                T dx = points[pt].X - predicted[pr].X;
                T dy = points[pt].Y - predicted[pr].Y;
                T d2 = (dx * dx) + (dy * dy);
                if (d2 <= radiusSq) pairs.Add((d2, pt, pr));
            }
        }
        var usedPt = new HashSet<int>();
        var usedPr = new HashSet<int>();
        var matches = new List<MatchPair>();
        var d2s = new List<T>();
        foreach ((T d2, int pt, int pr) in pairs.OrderBy(p => p.D2)) // OrderBy is stable
        {
            if (usedPt.Contains(pt) || usedPr.Contains(pr)) continue;
            usedPt.Add(pt);
            usedPr.Add(pr);
            matches.Add(new MatchPair(pt, predicted[pr].CatIdx));
            d2s.Add(d2);
        }
        return (matches, d2s, pairs.Count);
    }

    /// <summary>Points and predictions on a coarse grid (many equal distances) with jitter on odd seeds.</summary>
    private static ((T X, T Y)[] Points, Predicted<T>[] Predicted) Field<T>(int nPoints, int nPred, int seed)
        where T : unmanaged, IFloatingPointIeee754<T>
    {
        var rng = new Random(seed);
        bool grid = seed % 2 == 0;
        T Coord() => T.CreateChecked(grid ? rng.Next(0, 40) : (rng.NextDouble() * 100.0) - 50.0);
        var points = new (T X, T Y)[nPoints];
        for (int i = 0; i < nPoints; i++) points[i] = (Coord(), Coord());
        var predicted = new Predicted<T>[nPred];
        for (int i = 0; i < nPred; i++) predicted[i] = new Predicted<T>(1000 + (7 * i), Coord(), Coord());
        return (points, predicted);
    }
}
