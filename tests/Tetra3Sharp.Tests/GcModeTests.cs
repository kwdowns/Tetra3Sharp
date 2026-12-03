using System.Runtime;
using Xunit;

namespace Tetra3Sharp.Tests;

public class GcModeTests
{
    // The zero-allocation tests read GC.GetAllocatedBytesForCurrentThread. A background GC overlapping
    // the measured window makes it report up to about 8 KB on a thread that allocated nothing, so the
    // test executable must run with concurrent GC off (Directory.Build.props).
    [Fact]
    public void ConcurrentGc_IsOff()
    {
        Assert.Equal(GCLatencyMode.Batch, GCSettings.LatencyMode);
    }
}
