using System.Numerics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Tests.Fixtures;
using Tetra3Sharp.Tests.Solver;
using Xunit;

namespace Tetra3Sharp.Tests;

/// <summary>
/// The Python binding's conveniences against <c>Oracle/binding_misc.json</c> (tools/oracle/binding_misc.py,
/// tetra3rs 0.14.1): star lookup by id, the FOV and image-size checks, the attitude hint from a
/// quaternion or a matrix, <c>earth_barycentric_velocity(datetime)</c>, the array forms of
/// <c>pixel_to_world</c> / <c>world_to_pixel</c>, the degree conversions (through tracking's locked
/// focal length) and the log messages.
/// </summary>
[Collection(GlobalStateTests.Name)]
public sealed class BindingMiscOracleTests
{
    private static JsonElement Root => Doc.Value.RootElement;

    private static readonly Lazy<JsonDocument> Doc = new(() => OracleData.Load("binding_misc.json"));

    private static long Bits(double v) => BitConverter.DoubleToInt64Bits(v);

    private static double F64(JsonElement e) => OracleData.F64(e.GetString()!);

    [Fact]
    public void GetStarById_MatchesOracle()
    {
        SolverDatabase db = OracleDatabases.T3db;
        int found = 0;
        foreach (JsonElement row in Root.GetProperty("star_by_id").EnumerateArray())
        {
            long id = row.GetProperty("id").GetInt64();
            CatalogStar? star = db.GetStarById(id);
            if (row.GetProperty("index").ValueKind == JsonValueKind.Null)
            {
                Assert.False(row.GetProperty("found").GetBoolean());
                Assert.Null(star);
                continue;
            }
            Assert.NotNull(star);
            CatalogStar s = star.Value;
            Assert.Equal(db.GetStar(row.GetProperty("index").GetInt32()), s);
            // The binding's ra_deg / dec_deg: f32 to_degrees, widened.
            Assert.Equal(Bits(F64(row.GetProperty("ra_deg"))), Bits(FloatMath.ToDegrees(s.RaRad)));
            Assert.Equal(Bits(F64(row.GetProperty("dec_deg"))), Bits(FloatMath.ToDegrees(s.DecRad)));
            Assert.Equal(OracleData.F32Bits(row.GetProperty("magnitude").GetString()!), BitConverter.SingleToUInt32Bits(s.Mag));
            found++;
        }
        Assert.Equal(10, found);
    }

    [Theory]
    [InlineData("t3db")]
    [InlineData("t3m")]
    public void ConeSearch_MatchesConeOracle(string kind)
    {
        SolverDatabase db = OracleDatabases.Get(kind);
        using JsonDocument doc = OracleData.Load("cone.json");
        long total = 0;
        foreach (JsonElement c in doc.RootElement.GetProperty("cones").EnumerateArray())
        {
            CatalogStar[] got = db.ConeSearch(c[0].GetDouble(), c[1].GetDouble(), c[2].GetDouble());
            long[] want = [.. c[7].EnumerateArray().Select(e => e.GetInt64())];
            Assert.Equal(want, got.Select(s => s.Id).ToArray());
            CatalogStar[] rad = db.ConeSearchRad(
                FloatMath.ToRadians(OracleData.F32(c[3].GetString()!)), FloatMath.ToRadians(OracleData.F32(c[4].GetString()!)),
                FloatMath.ToRadians(OracleData.F32(c[5].GetString()!)));
            Assert.Equal(got, rad);
            total += got.Length;
        }
        Assert.Equal(doc.RootElement.GetProperty("total_returned").GetInt64(), total);
    }

    [Fact]
    public void CreateDeg_RangeAndDimensionChecks_MatchOracle()
    {
        foreach (JsonElement row in Root.GetProperty("fov_check").EnumerateArray())
        {
            bool ok = row.GetProperty("ok").GetBoolean();
            double fov = row.TryGetProperty("fov_estimate_deg", out JsonElement f) ? F64(f) : 8.9;
            uint w = 1280, h = 720;
            if (row.TryGetProperty("dims", out JsonElement dims))
            {
                w = dims[0].GetUInt32();
                h = dims[1].GetUInt32();
            }
            if (ok)
            {
                SolveConfig config = SolveConfig.CreateDeg(fov, w, h);
                Assert.Equal(Bits((double)FloatMath.ToRadians((float)fov)), Bits(config.FovEstimateRad));
            }
            else
            {
                var e = Assert.Throws<ArgumentOutOfRangeException>(() => SolveConfig.CreateDeg(fov, w, h));
                string want = row.GetProperty("error").GetString()!;
                Assert.True(e.Message.StartsWith(want, StringComparison.Ordinal), $"{e.Message} vs {want}");
            }
        }
    }

