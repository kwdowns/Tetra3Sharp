using Tetra3Sharp.Numerics;
using Xunit;

namespace Tetra3Sharp.Tests;

public class CentroidTests
{
    [Fact]
    public void UVec_OriginIsBoresight()
    {
        var u = new Centroid(0f, 0f).UVec(1e-4f);
        Assert.Equal((0f, 0f, 1f), (u.X, u.Y, u.Z));
    }

    [Fact]
    public void UVec_IsLiteralNormalisation()
    {
        const float ps = 2.5e-4f;
        var c = new Centroid(-317.25f, 211.5f, 12f);
        var u = c.UVec(ps);
        float x = -317.25f * ps;
        float y = 211.5f * ps;
        float n = MathF.Sqrt(x * x + y * y + 1f * 1f);
        Assert.Equal(BitConverter.SingleToUInt32Bits(x / n), BitConverter.SingleToUInt32Bits(u.X));
        Assert.Equal(BitConverter.SingleToUInt32Bits(y / n), BitConverter.SingleToUInt32Bits(u.Y));
        Assert.Equal(BitConverter.SingleToUInt32Bits(1f / n), BitConverter.SingleToUInt32Bits(u.Z));
        // +X right, +Y down: signs follow the pixel offsets.
        Assert.True(u.X < 0f && u.Y > 0f && u.Z > 0f);
        Assert.True(MathF.Abs(u.Norm() - 1f) < 1e-6f);
    }

    [Fact]
    public void Equality_IsPartialEq()
    {
        var cov = new Matrix2F(1f, 0.5f, 0.5f, 2f);
        Assert.Equal(new Centroid(1f, 2f, 3f, cov), new Centroid(1f, 2f, 3f, new Matrix2F(1f, 0.5f, 0.5f, 2f)));
        Assert.NotEqual(new Centroid(1f, 2f, 3f, cov), new Centroid(1f, 2f, 3f));
        Assert.NotEqual(new Centroid(1f, 2f, 3f), new Centroid(1f, 2f));
        Assert.NotEqual(new Centroid(1f, 2f, float.NaN), new Centroid(1f, 2f, float.NaN));
        Assert.Equal(new Centroid(0f, 2f), new Centroid(-0f, 2f));
        Assert.Equal(0.5f, cov[1, 0]);
        Assert.Equal(2f, cov[1, 1]);
    }
}
