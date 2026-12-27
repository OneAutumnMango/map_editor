using MapEditor.Format.Records;
using Xunit;

namespace MapEditor.Format.Tests;

public class LapCounterTests
{
    [Fact]
    public void OneLapFinishesOnFirstCrossing()
    {
        Assert.True(new LapCounter().OnFinishCrossed(0, 1, true, out _));
    }

    [Fact]
    public void ThreeLapsFinishOnThirdCrossing()
    {
        var c = new LapCounter();
        Assert.False(c.OnFinishCrossed(0, 3, true, out int lap));
        Assert.Equal(2, lap);
        Assert.False(c.OnFinishCrossed(0, 3, true, out lap));
        Assert.Equal(3, lap);
        Assert.True(c.OnFinishCrossed(0, 3, true, out _));
    }

    [Fact]
    public void MissingCheckpointsPassThroughWithoutCounting()
    {
        var c = new LapCounter();
        Assert.True(c.OnFinishCrossed(0, 3, false, out _));
        Assert.False(c.OnFinishCrossed(0, 3, true, out int lap));
        Assert.Equal(2, lap);
    }

    [Fact]
    public void PlayersCountIndependently()
    {
        var c = new LapCounter();
        c.OnFinishCrossed(0, 3, true, out _);
        c.OnFinishCrossed(0, 3, true, out _);
        Assert.False(c.OnFinishCrossed(1, 3, true, out int lap));
        Assert.Equal(2, lap);
        Assert.True(c.OnFinishCrossed(0, 3, true, out _));
    }

    [Fact]
    public void ResetRestarts()
    {
        var c = new LapCounter();
        c.OnFinishCrossed(0, 3, true, out _);
        c.OnFinishCrossed(0, 3, true, out _);
        c.Reset();
        Assert.False(c.OnFinishCrossed(0, 3, true, out int lap));
        Assert.Equal(2, lap);
    }
}
