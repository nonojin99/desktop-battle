using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Presenter;

/// <summary>
/// ScreenPx placement math for Stage 5 presenter character docking and highlight pulse rectangles.
/// Supports negative secondary-monitor coordinates and mixed-DPI scaling.
/// </summary>
public static class PresenterPlacementMath
{
    public static PxPoint ComputeDockPositionPx(AppContextSnapshot ctx, MonitorInfo monitor)
    {
        double scale = monitor.Scale > 0.0 ? monitor.Scale : 1.0;
        PxRect work = monitor.WorkAreaPx.IsEmpty ? monitor.BoundsPx : monitor.WorkAreaPx;

        double padX = 88.0 * scale;
        double padBottom = 24.0 * scale;
        double minX = work.Left + (48.0 * scale);
        double maxX = Math.Max(minX, work.Right - padX);
        double minY = work.Top + (96.0 * scale);
        double maxY = Math.Max(minY, work.Bottom - padBottom);

        if (ctx.PptMode == PresentationModeKind.SlideShow)
        {
            // Bottom-right corner keeps central slide content unobstructed during live presentations.
            return new PxPoint(maxX, maxY);
        }

        PxRect win = ctx.WindowBoundsPx.IsEmpty ? work : ctx.WindowBoundsPx;
        double desiredX = win.Right - (76.0 * scale);
        double desiredY = Math.Min(win.Bottom - (28.0 * scale), win.Top + Math.Min(win.Height * 0.48, 280.0 * scale));

        return new PxPoint(
            Math.Clamp(desiredX, minX, maxX),
            Math.Clamp(desiredY, minY, maxY));
    }

    public static PxRect ComputeHighlightRectPx(AppContextSnapshot ctx, MonitorInfo monitor)
    {
        double scale = monitor.Scale > 0.0 ? monitor.Scale : 1.0;
        PxRect work = monitor.WorkAreaPx.IsEmpty ? monitor.BoundsPx : monitor.WorkAreaPx;
        PxRect raw = ctx.WindowBoundsPx.IsEmpty ? work : ctx.WindowBoundsPx;

        double left = Math.Max(work.Left, raw.Left);
        double top = Math.Max(work.Top, raw.Top);
        double right = Math.Min(work.Right, raw.Right);
        double bottom = Math.Min(work.Bottom, raw.Bottom);

        if (right - left < 80.0 * scale || bottom - top < 60.0 * scale)
        {
            return work;
        }

        double inset = 6.0 * scale;
        return new PxRect(left + inset, top + inset, right - inset, bottom - inset);
    }
}
