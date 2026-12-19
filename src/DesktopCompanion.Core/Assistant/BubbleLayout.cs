using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Assistant;

/// <summary>Which edge of the bubble carries the pointer tail.</summary>
public enum BubbleTailSide
{
    /// <summary>Bubble sits above the anchor; tail points down.</summary>
    Bottom = 0,

    /// <summary>Bubble sits below the anchor; tail points up.</summary>
    Top = 1
}

/// <param name="BoundsPx">Bubble rectangle (tail included) in screen pixels.</param>
/// <param name="TailOffsetPx">Tail tip X measured from <c>BoundsPx.Left</c>.</param>
public readonly record struct BubblePlacement(PxRect BoundsPx, BubbleTailSide TailSide, double TailOffsetPx);

/// <summary>
/// Places a speech bubble next to a character's speech anchor, preferring above, flipping below near the top
/// edge, and clamping horizontally inside the monitor work area. Pure math, DPI-agnostic (all pixels).
/// </summary>
public static class BubbleLayout
{
    public static BubblePlacement Place(
        PxPoint anchorPx,
        double widthPx,
        double heightPx,
        PxRect workAreaPx,
        double gapPx = 6.0,
        double marginPx = 8.0,
        double tailInsetPx = 22.0)
    {
        double width = Math.Max(1.0, widthPx);
        double height = Math.Max(1.0, heightPx);

        double minLeft = workAreaPx.Left + marginPx;
        double maxLeft = workAreaPx.Right - marginPx - width;
        double left = anchorPx.X - (width * 0.5);
        left = maxLeft < minLeft ? minLeft : Math.Clamp(left, minLeft, maxLeft);

        double aboveTop = anchorPx.Y - gapPx - height;
        BubbleTailSide side;
        double top;
        if (aboveTop >= workAreaPx.Top + marginPx)
        {
            side = BubbleTailSide.Bottom;
            top = aboveTop;
        }
        else
        {
            side = BubbleTailSide.Top;
            top = anchorPx.Y + gapPx;
            double maxTop = workAreaPx.Bottom - marginPx - height;
            if (top > maxTop)
            {
                top = Math.Max(workAreaPx.Top + marginPx, maxTop);
            }
        }

        double inset = Math.Min(tailInsetPx, width * 0.5);
        double tail = Math.Clamp(anchorPx.X - left, inset, width - inset);
        return new BubblePlacement(PxRect.FromXYWH(left, top, width, height), side, tail);
    }
}
