using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Physics;

/// <summary>
/// Extracts walkable top-edge segments from Z-ordered desktop windows by subtracting
/// higher-Z-order occluders, clamping to monitor bounds, merging contiguous spans,
/// and pruning segments shorter than <paramref name="minSegmentLengthPx"/>.
/// </summary>
public static class SegmentMath
{
    public const double DefaultMinSegmentLengthPx = 24.0;
    private const double MergeEpsilon = 0.5;

    public static IReadOnlyList<PxSegment> ExtractWalkableSegments(
        IReadOnlyList<WindowSnapshot> windows,
        IReadOnlyList<MonitorInfo>? monitors = null,
        double minSegmentLengthPx = DefaultMinSegmentLengthPx,
        double headroomPx = 0.0,
        bool avoidCaptionButtons = false)
    {
        if (windows is null || windows.Count == 0)
        {
            return Array.Empty<PxSegment>();
        }

        // Sort front-to-back (ascending ZOrder: 0 is topmost).
        var ordered = new List<WindowSnapshot>(windows.Count);
        for (int i = 0; i < windows.Count; i++)
        {
            WindowSnapshot w = windows[i];
            if (w.IsMinimized || w.IsCloaked || w.BoundsPx.IsEmpty)
            {
                continue;
            }

            ordered.Add(w);
        }

        ordered.Sort((a, b) => a.ZOrder.CompareTo(b.ZOrder));

        var result = new List<PxSegment>(ordered.Count);
        var workingIntervals = new List<(double X0, double X1)>(8);

        for (int i = 0; i < ordered.Count; i++)
        {
            WindowSnapshot candidate = ordered[i];

            // Maximized and fullscreen windows still occlude windows behind them (handled in inner loop),
            // but their own top border is not a walkable perch.
            if (candidate.IsMaximized || candidate.IsFullscreen)
            {
                continue;
            }

            double edgeY = candidate.BoundsPx.Top;
            workingIntervals.Clear();

            if (monitors is { Count: > 0 })
            {
                ClipToMonitors(candidate.BoundsPx.Left, candidate.BoundsPx.Right, edgeY, monitors, workingIntervals);
                if (workingIntervals.Count == 0)
                {
                    continue;
                }
            }
            else
            {
                workingIntervals.Add((candidate.BoundsPx.Left, candidate.BoundsPx.Right));
            }

            // Subtract all higher-Z-order windows (indices 0 .. i - 1) that cover edgeY (and optional headroom).
            double bandTop = edgeY - Math.Max(0.0, headroomPx);
            for (int j = 0; j < i && workingIntervals.Count > 0; j++)
            {
                PxRect occ = ordered[j].BoundsPx;
                if (occ.Top <= edgeY && occ.Bottom >= bandTop)
                {
                    SubtractIntervalInPlace(workingIntervals, occ.Left, occ.Right);
                }
            }

            // Optionally keep characters off window caption buttons (minimize/maximize/close).
            if (avoidCaptionButtons &&
                workingIntervals.Count > 0 &&
                candidate.CaptionButtonsPx is { IsEmpty: false } caption &&
                caption.Top <= edgeY + 40.0 &&
                caption.Bottom >= bandTop)
            {
                SubtractIntervalInPlace(workingIntervals, caption.Left, caption.Right);
            }

            if (workingIntervals.Count == 0)
            {
                continue;
            }

            MergeIntervalsInPlace(workingIntervals, MergeEpsilon);

            for (int k = 0; k < workingIntervals.Count; k++)
            {
                (double x0, double x1) = workingIntervals[k];
                if (x1 - x0 >= minSegmentLengthPx)
                {
                    result.Add(new PxSegment(
                        Y: edgeY,
                        X0: x0,
                        X1: x1,
                        Hwnd: candidate.Hwnd,
                        IsTaskbar: false,
                        IsVisibleEdge: true));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Subtracts the interval [<paramref name="cutX0"/>, <paramref name="cutX1"/>] from a list of intervals.
    /// </summary>
    public static IReadOnlyList<(double X0, double X1)> SubtractInterval(
        IReadOnlyList<(double X0, double X1)> intervals,
        double cutX0,
        double cutX1)
    {
        var list = new List<(double X0, double X1)>(intervals);
        SubtractIntervalInPlace(list, cutX0, cutX1);
        return list;
    }

    /// <summary>
    /// Merges adjacent or overlapping segments belonging to the same HWND and Y coordinate.
    /// </summary>
    public static IReadOnlyList<PxSegment> MergeAdjacentSegments(
        IReadOnlyList<PxSegment> segments,
        double epsilon = MergeEpsilon)
    {
        if (segments.Count <= 1)
        {
            return segments;
        }

        var sorted = new List<PxSegment>(segments);
        sorted.Sort((a, b) =>
        {
            int cmp = a.Hwnd.CompareTo(b.Hwnd);
            if (cmp != 0) return cmp;
            cmp = a.IsTaskbar.CompareTo(b.IsTaskbar);
            if (cmp != 0) return cmp;
            cmp = a.Y.CompareTo(b.Y);
            if (cmp != 0) return cmp;
            return a.X0.CompareTo(b.X0);
        });

        var merged = new List<PxSegment>(sorted.Count);
        PxSegment current = sorted[0];

        for (int i = 1; i < sorted.Count; i++)
        {
            PxSegment next = sorted[i];
            if (next.Hwnd == current.Hwnd &&
                next.IsTaskbar == current.IsTaskbar &&
                next.IsVisibleEdge == current.IsVisibleEdge &&
                Math.Abs(next.Y - current.Y) <= epsilon &&
                next.X0 <= current.X1 + epsilon)
            {
                current = current with { X1 = Math.Max(current.X1, next.X1) };
            }
            else
            {
                merged.Add(current);
                current = next;
            }
        }

        merged.Add(current);
        return merged;
    }

    private static void ClipToMonitors(
        double x0,
        double x1,
        double y,
        IReadOnlyList<MonitorInfo> monitors,
        List<(double X0, double X1)> output)
    {
        for (int m = 0; m < monitors.Count; m++)
        {
            PxRect bounds = monitors[m].WorkAreaPx.IsEmpty ? monitors[m].BoundsPx : monitors[m].WorkAreaPx;
            if (y < bounds.Top || y > bounds.Bottom)
            {
                continue;
            }

            double clamped0 = Math.Max(x0, bounds.Left);
            double clamped1 = Math.Min(x1, bounds.Right);
            if (clamped1 > clamped0)
            {
                output.Add((clamped0, clamped1));
            }
        }

        if (output.Count > 1)
        {
            MergeIntervalsInPlace(output, MergeEpsilon);
        }
    }

    private static void SubtractIntervalInPlace(
        List<(double X0, double X1)> intervals,
        double cutX0,
        double cutX1)
    {
        if (cutX1 <= cutX0 || intervals.Count == 0)
        {
            return;
        }

        for (int i = intervals.Count - 1; i >= 0; i--)
        {
            (double a, double b) = intervals[i];
            if (cutX1 <= a || cutX0 >= b)
            {
                continue;
            }

            intervals.RemoveAt(i);

            if (cutX0 > a)
            {
                intervals.Insert(i, (a, cutX0));
                if (cutX1 < b)
                {
                    intervals.Insert(i + 1, (cutX1, b));
                }
            }
            else if (cutX1 < b)
            {
                intervals.Insert(i, (cutX1, b));
            }
        }
    }

    private static void MergeIntervalsInPlace(List<(double X0, double X1)> intervals, double epsilon)
    {
        if (intervals.Count <= 1)
        {
            return;
        }

        intervals.Sort((a, b) => a.X0.CompareTo(b.X0));
        int write = 0;
        for (int read = 1; read < intervals.Count; read++)
        {
            (double cur0, double cur1) = intervals[write];
            (double next0, double next1) = intervals[read];
            if (next0 <= cur1 + epsilon)
            {
                intervals[write] = (cur0, Math.Max(cur1, next1));
            }
            else
            {
                write++;
                intervals[write] = (next0, next1);
            }
        }

        if (write + 1 < intervals.Count)
        {
            intervals.RemoveRange(write + 1, intervals.Count - (write + 1));
        }
    }
}
