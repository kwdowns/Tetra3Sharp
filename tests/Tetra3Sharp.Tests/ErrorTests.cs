using Xunit;

namespace Tetra3Sharp.Tests;

public class ErrorTests
{
    [Fact]
    public void Messages_FollowRustDisplay()
    {
        Assert.Equal("invalid catalog: bad magic", Tetra3Exception.InvalidCatalog("bad magic").Message);
        Assert.Equal("invalid input: fov", Tetra3Exception.InvalidInput("fov").Message);
        Assert.Equal("postcard error: eof", Tetra3Exception.Postcard("eof").Message);

        var io = new FileNotFoundException("missing");
        var e = Tetra3Exception.Io(io);
        Assert.Equal(Tetra3ErrorKind.Io, e.Kind);
        Assert.Equal("I/O error: missing", e.Message);
        Assert.Same(io, e.InnerException);
        Assert.Equal("missing", e.Detail);
    }
}
