using System.Diagnostics.Metrics;
using System.Numerics;
using System.Reflection;
using Tetra3Sharp.Tests.Fixtures;
using Tetra3Sharp.Tests.Solver;
using Xunit;

namespace Tetra3Sharp.Tests;

/// <summary>
/// The <c>Tetra3Sharp</c> meter through a <see cref="MeterListener"/>: each instrument fires with the
/// right unit, value and tags, and warm solves and extractions allocate nothing with no listener
/// and with an allocation-free one. Listeners are process-wide, hence the non-parallel collection.
/// </summary>
[Collection(GlobalStateTests.Name)]
public sealed class MetricsTests
{
    private const string Status = "tetra3sharp.solve.status";
    private const string Mode = "tetra3sharp.solve.mode";

    private static float[] Scene() => StarScenes.RenderStars(256, 200, 100f, 20f, 8f, 1.5f,
        [(40.3f, 50.2f, 900f), (200.7f, 60.1f, 1500f), (120.5f, 150.5f, 700f), (60f, 170f, 400f), (230f, 180f, 1100f)]);

    [Fact]
    public void Meter_HasThePackageVersion_AndTheDocumentedInstruments()
    {
        using var collector = new Collector();
        _ = Tetra3Metrics.SolveDuration; // publishes the instruments
        string version = typeof(SolverDatabase).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        int plus = version.IndexOf('+', StringComparison.Ordinal);
        Assert.Equal(plus >= 0 ? version[..plus] : version, Tetra3Metrics.Meter.Version);
        Assert.Equal("Tetra3Sharp", Tetra3Metrics.Meter.Name);

        Dictionary<string, string?> units = collector.Instruments.ToDictionary(i => i.Name, i => i.Unit);
        Assert.Equal(
            new Dictionary<string, string?>
            {
                ["tetra3sharp.solve.duration"] = "s",
                ["tetra3sharp.solves"] = "{solve}",
                ["tetra3sharp.solve.patterns_checked"] = "{pattern}",
                ["tetra3sharp.solve.candidates_tested"] = "{candidate}",
                ["tetra3sharp.solve.verifications"] = "{verification}",
                ["tetra3sharp.extraction.duration"] = "s",
                ["tetra3sharp.extraction.centroids"] = "{centroid}",
                ["tetra3sharp.database.generation.duration"] = "s",
                ["tetra3sharp.database.load.duration"] = "s",
            },
            units);
        Assert.All(collector.Instruments, i => Assert.False(string.IsNullOrEmpty(i.Description)));
    }

    [Fact]
    public void Solve_InvalidConfigAndTooFew_RecordStatusAndMode()
    {
        PlateSolver solver = DatabaseTests.TinyDb().CreateSolver();
        using var collector = new Collector();

        Assert.Equal(SolveStatus.InvalidConfig, solver.SolveFromCentroids([new Centroid(1, 2)], new SolveConfig()).Status);
        Measurement d = Assert.Single(collector.Take("tetra3sharp.solve.duration"));
        Assert.Equal("invalid_config", d.Tags[Status]);
        Assert.Equal("lost_in_space", d.Tags[Mode]);
        Assert.True(d.Value >= 0 && d.Value < 1);
        Measurement n = Assert.Single(collector.Take("tetra3sharp.solves"));
        Assert.Equal(1, n.Value);
        Assert.Equal(d.Tags, n.Tags);
        Assert.Empty(collector.Take("tetra3sharp.solve.patterns_checked"));
        Assert.Empty(collector.Take("tetra3sharp.solve.verifications"));

        var hinted = new SolveConfig { AttitudeHint = Quaternion.Identity };
        solver.SolveFromCentroids([new Centroid(1, 2)], hinted);
        Assert.Equal("tracking", Assert.Single(collector.Take("tetra3sharp.solves")).Tags[Mode]);

        SolveConfig ok = SolveConfig.CreateDeg(8.9, 1280, 720);
        Assert.Equal(SolveStatus.TooFew, solver.SolveFromCentroids([new Centroid(0, 0), new Centroid(5, 5), new Centroid(9, 1)], ok).Status);
        Measurement tooFew = Assert.Single(collector.Take("tetra3sharp.solves"));
        Assert.Equal("too_few", tooFew.Tags[Status]);
        Assert.Equal("lost_in_space", tooFew.Tags[Mode]);
        Assert.Empty(collector.Take("tetra3sharp.solve.patterns_checked"));
        Assert.Empty(collector.Take("tetra3sharp.solve.candidates_tested"));
        Assert.Equal(0, Assert.Single(collector.Take("tetra3sharp.solve.verifications")).Value);
    }