    [Fact]
    public void AttitudeHintFromQuaternion_MatchesOracle()
    {
        foreach (JsonElement row in Root.GetProperty("hint_quat").EnumerateArray())
        {
            double[] q = [.. row.GetProperty("wxyz").EnumerateArray().Select(F64)];
            if (q.Length != 4) continue; // a 3-element list: the C# signature takes four components
            var config = new SolveConfig();
            if (row.GetProperty("ok").GetBoolean())
            {
                config.SetAttitudeHint(q[0], q[1], q[2], q[3]);
                double n = Math.Sqrt((q[0] * q[0]) + (q[1] * q[1]) + (q[2] * q[2]) + (q[3] * q[3]));
                Assert.Equal(QuaternionMath.Create((float)(q[0] / n), (float)(q[1] / n), (float)(q[2] / n), (float)(q[3] / n)), config.AttitudeHint);
            }
            else
            {
                var e = Assert.Throws<ArgumentException>(() => config.SetAttitudeHint(q[0], q[1], q[2], q[3]));
                Assert.Equal(row.GetProperty("error").GetString(), e.Message);
                Assert.Null(config.AttitudeHint);
            }
        }
    }

    [Fact]
    public void AttitudeHintFromMatrix_AcceptsAndRejectsAsOracle()
    {
        foreach (JsonElement row in Root.GetProperty("hint_matrix").EnumerateArray())
        {
            int rows = row.GetProperty("shape")[0].GetInt32(), cols = row.GetProperty("shape")[1].GetInt32();
            double[] flat = [.. row.GetProperty("m").EnumerateArray().Select(F64)];
            var m = new double[rows, cols];
            for (int i = 0; i < flat.Length; i++) m[i / cols, i % cols] = flat[i];
            var config = new SolveConfig();
            string name = row.GetProperty("name").GetString()!;
            if (row.GetProperty("ok").GetBoolean())
            {
                config.SetAttitudeHint(m);
                Assert.NotNull(config.AttitudeHint);
                if (name != "reflection")
                {
                    // A rotation round-trips through the quaternion (f32).
                    Matrix3F back = Matrix3F.FromQuaternion(config.AttitudeHint.Value);
                    for (int i = 0; i < 3; i++)
                    {
                        for (int j = 0; j < 3; j++) Assert.True(Math.Abs(back[i, j] - m[i, j]) < 1e-3, $"{name} [{i},{j}]");
                    }
                }
            }
            else
            {
                var e = Assert.Throws<ArgumentException>(() => config.SetAttitudeHint(m));
                Assert.StartsWith(row.GetProperty("error").GetString()!, e.Message, StringComparison.Ordinal);
                Assert.Null(config.AttitudeHint);
            }
        }
    }

