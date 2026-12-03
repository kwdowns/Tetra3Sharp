// Ported to C# from tetra3 0.14.0 (src/stats.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Xunit;

namespace Tetra3Sharp.Tests;

public class StatsTests
{
    [Fact]
    public void MedianMadBasic()
    {
        double[] v = [1.0, 2.0, 3.0, 4.0, 100.0];
        var (m, s) = Stats.MedianMadSigma(v);
        Assert.Equal(3.0, m);
        Assert.True(Math.Abs(s - Stats.MadScale) < 1e-12); // |devs| = 2,1,0,1,97 → MAD 1
        Assert.Equal((0.0, 0.0), Stats.MedianMadSigma(Span<double>.Empty));
    }

    [Fact]
    public void MedianMadToleratesNan()
    {
        double[] v = [1.0, double.NaN, 2.0, 3.0];
        var (m, _) = Stats.MedianMadSigma(v);
        Assert.True(double.IsFinite(m));
    }

    // Not in the crate: even length takes the upper median (v[len/2]) without averaging, and
    // the input is left holding the absolute deviations.
    [Fact]
    public void MedianMadEvenLengthUpperMedian()
    {
        double[] v = [4.0, 1.0, 3.0, 2.0];
        var (m, s) = Stats.MedianMadSigma(v);
        Assert.Equal(3.0, m);
        // |devs| = 1,2,0,1 → sorted 0,1,1,2 → v[2] = 1
        Assert.Equal(Stats.MadScale * 1.0, s);
        double[] sorted = (double[])v.Clone();
        Array.Sort(sorted);
        Assert.Equal([0.0, 1.0, 1.0, 2.0], sorted);
    }
}
