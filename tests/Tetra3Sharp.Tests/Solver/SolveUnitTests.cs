// Ported to C# from tetra3 0.14.0 (src/solver/solve.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.
// Ported to C# from tetra3 0.14.0 (src/solver/verify.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.
// Ported to C# from tetra3 0.14.0 (src/solver/pattern_search.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.
// Ported to C# from tetra3 0.14.0 (src/solver/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;
using Tetra3Sharp.Solver;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>
/// The unit tests of <c>solve.rs</c> (aberration), <c>verify.rs</c> (<c>log_add_exp</c>),
/// <c>pattern_search.rs</c> (key-range pruning, FOV sweep termination) and the
/// <c>solve_config_validate</c> test of <c>solver/mod.rs</c>.
/// </summary>
public sealed class SolveUnitTests
{
    private const double CKmS = StarVectors.CKmS;

    // ── solve.rs ──

    [Fact]
    public void AberrationCorrect_ShiftDirection()
    {
        // Star along +X, velocity 30 km/s along +Y: the apparent position shifts toward +Y.
        var star = new Vec3f(1.0f, 0.0f, 0.0f);
        var beta = new Vec3d(0.0, 30.0 / CKmS, 0.0);
        Vec3f a = StarVectors.AberrationCorrect(star, beta);
        double norm = Math.Sqrt(((double)a.X * a.X) + ((double)a.Y * a.Y) + ((double)a.Z * a.Z));
        Assert.True(Math.Abs(norm - 1.0) < 1e-6, $"output not unit length: {norm}");
        Assert.True(a.Y > 0.0f);
        double shift = Math.Atan2(a.Y, a.X);
        Assert.True(Math.Abs(shift - (30.0 / CKmS)) < 1e-6);
    }

    [Fact]
    public void AberrationCorrect_ZeroVelocity()
    {
        float s = 1.0f / MathF.Sqrt(3.0f);
        var star = new Vec3f(s, s, s);
        Vec3f a = StarVectors.AberrationCorrect(star, default);
        for (int i = 0; i < 3; i++) Assert.True(MathF.Abs(a[i] - star[i]) < 1e-6f);
    }

    [Fact]
    public void AberrationCorrect_ParallelVelocity()
    {
        var star = new Vec3f(1.0f, 0.0f, 0.0f);
        Vec3f a = StarVectors.AberrationCorrect(star, new Vec3d(30.0 / CKmS, 0.0, 0.0));
        Assert.True(MathF.Abs(a.Y) < 1e-7f);
        Assert.True(MathF.Abs(a.Z) < 1e-7f);
        Assert.True(MathF.Abs(a.X - 1.0f) < 1e-6f);
    }

    // ── verify.rs ──

    [Fact]
    public void LogAddExp_MatchesDirect()
    {
        foreach ((double a, double b) in new[] { (0.0, 0.0), (1.0, -3.0), (-800.0, -801.0), (5.0, 5.0) })
        {
            double direct = Math.Log(Math.Exp(a) + Math.Exp(b));
            double got = Verify.LogAddExp(a, b);
            if (double.IsFinite(direct)) Assert.True(Math.Abs(got - direct) < 1e-12, $"{a} {b}: {got} vs {direct}");
            else Assert.True(double.IsFinite(got));
        }
        Assert.True(Math.Abs(Verify.LogAddExp(-800.0, -801.0) - (-800.0 + Math.Log(1.0 + Math.Exp(-1.0)))) < 1e-12);
    }

    [Fact]
    public void LnOnePlus_IsAccurateForTinyArguments()
    {
        // Our own check of the log1p used by log_add_exp (Math.Log(1 + x) loses everything here).
        Assert.Equal(1e-20, Verify.LnOnePlus(1e-20));
        Assert.True(Math.Abs(Verify.LnOnePlus(1e-10) - (1e-10 - 5e-21)) < 1e-25);
        Assert.True(Math.Abs(Verify.LnOnePlus(1.0) - Math.Log(2.0)) < 1e-16);
    }

    // ── pattern_search.rs ──