    [Fact]
    public void AttitudeHintFromMatrix_HandDerivedQuaternions()
    {
        var config = new SolveConfig();
        config.SetAttitudeHint(new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } });
        Assert.Equal(QuaternionMath.Create(1, 0, 0, 0), config.AttitudeHint);

        // R_z(0.3) = [[c, −s, 0], [s, c, 0], [0, 0, 1]] → (cos 0.15, 0, 0, sin 0.15).
        float c = (float)Math.Cos(0.3), s = (float)Math.Sin(0.3);
        config.SetAttitudeHint(new Matrix3F(c, -s, 0, s, c, 0, 0, 0, 1));
        Quaternion q = config.AttitudeHint!.Value;
        Assert.Equal(Math.Cos(0.15), q.W, 6);
        Assert.Equal(0.0, q.X, 7);
        Assert.Equal(0.0, q.Y, 7);
        Assert.Equal(Math.Sin(0.15), q.Z, 6);

        // A solution's own matrix gives its quaternion back.
        var hint = QuaternionMath.Create(0.5f, 0.5f, -0.5f, 0.5f);
        config.SetAttitudeHint(Matrix3F.FromQuaternion(hint));
        Quaternion r = config.AttitudeHint!.Value;
        Assert.Equal(hint.W, r.W, 6);
        Assert.Equal(hint.X, r.X, 6);
        Assert.Equal(hint.Y, r.Y, 6);
        Assert.Equal(hint.Z, r.Z, 6);
    }

    [Fact]
    public void EarthBarycentricVelocity_FromDateTime_IsBitExact()
    {
        OraclePlatform.RequireGoldenPlatform();
        int n = 0;
        foreach (JsonElement row in Root.GetProperty("ebv").EnumerateArray())
        {
            int[] f = [.. row.GetProperty("datetime").EnumerateArray().Select(e => e.GetInt32())];
            var t = new DateTime(f[0], f[1], f[2], f[3], f[4], f[5], DateTimeKind.Utc).AddTicks(f[6] * 10L);
            Vector3D v = Astrometry.EarthBarycentricVelocity(t);
            JsonElement want = row.GetProperty("v");
            Assert.Equal(Bits(F64(want[0])), Bits(v.X));
            Assert.Equal(Bits(F64(want[1])), Bits(v.Y));
            Assert.Equal(Bits(F64(want[2])), Bits(v.Z));
            // Sub-microsecond ticks are dropped, as a Python datetime has none.
            Vector3D v2 = Astrometry.EarthBarycentricVelocity(t.AddTicks(7));
            Assert.Equal(Bits(v.X), Bits(v2.X));
            n++;
        }
        Assert.Equal(10, n);
    }

    /// <summary>The frame solve with the binding's degree arguments (the golden's solve_synth kwargs).</summary>
    private static SolveResult SolveFrame(PlateSolver solver, out Centroid[] centroids)
    {
        JsonElement frame = Root.GetProperty("frame");
        using JsonDocument ext = OracleData.Load("extract_synth.json");
        JsonElement f = ext.RootElement.GetProperty("frames").EnumerateArray().First(e => e.GetProperty("name").GetString() == frame.GetProperty("name").GetString());
        centroids = SolveGolden.Centroids(f.GetProperty("arms").GetProperty("local64").GetProperty("centroids"), withCov: false);
        JsonElement kw = frame.GetProperty("solve_kwargs");
        SolveConfig config = SolveConfig.CreateDeg(kw.GetProperty("fov_estimate_deg").GetDouble(), frame.GetProperty("width").GetUInt32(), frame.GetProperty("height").GetUInt32());
        config.FovMaxErrorDeg = kw.GetProperty("fov_max_error_deg").GetDouble();
        config.MatchRadius = (float)kw.GetProperty("match_radius").GetDouble();
        config.MatchThreshold = kw.GetProperty("match_threshold").GetDouble();
        config.SolveTimeoutMs = null;
        config.MaxPatternsChecked = kw.GetProperty("max_patterns_checked").GetUInt64();
        config.PatternCheckingStars = kw.GetProperty("pattern_checking_stars").GetUInt32();
        return solver.SolveFromCentroids(centroids, config);
    }

    [Fact]
    public void ArrayForms_MatchOracleAndScalarForms()
    {
        OraclePlatform.RequireGoldenPlatform();
        JsonElement frame = Root.GetProperty("frame");
        PlateSolver solver = OracleDatabases.T3db.CreateSolver();
        SolveResult r = SolveFrame(solver, out _);
        Assert.True(r.IsSuccess);
        Solution s = r.Solution!;
        // The WCS the transforms read, bit for bit.
        Assert.Equal(Bits(F64(frame.GetProperty("theta_deg"))), Bits(s.ThetaDeg));
        Assert.Equal(Bits(F64(frame.GetProperty("crval_ra_deg"))), Bits(s.CrvalRaDeg));
        Assert.Equal(Bits(F64(frame.GetProperty("crval_dec_deg"))), Bits(s.CrvalDecDeg));
        Assert.Equal(Bits(F64(frame.GetProperty("focal_length_px"))), Bits(s.CameraModel.FocalLengthPx));

        JsonElement p2w = frame.GetProperty("pixel_to_world");
        double[] xs = [.. p2w.GetProperty("x").EnumerateArray().Select(F64)];
        double[] ys = [.. p2w.GetProperty("y").EnumerateArray().Select(F64)];
        double[] ra = new double[xs.Length], dec = new double[xs.Length];
        r.PixelToWorld(xs, ys, ra, dec);
        long[] wantRa = [.. p2w.GetProperty("ra_deg").EnumerateArray().Select(e => Bits(F64(e)))];
        long[] wantDec = [.. p2w.GetProperty("dec_deg").EnumerateArray().Select(e => Bits(F64(e)))];
        Assert.Equal(wantRa, ra.Select(Bits).ToArray());
        Assert.Equal(wantDec, dec.Select(Bits).ToArray());
        for (int i = 0; i < xs.Length; i++)
        {
            (double sr, double sd) = s.PixelToWorld(xs[i], ys[i]);
            Assert.Equal(Bits(sr), Bits(ra[i]));
            Assert.Equal(Bits(sd), Bits(dec[i]));
        }

        JsonElement w2p = frame.GetProperty("world_to_pixel");
        double[] ras = [.. w2p.GetProperty("ra_deg").EnumerateArray().Select(F64)];
        double[] decs = [.. w2p.GetProperty("dec_deg").EnumerateArray().Select(F64)];
        double[] x = new double[ras.Length], y = new double[ras.Length];
        s.WorldToPixel(ras, decs, x, y);
        long[] wantX = [.. w2p.GetProperty("x").EnumerateArray().Select(e => Bits(F64(e)))];
        long[] wantY = [.. w2p.GetProperty("y").EnumerateArray().Select(e => Bits(F64(e)))];
        Assert.Equal(wantX, x.Select(Bits).ToArray());
        Assert.Equal(wantY, y.Select(Bits).ToArray());
        Assert.Contains(x, double.IsNaN);
        for (int i = 0; i < ras.Length; i++)
        {
            if (s.WorldToPixel(ras[i], decs[i], out double sx, out double sy))
            {
                Assert.Equal(Bits(sx), Bits(x[i]));
                Assert.Equal(Bits(sy), Bits(y[i]));
            }
            else
            {
                Assert.True(double.IsNaN(x[i]) && double.IsNaN(y[i]));
            }
        }

        Assert.Throws<ArgumentException>(() => s.PixelToWorld(xs, ys.AsSpan(1), ra, dec));
        Assert.Throws<ArgumentException>(() => s.WorldToPixel(ras, decs, x.AsSpan(1), y));
    }

    [Fact]
    public void DegreeConversions_ThroughTrackingFocalLength_MatchOracle()
    {
        JsonElement frame = Root.GetProperty("frame");
        PlateSolver solver = OracleDatabases.T3db.CreateSolver();
        SolveResult lis = SolveFrame(solver, out Centroid[] centroids);
        double[] hint = [.. frame.GetProperty("quaternion_wxyz").EnumerateArray().Select(F64)];
        Assert.Equal(QuaternionMath.Create((float)hint[0], (float)hint[1], (float)hint[2], (float)hint[3]), lis.Quaternion);
        uint w = frame.GetProperty("width").GetUInt32(), h = frame.GetProperty("height").GetUInt32();
        int n = 0;
        foreach (JsonElement row in Root.GetProperty("tracking").EnumerateArray())
        {
            SolveConfig config = SolveConfig.CreateDeg(F64(row.GetProperty("fov_estimate_deg")), w, h);
            config.SetAttitudeHint(hint[0], hint[1], hint[2], hint[3]);
            config.HintUncertaintyDeg = F64(row.GetProperty("hint_uncertainty_deg"));
            config.StrictHint = true;
            config.SolveTimeoutMs = null;
            SolveResult r = solver.SolveFromCentroids(centroids, config);
            Assert.Equal(row.GetProperty("status").GetString(), SolveGolden.StatusName(r));
            Assert.Equal(Bits(F64(row.GetProperty("focal_length_px"))), Bits(r.CameraModel.FocalLengthPx));
            Assert.Equal(row.GetProperty("num_matches").GetUInt32(), r.NumMatches);
            n++;
        }
        Assert.Equal(15, n);
    }

    [Fact]
    public void LogMessages_MatchOracleText()
    {
        OraclePlatform.RequireGoldenPlatform();
        string gaia = PinnedData.RequireGaia();
        _ = PinnedData.Gaia; // sha256 check
        JsonElement logs = Root.GetProperty("logs");
        var capture = new CapturingLogger(LogLevel.Debug);
        string path = Path.Combine(Path.GetTempPath(), $"tetra3sharp-log-{Environment.ProcessId}-{Guid.NewGuid():N}.t3db");
        Tetra3Logging.Logger = capture;
        try
        {
            var config = new GenerateDatabaseConfig { MaxFovDeg = 9.5f, MinFovDeg = 7.8f, StarMaxMagnitude = 8.0f, EpochProperMotionYear = 2026.0 };
            SolverDatabase gen = SolverDatabase.GenerateFromGaia(gaia, config);
            AssertLog(logs.GetProperty("generate"), capture.Take(), gaia, "<gaia>");
            gen.SaveToFile(path);
            AssertLog(logs.GetProperty("save"), capture.Take(), path, "<path>");
            SolverDatabase loaded = SolverDatabase.LoadFromFile(path);
            AssertLog(logs.GetProperty("load"), capture.Take(), null, null);

            PlateSolver solver = loaded.CreateSolver();
            SolveResult r = SolveFrame(solver, out _);
            Assert.True(r.IsSuccess);
            AssertLog(logs.GetProperty("solve"), capture.Take(), null, null);
        }
        finally
        {
            Tetra3Logging.Logger = null;
            File.Delete(path);
        }
    }

    [Fact]
    public void LogMessages_InvalidConfigWarnsAndNonFiniteCentroidsAreReported()
    {
        var capture = new CapturingLogger(LogLevel.Debug);
        Tetra3Logging.Logger = capture;
        try
        {
            PlateSolver solver = OracleDatabases.T3db.CreateSolver();
            SolveResult r = solver.SolveFromCentroids([new Centroid(1, 2)], new SolveConfig());
            Assert.Equal(SolveStatus.InvalidConfig, r.Status);
            (LogLevel level, string text) = Assert.Single(capture.Take());
            Assert.Equal(LogLevel.Warning, level);
            Assert.StartsWith("solve_from_centroids: invalid input: ", text, StringComparison.Ordinal);

            SolveConfig ok = SolveConfig.CreateDeg(8.9, 1280, 720);
            solver.SolveFromCentroids([new Centroid(float.NaN, 0), new Centroid(1, 1), new Centroid(0, float.PositiveInfinity)], ok);
            Assert.Contains((LogLevel.Debug, "Dropped 2 non-finite centroid(s) before solve"), capture.Take());
        }
        finally
        {
            Tetra3Logging.Logger = null;
        }
    }

    private static void AssertLog(JsonElement want, List<(LogLevel Level, string Text)> got, string? path, string? placeholder)
    {
        var wantList = want.EnumerateArray().Select(e => (Level(e[1].GetString()!), e[2].GetString()!)).ToList();
        var gotList = got.Select(g => (g.Level, path is null ? g.Text : g.Text.Replace(path, placeholder, StringComparison.Ordinal))).ToList();
        Assert.Equal(wantList, gotList);
    }

    private static LogLevel Level(string python) => python switch
    {
        "DEBUG" => LogLevel.Debug,
        "INFO" => LogLevel.Information,
        "WARNING" => LogLevel.Warning,
        _ => LogLevel.Error,
    };

    /// <summary>Records the messages logged on the creating thread.</summary>
    internal sealed class CapturingLogger(LogLevel minLevel) : ILogger
    {
        private readonly int _thread = Environment.CurrentManagedThreadId;
        private readonly List<(LogLevel, string)> _entries = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= minLevel;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (Environment.CurrentManagedThreadId != _thread || !IsEnabled(logLevel)) return;
            lock (_entries) _entries.Add((logLevel, formatter(state, exception)));
        }

        public List<(LogLevel Level, string Text)> Take()
        {
            lock (_entries)
            {
                List<(LogLevel, string)> copy = [.. _entries];
                _entries.Clear();
                return copy;
            }
        }
    }
}
