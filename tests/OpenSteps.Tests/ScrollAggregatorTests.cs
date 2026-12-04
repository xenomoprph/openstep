using OpenSteps.Core.Services;

namespace OpenSteps.Tests;

/// <summary>
/// 滚轮聚合器：验证"一串滚动事件 → 一条记录"的换算与抵消规则。
/// 这些用例覆盖了实际录制中最容易出错的三个点：格数折算、正负抵消、清空幂等。
/// </summary>
public sealed class ScrollAggregatorTests
{
    [Fact]
    public void SingleNotchUp_ReportsOneTick()
    {
        var aggregator = new ScrollAggregator();
        aggregator.Add(120);

        var result = aggregator.Flush();

        Assert.NotNull(result);
        Assert.Equal("Up", result!.Direction);
        Assert.Equal(1, result.Ticks);
    }

    [Fact]
    public void ThreeNotchesDown_ReportsThreeTicks()
    {
        var aggregator = new ScrollAggregator();
        aggregator.Add(-120);
        aggregator.Add(-120);
        aggregator.Add(-120);

        var result = aggregator.Flush();

        Assert.NotNull(result);
        Assert.Equal("Down", result!.Direction);
        Assert.Equal(3, result.Ticks);
    }

    [Fact]
    public void OppositeDirections_CancelToNothing()
    {
        var aggregator = new ScrollAggregator();
        aggregator.Add(240);
        aggregator.Add(-240);

        Assert.Null(aggregator.Flush());
        Assert.False(aggregator.HasPending);
    }

    [Fact]
    public void FlushTwice_SecondReturnsNull()
    {
        var aggregator = new ScrollAggregator();
        aggregator.Add(360);

        var first = aggregator.Flush();
        var second = aggregator.Flush();

        Assert.Equal(3, first!.Ticks);
        Assert.Null(second);
    }

    [Fact]
    public void PartialNotch_RoundsUpToOneTick()
    {
        var aggregator = new ScrollAggregator();
        aggregator.Add(40);

        var result = aggregator.Flush();

        Assert.NotNull(result);
        Assert.Equal(1, result!.Ticks);
    }

    [Fact]
    public void HorizontalDominant_ReportsHorizontalDirection()
    {
        var aggregator = new ScrollAggregator();
        aggregator.Add(120, horizontal: true);
        aggregator.Add(240, horizontal: true);

        var result = aggregator.Flush();

        Assert.Equal("Right", result!.Direction);
        Assert.Equal(3, result.Ticks);
    }

    [Theory]
    [InlineData("Up", "向上")]
    [InlineData("Down", "向下")]
    [InlineData("Left", "向左")]
    [InlineData("Right", "向右")]
    public void DescribeDirection_ReturnsChinese(string input, string expected)
    {
        Assert.Equal(expected, ScrollAggregator.DescribeDirection(input));
    }
}
