using Microsoft.Extensions.Logging;
using Tetra3Sharp.Tests.Fixtures;
using Xunit;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>Loading a format-1 database logs the deprecation warning (event 132); format 2 does not.</summary>
[Collection(GlobalStateTests.Name)]
public sealed class FormatOneWarningTests
{
    [Fact]
    public void Version1LoadWarnsAndVersion2DoesNot()
    {
        var logger = new CapturingLogger(LogLevel.Warning);
        ILogger? previous = Tetra3Logging.Logger;
        Tetra3Logging.Logger = logger;
        try
        {
            SolverDatabase db = DatabaseTests.TinyDb();
            SolverDatabase.FromBytes(db.ToBytes());
            Assert.DoesNotContain(logger.Take(), e => e.EventId.Id == 132);

            SolverDatabase.FromBytes(LegacyDatabaseWriter.V1Payload(db));
            Assert.Equal(LogLevel.Warning, CapturingLogger.Single(logger.Take(), 132).Level);
        }
        finally
        {
            Tetra3Logging.Logger = previous;
        }
    }
}
