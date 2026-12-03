using Xunit;

namespace Tetra3Sharp.Tests;

public class ErrorTests
{
    [Fact]
    public void Messages_FollowRustDisplay()
    {
        Assert.Equal("invalid catalog: bad magic", PlateSolveException.InvalidCatalog("bad magic").Message);
        Assert.Equal("invalid input: fov", PlateSolveException.InvalidInput("fov").Message);
        Assert.Equal("postcard error: eof", PlateSolveException.Postcard("eof").Message);

        var io = new FileNotFoundException("missing");
        var e = PlateSolveException.Io(io);
        Assert.Equal(PlateSolveErrorKind.Io, e.Kind);
        Assert.Equal("I/O error: missing", e.Message);
        Assert.Same(io, e.InnerException);
        Assert.Equal("missing", e.Detail);
    }
}