    [Fact]
    public void Solve_LostInSpaceTrackingAndTimeout_RecordTheSearch()
    {
        (PlateSolver solver, Centroid[] c, SolveConfig lis, SolveConfig track) = WarmSolve.Setup();
        using var collector = new Collector();

        SolveResult r = solver.SolveFromCentroids(c, lis);
        Assert.True(r.IsSuccess);
        Measurement d = Assert.Single(collector.Take("tetra3sharp.solve.duration"));
        Assert.Equal("match_found", d.Tags[Status]);
        Assert.Equal("lost_in_space", d.Tags[Mode]);
        Assert.Equal((double)(r.SolveTimeMs / 1000.0), d.Value);
        Assert.Equal(d.Tags, Assert.Single(collector.Take("tetra3sharp.solves")).Tags);
        Measurement p = Assert.Single(collector.Take("tetra3sharp.solve.patterns_checked"));
        Assert.Equal((double)solver.LastPatternsChecked, p.Value);
        Assert.True(p.Value >= 1);
        Assert.Equal("match_found", p.Tags[Status]);
        Measurement k = Assert.Single(collector.Take("tetra3sharp.solve.candidates_tested"));
        Assert.Equal((double)solver.LastCandidatesTested, k.Value);
        Assert.True(k.Value >= 1);
        // Each tested candidate is verified once, and the accepted one again after refinement.
        Measurement v = Assert.Single(collector.Take("tetra3sharp.solve.verifications"));
        Assert.True(v.Value >= k.Value + 1, $"{v.Value} verifications, {k.Value} candidates");
        Assert.Equal("lost_in_space", v.Tags[Mode]);

        Assert.True(solver.SolveFromCentroids(c, track).IsSuccess);
        Measurement t = Assert.Single(collector.Take("tetra3sharp.solves"));
        Assert.Equal("match_found", t.Tags[Status]);
        Assert.Equal("tracking", t.Tags[Mode]);
        Assert.Empty(collector.Take("tetra3sharp.solve.patterns_checked"));
        Measurement tv = Assert.Single(collector.Take("tetra3sharp.solve.verifications"));
        Assert.Equal(1, tv.Value);
        Assert.Equal("tracking", tv.Tags[Mode]);

        // A hint far off with fall-back: the lost-in-space search produces the result.
        track.AttitudeHint = new Quaternion(1, 0, 0, 0);
        track.StrictHint = false;
        Assert.True(solver.SolveFromCentroids(c, track).IsSuccess);
        Assert.Equal("lost_in_space", Assert.Single(collector.Take("tetra3sharp.solves")).Tags[Mode]);
        Assert.Single(collector.Take("tetra3sharp.solve.patterns_checked"));

        lis.MaxPatternsChecked = 1;
        lis.MatchMaxError = 1e-6f;
        lis.MatchThreshold = 1e-300;
        Assert.Equal(SolveStatus.Timeout, solver.SolveFromCentroids(c, lis).Status);
        Assert.Equal("timeout", Assert.Single(collector.Take("tetra3sharp.solves")).Tags[Status]);
        Assert.Equal(1, Assert.Single(collector.Take("tetra3sharp.solve.patterns_checked")).Value);
    }

