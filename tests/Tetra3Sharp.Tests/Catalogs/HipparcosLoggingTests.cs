using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Tetra3Sharp.Solver;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Catalogs;

/// <summary>
/// The Hipparcos log sites (<c>catalogs/hipparcos.rs</c>, <c>generate_from_hipparcos</c>) and the
/// nanosecond resolution of profiled spans. Both touch process-wide switches.
/// </summary>
[Collection(GlobalStateTests.Name)]
public sealed class HipparcosLoggingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tetra3sharp-hiplog-" + Guid.NewGuid().ToString("N"));

    public HipparcosLoggingTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void GenerateFromHipparcos_LogsLoadAndSkippedLines()
    {
        string star = HipparcosTests.Record("1", "0.0000159148", "0.0190163996", "-4.55", "-1.19", "9.2043", "0.482");
        string path = Path.Combine(_dir, "hip2.dat");
        File.WriteAllText(path, star + "\n" + new string('x', 200) + "\n");
        var logger = new BindingMiscOracleTests.CapturingLogger(LogLevel.Information);
        ILogger? previous = Tetra3Logging.Logger;
        Tetra3Logging.Logger = logger;
        try
        {
            try
            {
                SolverDatabase.GenerateFromHipparcos(path, new GenerateDatabaseConfig { MaxFovDeg = 20f, StarMaxMagnitude = 12f });
            }
            catch (Tetra3Exception)
            {
                // A one-star catalogue may not make a usable database; only the log lines matter here.
            }
            List<(LogLevel Level, string Text)> entries = logger.Take();
            Assert.Contains((LogLevel.Information, $"Loading Hipparcos catalog from {path}"), entries);
            Assert.Contains((LogLevel.Warning, "Hipparcos catalog: skipped 1 unparseable line(s)"), entries);
            Assert.Contains((LogLevel.Information, "Loaded 1 raw Hipparcos entries"), entries);
        }
        finally
        {
            Tetra3Logging.Logger = previous;
        }
    }

    [Fact]
    public void ShortSpansRecordNonZeroNanoseconds()
    {
        bool was = SolverProfiling.Enabled;
        SolverProfiling.Enabled = true;
        try
        {
            SolverProfiling.Reset();
            long start = Profiling.Start();
            long until = Stopwatch.GetTimestamp() + Math.Max(1, Stopwatch.Frequency / 1_000_000); // about 1 µs
            while (Stopwatch.GetTimestamp() < until)
            {
            }
            Profiling.Stop(ProfileBucket.Svd, start);
            SolverProfilingBucket b = Assert.Single(SolverProfiling.Snapshot());
            Assert.Equal(1UL, b.Count);
            Assert.True(b.TotalNanoseconds >= 500, $"{b.TotalNanoseconds} ns");
        }
        finally
        {
            SolverProfiling.Reset();
            SolverProfiling.Enabled = was;
        }
    }
}
