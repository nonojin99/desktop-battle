using DesktopCompanion.Core.Assistant;
using DesktopCompanion.Core.Contracts;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class BubbleLayoutTests
{
    private static readonly PxRect Work = PxRect.FromLTRB(0, 0, 1920, 1040);

    [Fact]
    public void Default_IsCenteredAboveAnchor_TailDown()
    {
        BubblePlacement p = BubbleLayout.Place(new PxPoint(960, 800), 300, 200, Work, gapPx: 6);
        Assert.Equal(BubbleTailSide.Bottom, p.TailSide);
        Assert.Equal(810, p.BoundsPx.Left);
        Assert.Equal(594, p.BoundsPx.Top);
        Assert.Equal(150, p.TailOffsetPx);
    }

    [Fact]
    public void NearTop_FlipsBelow_TailUp()
    {
        BubblePlacement p = BubbleLayout.Place(new PxPoint(960, 100), 300, 200, Work, gapPx: 6);
        Assert.Equal(BubbleTailSide.Top, p.TailSide);
        Assert.Equal(106, p.BoundsPx.Top);
    }

    [Fact]
    public void NearRightEdge_ClampsInside_TailFollowsAnchor()
    {
        BubblePlacement p = BubbleLayout.Place(new PxPoint(1910, 800), 300, 200, Work, marginPx: 8, tailInsetPx: 22);
        Assert.Equal(1920 - 8 - 300, p.BoundsPx.Left);
        Assert.Equal(300 - 22, p.TailOffsetPx);
    }

    [Fact]
    public void SecondMonitorWithNegativeCoordinates_StaysInside()
    {
        PxRect left = PxRect.FromLTRB(-1920, 0, 0, 1040);
        BubblePlacement p = BubbleLayout.Place(new PxPoint(-1915, 500), 300, 200, left);
        Assert.True(p.BoundsPx.Left >= left.Left);
        Assert.True(p.BoundsPx.Right <= left.Right);
    }

    [Fact]
    public void TallBubbleOnShortScreen_IsPinnedToTopMargin()
    {
        BubblePlacement p = BubbleLayout.Place(new PxPoint(500, 50), 300, 1200, Work);
        Assert.Equal(8, p.BoundsPx.Top);
    }
}