    [Fact]
    public void Extraction_RecordsDurationAndCentroidsByMethod()
    {
        float[] px = Scene();
        var ex = new CentroidExtractor(256, 200);
        Span<Centroid> output = new Centroid[64];
        using var collector = new Collector();

        Assert.Equal(CentroidExtractionStatus.Ok, ex.ExtractFromRaw(px, 256, 200, new CentroidExtractionConfig(), output, out CentroidExtractionStats ccl));
        Assert.Equal(CentroidExtractionStatus.Ok, ex.ExtractFast(px, 256, 200, new FastCentroidConfig(), output, out CentroidExtractionStats fast));
        Assert.Equal(CentroidExtractionStatus.InvalidInput, ex.ExtractFast(px, 1000, 1000, new FastCentroidConfig(), output, out _));

        List<Measurement> durations = collector.Take("tetra3sharp.extraction.duration");
        Assert.Equal(new object?[] { "ccl", "fast" }, durations.Select(m => m.Tags["tetra3sharp.extraction.method"]));
        Assert.All(durations, m => Assert.True(m.Value > 0 && m.Value < 10));
        List<Measurement> counts = collector.Take("tetra3sharp.extraction.centroids");
        Assert.Equal(new object?[] { "ccl", "fast" }, counts.Select(m => m.Tags["tetra3sharp.extraction.method"]));
        Assert.Equal(new[] { ccl.Count, fast.Count }, counts.Select(m => (int)m.Value));
        Assert.True(ccl.Count >= 5);
    }

    [Fact]
    public void DatabaseGenerationAndLoads_RecordDurations()
    {
        var stars = new CatalogStar[40];
        for (int i = 0; i < stars.Length; i++) stars[i] = new CatalogStar(1000 + i, 0.15f * i, (0.07f * (i % 20)) - 0.7f, i / 2);
        var config = new GenerateDatabaseConfig { MaxFovDeg = 115.0f, VerificationStarsPerFov = 1, PatternsPerLatticeField = 5, LatticeFieldOversampling = 2 };
        using var collector = new Collector();

        SolverDatabase db = SolverDatabase.GenerateFromStarList(stars, config, 2016.0);
        Measurement g = Assert.Single(collector.Take("tetra3sharp.database.generation.duration"));
        Assert.True(g.Value > 0);
        Assert.Empty(g.Tags);

        SolverDatabase.FromBytes(db.ToBytes());
        using SolverDatabase mapped = SolverDatabase.LoadMapped(db.ToMappedBytes());
        List<Measurement> loads = collector.Take("tetra3sharp.database.load.duration");
        Assert.Equal(new object?[] { "t3db", "t3m" }, loads.Select(m => m.Tags["tetra3sharp.database.format"]));
        Assert.All(loads, m => Assert.True(m.Value > 0));
    }

    [Fact]
    public void NoListener_WarmExtractionAllocatesNothing()
    {
        Assert.False(Tetra3Metrics.ExtractionDuration.Enabled);
        Assert.Equal(0, WarmExtractionAllocations());
    }

    [Fact]
    public void NoListener_WarmSolveAllocatesNothing()
    {
        Assert.False(Tetra3Metrics.SolveDuration.Enabled);
        (PlateSolver solver, Centroid[] c, SolveConfig lis, SolveConfig track) = WarmSolve.Setup();
        Assert.Equal(0, WarmSolve.Allocations(solver, c, lis, track));
    }

    [Fact]
    public void AllocationFreeListener_WarmExtractionAllocatesNothing()
    {
        var sink = new CountingSink();
        using MeterListener listener = sink.Start();
        Assert.True(Tetra3Metrics.ExtractionDuration.Enabled);
        Assert.Equal(0, WarmExtractionAllocations());
        Assert.True(sink.Measurements > 0);
        Assert.Equal(sink.Measurements, sink.TaggedMeasurements);
    }

    [Fact]
    public void AllocationFreeListener_WarmSolveAllocatesNothing()
    {
        (PlateSolver solver, Centroid[] c, SolveConfig lis, SolveConfig track) = WarmSolve.Setup();
        var sink = new CountingSink();
        using MeterListener listener = sink.Start();
        Assert.True(Tetra3Metrics.SolveDuration.Enabled);
        Assert.Equal(0, WarmSolve.Allocations(solver, c, lis, track));
        Assert.True(sink.Measurements > 0);
        Assert.Equal(sink.Measurements, sink.TaggedMeasurements);
    }

