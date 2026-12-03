// Ported to C# from tetra3 0.14.0 (src/solver/database.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Microsoft.Extensions.Logging;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

/// <summary><c>version_1_load_warns_and_version_2_does_not</c>, through <see cref="Tetra3Logging.Logger"/>.</summary>
[Collection(GlobalStateTests.Name)]
public sealed class FormatOneWarningTests
{
    [Fact]
    public void Version1LoadWarnsAndVersion2DoesNot()
    {
        var logger = new BindingMiscOracleTests.CapturingLogger(LogLevel.Warning);
        ILogger? previous = Tetra3Logging.Logger;
        Tetra3Logging.Logger = logger;
        try
        {
            SolverDatabase db = DatabaseTests.TinyDb();
            SolverDatabase.FromBytes(db.ToBytes());
            Assert.DoesNotContain(logger.Take(), e => e.Text.Contains("format-1", StringComparison.Ordinal));

            SolverDatabase.FromBytes(LegacyDatabaseWriter.V1Payload(db));
            var warnings = logger.Take().Where(e => e.Level == LogLevel.Warning && e.Text.StartsWith("Loaded a format-1 solver database", StringComparison.Ordinal)).ToList();
            Assert.Single(warnings);
        }
        finally
        {
            Tetra3Logging.Logger = previous;
        }
    }
}
