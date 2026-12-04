using Xunit;

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>
/// Tests that switch process-wide state (<see cref="Tetra3Logging.Logger"/>, a
/// <see cref="System.Diagnostics.Metrics.MeterListener"/>) or measure allocations that state would disturb. The
/// collection runs on its own, after the parallel ones, so a switch flipped here never reaches a
/// test that measures allocations elsewhere.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GlobalStateTests
{
    public const string Name = "Process-wide solver state";
}