    /// <summary>Bytes the calling thread allocates over warm CCL and fast extractions of one frame.</summary>
    private static long WarmExtractionAllocations()
    {
        float[] px = Scene();
        var ex = new CentroidExtractor(256, 200);
        var output = new Centroid[64];
        var ccl = new CentroidExtractionConfig();
        var fast = new FastCentroidConfig();
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(CentroidExtractionStatus.Ok, ex.ExtractFromRaw(px, 256, 200, ccl, output, out _));
            Assert.Equal(CentroidExtractionStatus.Ok, ex.ExtractFast(px, 256, 200, fast, output, out _));
        }
        long t0 = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            ex.ExtractFromRaw(px, 256, 200, ccl, output, out _);
            ex.ExtractFast(px, 256, 200, fast, output, out _);
        }
        return GC.GetAllocatedBytesForCurrentThread() - t0;
    }

    /// <summary>One measurement: instrument name, value (widened to double) and tags.</summary>
    private sealed record Measurement(string Instrument, double Value, Dictionary<string, object?> Tags);

    /// <summary>Collects the Tetra3Sharp measurements recorded on the creating thread.</summary>
    private sealed class Collector : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly int _thread = Environment.CurrentManagedThreadId;
        private readonly List<Measurement> _items = [];

        public Collector()
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name != Tetra3Metrics.MeterName) return;
                lock (Instruments) Instruments.Add(instrument);
                listener.EnableMeasurementEvents(instrument);
            };
            _listener.SetMeasurementEventCallback<double>((i, v, tags, _) => Add(i, v, tags));
            _listener.SetMeasurementEventCallback<long>((i, v, tags, _) => Add(i, v, tags));
            _listener.Start();
        }

        public List<Instrument> Instruments { get; } = [];

        private void Add(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            if (Environment.CurrentManagedThreadId != _thread) return;
            var t = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, object?> kv in tags) t[kv.Key] = kv.Value;
            lock (_items) _items.Add(new Measurement(instrument.Name, value, t));
        }

        /// <summary>The measurements of <paramref name="instrument"/> since the last call, oldest first.</summary>
        public List<Measurement> Take(string instrument)
        {
            lock (_items)
            {
                List<Measurement> found = [.. _items.Where(m => m.Instrument == instrument)];
                _items.RemoveAll(m => m.Instrument == instrument);
                return found;
            }
        }

        public void Dispose() => _listener.Dispose();
    }

    /// <summary>
    /// A listener whose callbacks allocate nothing: they count measurements and check each tag's key
    /// is one of the library's, using only the span and fields.
    /// </summary>
    private sealed class CountingSink
    {
        private long _measurements;
        private long _tagged;

        public long Measurements => Interlocked.Read(ref _measurements);

        public long TaggedMeasurements => Interlocked.Read(ref _tagged);

        public MeterListener Start()
        {
            var listener = new MeterListener
            {
                InstrumentPublished = (instrument, l) =>
                {
                    if (instrument.Meter.Name == Tetra3Metrics.MeterName) l.EnableMeasurementEvents(instrument);
                },
            };
            listener.SetMeasurementEventCallback<double>(OnDouble);
            listener.SetMeasurementEventCallback<long>(OnLong);
            listener.Start();
            return listener;
        }

        private void OnDouble(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state) => Count(tags);

        private void OnLong(Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state) => Count(tags);

        private void Count(ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            Interlocked.Increment(ref _measurements);
            bool known = tags.Length > 0;
            foreach (KeyValuePair<string, object?> kv in tags)
            {
                known &= kv.Key.StartsWith("tetra3sharp.", StringComparison.Ordinal) && kv.Value is string;
            }
            if (known) Interlocked.Increment(ref _tagged);
        }
    }
}
