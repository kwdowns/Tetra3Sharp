using Xunit;

namespace Tetra3Sharp.Tests;

public class StarIndexBufferTests
{
    [Fact]
    public void SortAndDedup_SortsAndRemovesDuplicates()
    {
        var b = new StarIndexBuffer(2);
        foreach (int v in new[] { 3, 1, 3, 2, 1, 3 }) b.Add(v);
        Assert.Equal(6, b.Count);
        b.SortAndDedup();
        Assert.Equal([1, 2, 3], b.AsSpan().ToArray());
    }

    [Fact]
    public void Clear_KeepsCapacity()
    {
        var b = new StarIndexBuffer(0);
        for (int i = 0; i < 100; i++) b.Add(i);
        int cap = b.Capacity;
        b.Clear();
        Assert.Equal(0, b.Count);
        Assert.Equal(cap, b.Capacity);
        Assert.Throws<ArgumentOutOfRangeException>(() => b[0]);
    }
}
