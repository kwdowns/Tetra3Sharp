using Microsoft.Extensions.Logging;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Catalogs;

/// <summary>
/// The Hipparcos catalogue's log messages during <see cref="SolverDatabase.GenerateFromHipparcos"/>:
/// the read, the read count and the skipped lines. Sets the process-wide logger.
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
        var logger = new CapturingLogger(LogLevel.Information);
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
            List<LogEntry> entries = logger.Take();
            LogEntry reading = CapturingLogger.Single(entries, 104);
            Assert.Equal(LogLevel.Information, reading.Level);
            Assert.Equal(path, reading.Values["CatalogPath"]);
            LogEntry skipped = CapturingLogger.Single(entries, 106);
            Assert.Equal(LogLevel.Warning, skipped.Level);
            Assert.Equal(1, skipped.Values["SkippedCount"]);
            LogEntry read = CapturingLogger.Single(entries, 105);
            Assert.Equal(LogLevel.Information, read.Level);
            Assert.Equal(1, read.Values["StarCount"]);
        }
        finally
        {
            Tetra3Logging.Logger = previous;
        }
    }
}
