using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Presenter;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class PresenterPlacementMathTests
{
    [Fact]
    public void ComputeDockPositionPx_SlideShow_DocksBottomRightInsideWorkArea()
    {
        var mon = new MonitorInfo(1, "DISPLAY1", new PxRect(0, 0, 1920, 1080), new PxRect(0, 0, 1920, 1040), 96, 1.0, true);
        var ctx = AppContextSnapshot.Create(
            AppCategory.PowerPoint, "powerpnt", "screenClass", "Deck.pptx",
            new PxRect(0, 0, 1920, 1080), PresentationModeKind.SlideShow);

        PxPoint dock = PresenterPlacementMath.ComputeDockPositionPx(ctx, mon);

        Assert.True(dock.X >= 1700 && dock.X <= 1920);
        Assert.True(dock.Y >= 980 && dock.Y <= 1040);
    }

    [Fact]
    public void ComputeDockPositionPx_NegativeSecondaryMonitor_ClampsInsideNegativeWorkArea()
    {
        var mon = new MonitorInfo(2, "DISPLAY2", new PxRect(-1920, 0, 0, 1080), new PxRect(-1920, 0, 0, 1040), 144, 1.5, false);
        var ctx = AppContextSnapshot.Create(
            AppCategory.CodeEditor, "code", "Chrome_WidgetWin_1", "App.cs",
            new PxRect(-1800, 120, -200, 900));

        PxPoint dock = PresenterPlacementMath.ComputeDockPositionPx(ctx, mon);
        PxRect highlight = PresenterPlacementMath.ComputeHighlightRectPx(ctx, mon);

        Assert.InRange(dock.X, -1920, 0);
        Assert.InRange(dock.Y, 0, 1040);
        Assert.True(highlight.Left >= -1920 && highlight.Right <= 0);
        Assert.True(highlight.Top >= 0 && highlight.Bottom <= 1040);
    }
}