    [Fact]
    public void EnumerateKeyRange_MonotonePruning()
    {
        // Exactly the monotone non-decreasing tuples of the full Cartesian product, each tagged with
        // its distance² from the centre key, in lexicographic order.
        (uint[] Min, uint[] Max)[] cases =
        [
            ([2, 2, 2, 2, 2], [5, 5, 5, 5, 5]), // wide overlapping spans — pruning removes most tuples
            ([0, 2, 4, 6, 8], [1, 3, 5, 7, 9]), // disjoint ascending spans — nothing to prune
            ([1, 2, 2, 4, 4], [3, 4, 5, 5, 6]), // partially overlapping adjacent spans
        ];
        foreach ((uint[] keyMin, uint[] keyMax) in cases)
        {
            uint[] center = new uint[5];
            for (int i = 0; i < 5; i++) center[i] = (keyMin[i] + keyMax[i]) / 2;

            KeyEntry[] got = new KeyEntry[4];
            int n = PatternSearch.EnumerateKeyRange(keyMin, keyMax, center, ref got);

            var expected = new List<(uint Dist, uint[] Key)>();
            for (uint a = keyMin[0]; a <= keyMax[0]; a++)
            for (uint b = keyMin[1]; b <= keyMax[1]; b++)
            for (uint c = keyMin[2]; c <= keyMax[2]; c++)
            for (uint d = keyMin[3]; d <= keyMax[3]; d++)
            for (uint e = keyMin[4]; e <= keyMax[4]; e++)
            {
                uint[] k = [a, b, c, d, e];
                bool monotone = a <= b && b <= c && c <= d && d <= e;
                if (!monotone) continue;
                uint dist = 0;
                for (int i = 0; i < 5; i++)
                {
                    int dd = (int)k[i] - (int)center[i];
                    dist += (uint)(dd * dd);
                }
                expected.Add((dist, k));
            }

            Assert.Equal(expected.Count, n);
            for (int i = 0; i < n; i++)
            {
                Assert.Equal(expected[i].Dist, got[i].Dist);
                for (int j = 0; j < 5; j++) Assert.Equal(expected[i].Key[j], got[i].Key[j]);
            }
        }
    }

    [Fact]
    public void BuildFovSweep_TerminatesOnExtremeMaxError()
    {
        float fov = RustMath.ToRadians(10.0f);
        float[] values = new float[1];
        foreach (float maxError in new[] { float.PositiveInfinity, float.MaxValue, 1e30f })
        {
            PatternSearch.BuildFovSweep(fov, maxError, 0.003f, 1.2f, ref values, out int n);
            Assert.True(n > 0);
            for (int i = 0; i < n; i++) Assert.True(values[i] > 0.0f && values[i] < MathF.PI, "sweep emitted a FOV outside (0, π)");
            Assert.True(n < 100_000, $"sweep exploded to {n} values for max_error {maxError}");
        }
        // NaN and negative skip the sweep entirely, leaving just the estimate.
        PatternSearch.BuildFovSweep(fov, float.NaN, 0.003f, 1.2f, ref values, out int nNan);
        Assert.Equal(1, nNan);
        PatternSearch.BuildFovSweep(fov, -1.0f, 0.003f, 1.2f, ref values, out int nNeg);
        Assert.Equal(1, nNeg);
    }

    // ── solver/mod.rs ──

    [Fact]
    public void SolveConfig_Validate()
    {
        static SolveConfig Good() => SolveConfig.Create(RustMath.ToRadians(10.0f), 1024, 768);
        Good().Validate();

        // The unconfigured default placeholder camera must fail.
        Assert.Throws<PlateSolveException>(() => new SolveConfig().Validate());

        void Bad(Action<SolveConfig> f)
        {
            SolveConfig c = Good();
            f(c);
            Assert.Throws<PlateSolveException>(c.Validate);
        }

        Bad(c => c.MatchRadius = float.NaN); // silently disables all matching
        Bad(c => c.MatchRadius = 0.0f);
        Bad(c => c.MatchThreshold = double.NaN); // rejects every candidate
        Bad(c => c.MatchThreshold = -1e-5);
        Bad(c => c.FovMaxErrorRad = float.NaN);
        Bad(c => c.FovMaxErrorRad = float.PositiveInfinity);
        Bad(c => c.MatchMaxError = float.NaN);
        Bad(c => c.MaxPatternsChecked = 0); // would search nothing
        Bad(c => c.PatternCheckingStars = 3); // can never form a pattern
        Bad(c => c.ObserverVelocityKmS = new Vector3D(double.NaN, 0.0, 0.0));
        Bad(c =>
        {
            c.AttitudeHint = new QuaternionF(1f, 0f, 0f, 0f);
            c.HintUncertaintyRad = float.NaN;
        });

        // hint_uncertainty is inert (and unchecked) without a hint.
        SolveConfig g = Good();
        g.HintUncertaintyRad = float.NaN;
        g.Validate();
        // Zero fov_max_error means "no sweep" — allowed.
        g.HintUncertaintyRad = 1.0f;
        g.FovMaxErrorRad = 0.0f;
        g.Validate();
        // Pattern budget: any positive value or null (unbounded) is fine.
        g.MaxPatternsChecked = 1;
        g.Validate();
        g.MaxPatternsChecked = null;
        g.Validate();
    }

    [Fact]
    public void SolveConfig_Defaults()
    {
        var c = new SolveConfig();
        Assert.Equal(0.01f, c.MatchRadius);
        Assert.Equal(1e-5, c.MatchThreshold);
        Assert.Equal(5000UL, c.SolveTimeoutMs);
        Assert.Equal(SolveConfig.DefaultMaxPatternsChecked, c.MaxPatternsChecked);
        Assert.Equal(24u, c.PatternCheckingStars);
        Assert.Equal(RustMath.ToRadians(1.0f), c.HintUncertaintyRad);
        Assert.Null(c.FovMaxErrorRad);
        Assert.Null(c.AttitudeHint);
        Assert.Equal(1.0, c.CameraModel.FocalLengthPx);
        Assert.Equal(0u, c.ImageWidth);
        Assert.Equal(0.0f, c.PixelScale());
    }
}
