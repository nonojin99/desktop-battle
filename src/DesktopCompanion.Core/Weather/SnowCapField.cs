using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Physics;

namespace DesktopCompanion.Core.Weather;

/// <summary>
/// A snow clump shed from a moving, shaking, shrinking, occluded, or closing window ledge.
/// </summary>
public readonly record struct ShedSnowClump(
    double XPx,
    double YPx,
    double VxPxPerSec,
    double VyPxPerSec,
    double RadiusPx,
    double Mass);

/// <summary>
/// Immutable heightfield span along a visible horizontal surface segment, ready for
/// fast <c>WriteableBitmap</c> rendering in WPF.
/// </summary>
public sealed record SnowCapSpan(
    nint Hwnd,
    double SegmentX0,
    double SegmentX1,
    double TopY,
    double BinWidthPx,
    float[] HeightsPx);

/// <summary>
/// Per-window (and taskbar floor) discretized snow accumulation heightfield in canonical ScreenPx.
/// Tracks window deltas via <see cref="PlatformMap.TryGetWindowDelta"/>, sheds falling
/// <see cref="ShedSnowClump"/>s on rapid movement, shaking, shrinking, occlusion, or window closure,
/// and gently melts snow when weather is not <see cref="WeatherKind.Snow"/> or above 2°C.
/// </summary>
public sealed class SnowCapField
{
    public const double BinWidthDip = 4.0;
    public const double MaxThicknessDip = 18.0;
    public const double RapidMoveThresholdDip = 18.0;
    public const double RapidSpeedThresholdDipPerSec = 450.0;
    public const double MeltTemperatureThresholdC = 2.0;
    public const double BaseMeltRateDipPerSec = 0.35;
    public const double ShakeWindowSec = 0.70;
    public const int ShakeReversalThreshold = 3;
    public const int MaxClumpsPerWindowPerStep = 24;

    private readonly Dictionary<nint, CapEntry> _caps = new();
    private readonly List<ShedSnowClump> _shedClumps = new(64);
    private readonly List<nint> _pruneList = new(16);
    private PlatformMap? _previousMap;
    private uint _rngState = 0x9E3779B9u;

    public int ActiveCapCount => _caps.Count;

    public int ActiveWindowCount
    {
        get
        {
            int count = 0;
            foreach (CapEntry entry in _caps.Values)
            {
                if (!entry.IsFloor && entry.TotalHeightPx > 0.001)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public double TotalSnowVolumePx
    {
        get
        {
            double sum = 0.0;
            foreach (CapEntry entry in _caps.Values)
            {
                sum += entry.TotalHeightPx * entry.BinWidthPx;
            }

            return sum;
        }
    }

    public IReadOnlyList<ShedSnowClump> LastShedClumps => _shedClumps;

    /// <summary>
    /// Deposits snow at <paramref name="xPx"/> along <paramref name="segment"/> with neighbor smoothing,
    /// slope relaxation, and thickness clamping to <c>18.0 * dpiScale</c>.
    /// </summary>
    public bool Deposit(
        nint hwnd,
        double xPx,
        double amountPx,
        PxSegment segment,
        double dpiScale = 1.0)
    {
        if (!double.IsFinite(xPx) || !double.IsFinite(amountPx) || amountPx <= 0.0 || segment.Length <= 0.0)
        {
            return false;
        }

        double safeDpi = double.IsFinite(dpiScale) ? Math.Clamp(dpiScale, 0.5, 4.0) : 1.0;
        double binWidthPx = BinWidthDip * safeDpi;
        double maxHeightPx = MaxThicknessDip * safeDpi;

        if (xPx < segment.X0 - binWidthPx || xPx > segment.X1 + binWidthPx)
        {
            return false;
        }

        bool isFloor = hwnd == 0 || segment.IsTaskbar;
        nint key = isFloor ? ComputeFloorKey(segment) : hwnd;

        if (!_caps.TryGetValue(key, out CapEntry? cap))
        {
            cap = CreateCap(hwnd, isFloor, segment.X0, segment.X1, segment.Y, safeDpi, segment);
            _caps[key] = cap;
        }
        else
        {
            // Expand anchor bounds if the incoming segment spans wider than previously seen (e.g. before first Update).
            if (segment.X0 < cap.AnchorLeftPx - 0.5 || segment.X1 > cap.AnchorRightPx + 0.5)
            {
                double newLeft = Math.Min(cap.AnchorLeftPx, segment.X0);
                double newRight = Math.Max(cap.AnchorRightPx, segment.X1);
                cap.ReanchorPreserve(newLeft, newRight, segment.Y);
            }

            cap.EnsureVisibleSegment(segment);
        }

        double clampedX = Math.Clamp(xPx, segment.X0, segment.X1);
        int centerBin = cap.GetBinIndex(clampedX);
        if (centerBin < 0 || centerBin >= cap.BinCount)
        {
            return false;
        }

        // Neighbor-smoothed deposition kernel: 0.2 / 0.6 / 0.2 (redistributed at edges).
        float centerShare = (float)(amountPx * 0.60);
        float sideShare = (float)(amountPx * 0.20);

        bool hasLeft = centerBin > 0;
        bool hasRight = centerBin + 1 < cap.BinCount;

        if (!hasLeft)
        {
            centerShare += sideShare;
        }

        if (!hasRight)
        {
            centerShare += sideShare;
        }

        cap.Bins[centerBin] = MathF.Min((float)maxHeightPx, cap.Bins[centerBin] + centerShare);
        if (hasLeft)
        {
            cap.Bins[centerBin - 1] = MathF.Min((float)maxHeightPx, cap.Bins[centerBin - 1] + sideShare);
        }

        if (hasRight)
        {
            cap.Bins[centerBin + 1] = MathF.Min((float)maxHeightPx, cap.Bins[centerBin + 1] + sideShare);
        }

        // Local slope relaxation so peaks smoothly distribute into neighbors.
        float maxSlope = (float)(1.6 * safeDpi);
        RelaxNeighbor(cap.Bins, centerBin, centerBin - 1, maxSlope, (float)maxHeightPx);
        RelaxNeighbor(cap.Bins, centerBin, centerBin + 1, maxSlope, (float)maxHeightPx);

        cap.RecomputeTotal();
        return true;
    }

    /// <summary>
    /// Updates tracked window geometry, sheds snow on rapid movement/shake/shrink/occlusion/close,
    /// gently melts snow when weather is not <see cref="WeatherKind.Snow"/> or temperature &gt; 2°C,
    /// and prunes empty or closed windows.
    /// </summary>
    public IReadOnlyList<ShedSnowClump> Update(
        double dt,
        PlatformMap map,
        WeatherState weather,
        double currentTimeSec)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(weather);

        _shedClumps.Clear();
        _pruneList.Clear();

        double clampedDt = double.IsFinite(dt) ? Math.Clamp(dt, 0.0, 0.05) : 0.0;
        bool shouldMelt = weather.Kind != WeatherKind.Snow || weather.TemperatureC > MeltTemperatureThresholdC;
        double tempBoost = weather.TemperatureC > MeltTemperatureThresholdC
            ? 1.0 + ((weather.TemperatureC - MeltTemperatureThresholdC) * 0.08)
            : 1.0;

        foreach (KeyValuePair<nint, CapEntry> kv in _caps)
        {
            nint key = kv.Key;
            CapEntry cap = kv.Value;

            if (cap.IsFloor)
            {
                UpdateFloorCap(key, cap, map, clampedDt, shouldMelt, tempBoost);
                continue;
            }

            UpdateWindowCap(key, cap, map, clampedDt, currentTimeSec, shouldMelt, tempBoost);
        }

        for (int i = 0; i < _pruneList.Count; i++)
        {
            _caps.Remove(_pruneList[i]);
        }

        _previousMap = map;
        return _shedClumps;
    }

    /// <summary>
    /// Returns immutable renderable snow spans across all visible surfaces (windows and taskbar floors).
    /// </summary>
    public IReadOnlyList<SnowCapSpan> GetRenderSpans() => BuildSpans(includeFloors: true);

    /// <summary>
    /// Returns immutable renderable snow spans for desktop windows (<c>Hwnd != 0</c>).
    /// </summary>
    public IReadOnlyList<SnowCapSpan> GetWindowCaps() => BuildSpans(includeFloors: false);

    /// <summary>
    /// Queries accumulated snow stats for a specific window handle.
    /// </summary>
    public bool TryGetWindowSnow(nint hwnd, out double maxHeightPx, out double totalHeightSumPx)
    {
        if (hwnd != 0 && _caps.TryGetValue(hwnd, out CapEntry? cap) && cap.TotalHeightPx > 0.001)
        {
            float max = 0f;
            for (int i = 0; i < cap.BinCount; i++)
            {
                if (cap.Bins[i] > max)
                {
                    max = cap.Bins[i];
                }
            }

            maxHeightPx = max;
            totalHeightSumPx = cap.TotalHeightPx;
            return true;
        }

        maxHeightPx = 0.0;
        totalHeightSumPx = 0.0;
        return false;
    }

    public void Clear()
    {
        _caps.Clear();
        _shedClumps.Clear();
        _pruneList.Clear();
        _previousMap = null;
    }

    private void UpdateWindowCap(
        nint key,
        CapEntry cap,
        PlatformMap map,
        double dt,
        double currentTimeSec,
        bool shouldMelt,
        double tempBoost)
    {
        nint hwnd = cap.Hwnd;
        if (!map.WindowsByHwnd.TryGetValue(hwnd, out WindowSnapshot? currWin) ||
            currWin.IsMinimized ||
            currWin.IsCloaked ||
            currWin.IsFullscreen)
        {
            // Window closed, minimized, cloaked, or went fullscreen: shed all snow and prune.
            ShedAllFromCap(cap, inheritVx: 0.0, inheritVy: 30.0 * cap.DpiScale);
            _pruneList.Add(key);
            return;
        }

        PxPoint topCenter = new((currWin.BoundsPx.Left + currWin.BoundsPx.Right) * 0.5, currWin.BoundsPx.Top);
        double dpiScale = map.GetDpiScaleAt(topCenter);
        cap.DpiScale = dpiScale;

        PxPoint delta;
        double widthDelta;
        if (_previousMap is not null &&
            PlatformMap.TryGetWindowDelta(_previousMap, map, hwnd, out PxPoint mapDelta, out double mapWidthDelta, out _))
        {
            delta = mapDelta;
            widthDelta = mapWidthDelta;
        }
        else
        {
            delta = new PxPoint(
                currWin.BoundsPx.Left - cap.AnchorLeftPx,
                currWin.BoundsPx.Top - cap.TopYPx);
            widthDelta = currWin.BoundsPx.Width - (cap.AnchorRightPx - cap.AnchorLeftPx);
        }

        // Track horizontal shake reversals.
        bool isShaking = false;
        double minShakeStep = 4.0 * dpiScale;
        if (Math.Abs(delta.X) >= minShakeStep)
        {
            int sign = delta.X > 0.0 ? 1 : -1;
            if (currentTimeSec - cap.ShakeWindowStartSec > ShakeWindowSec)
            {
                cap.ShakeWindowStartSec = currentTimeSec;
                cap.ShakeReversals = 0;
                cap.LastMoveSignX = sign;
            }
            else if (cap.LastMoveSignX != 0 && sign != cap.LastMoveSignX)
            {
                cap.ShakeReversals++;
                cap.LastMoveSignX = sign;
                if (cap.ShakeReversals >= ShakeReversalThreshold)
                {
                    isShaking = true;
                }
            }
            else
            {
                cap.LastMoveSignX = sign;
            }
        }
        else if (currentTimeSec - cap.ShakeWindowStartSec > ShakeWindowSec)
        {
            cap.ShakeReversals = 0;
            cap.LastMoveSignX = 0;
        }

        double manhattan = Math.Abs(delta.X) + Math.Abs(delta.Y);
        double frameSpeed = dt > 1e-6 ? Math.Sqrt((delta.X * delta.X) + (delta.Y * delta.Y)) / dt : 0.0;
        double effectiveSpeed = Math.Max(frameSpeed, currWin.VelocityPxPerSec.Length);

        bool isRapidMove =
            manhattan > RapidMoveThresholdDip * dpiScale ||
            effectiveSpeed > RapidSpeedThresholdDipPerSec * dpiScale;

        // Handle width shrink/grow before translating.
        double oldLeft = cap.AnchorLeftPx;
        double oldTop = cap.TopYPx;
        double oldRight = cap.AnchorRightPx;
        double newLeft = currWin.BoundsPx.Left;
        double newRight = currWin.BoundsPx.Right;
        double newTop = currWin.BoundsPx.Top;

        if (widthDelta < -cap.BinWidthPx * 0.5)
        {
            // Shed bins that fall off the shrunk right edge (using old world position).
            int newBinCount = Math.Max(1, (int)Math.Ceiling(Math.Max(1.0, newRight - newLeft) / cap.BinWidthPx));
            if (newBinCount < cap.BinCount)
            {
                ShedBinRange(cap, newBinCount, cap.BinCount, oldLeft, oldTop, 1.0, inheritVx: 0.0, inheritVy: 40.0 * dpiScale);
                cap.TruncateBins(newBinCount);
            }
        }
        else if (newRight - newLeft > (oldRight - oldLeft) + cap.BinWidthPx * 0.5)
        {
            cap.GrowForWidth(newRight - newLeft);
        }

        // Translate cap with the window's new top-left position.
        cap.AnchorLeftPx = newLeft;
        cap.AnchorRightPx = newRight;
        cap.TopYPx = newTop;

        if (isShaking || isRapidMove)
        {
            double shedFraction = isShaking
                ? 1.0
                : Math.Clamp(0.35 + (effectiveSpeed / (1600.0 * dpiScale)), 0.35, 0.95);

            double vx = dt > 1e-6 ? delta.X / dt : currWin.VelocityPxPerSec.X;
            double vy = dt > 1e-6 ? delta.Y / dt : currWin.VelocityPxPerSec.Y;
            vx = Math.Clamp(vx * 0.35, -450.0 * dpiScale, 450.0 * dpiScale);
            vy = Math.Clamp(vy * 0.25, -200.0 * dpiScale, 250.0 * dpiScale);

            ShedBinRange(cap, 0, cap.BinCount, cap.AnchorLeftPx, cap.TopYPx, shedFraction, vx, vy);

            if (isShaking)
            {
                cap.ShakeReversals = 0;
                cap.ShakeWindowStartSec = currentTimeSec;
            }
        }

        // Refresh visible walkable segments for this window and shed any newly occluded bins.
        IReadOnlyList<PxSegment> visibleSegments = map.GetSegmentsForWindow(hwnd);
        cap.VisibleSegments.Clear();
        for (int i = 0; i < visibleSegments.Count; i++)
        {
            cap.VisibleSegments.Add(visibleSegments[i]);
        }

        ShedOccludedBins(cap, visibleSegments);

        // Gentle melt when not snowing or above 2°C.
        if (shouldMelt && dt > 0.0)
        {
            float meltPx = (float)(BaseMeltRateDipPerSec * dpiScale * tempBoost * dt);
            cap.Melt(meltPx);
        }

        cap.RecomputeTotal();
        if (cap.TotalHeightPx <= 0.001)
        {
            _pruneList.Add(key);
        }
    }

    private void UpdateFloorCap(
        nint key,
        CapEntry cap,
        PlatformMap map,
        double dt,
        bool shouldMelt,
        double tempBoost)
    {
        // Match against current monitor floor segments.
        bool found = false;
        cap.VisibleSegments.Clear();
        for (int i = 0; i < map.FloorSegments.Count; i++)
        {
            PxSegment floor = map.FloorSegments[i];
            if (Math.Abs(floor.Y - cap.TopYPx) <= 4.0 &&
                floor.X1 > cap.AnchorLeftPx &&
                floor.X0 < cap.AnchorRightPx)
            {
                cap.VisibleSegments.Add(floor);
                found = true;
            }
        }

        if (!found && map.FloorSegments.Count > 0)
        {
            // Keep existing segment if still valid; prune only when melted away.
            cap.VisibleSegments.Add(new PxSegment(cap.TopYPx, cap.AnchorLeftPx, cap.AnchorRightPx, 0, IsTaskbar: true));
        }

        if (shouldMelt && dt > 0.0)
        {
            float meltPx = (float)(BaseMeltRateDipPerSec * cap.DpiScale * tempBoost * dt);
            cap.Melt(meltPx);
        }

        cap.RecomputeTotal();
        if (cap.TotalHeightPx <= 0.001)
        {
            _pruneList.Add(key);
        }
    }

    private void ShedOccludedBins(CapEntry cap, IReadOnlyList<PxSegment> visibleSegments)
    {
        if (cap.TotalHeightPx <= 0.001)
        {
            return;
        }

        if (visibleSegments.Count == 0)
        {
            // Entire top edge is occluded (or pushed against monitor top).
            ShedBinRange(cap, 0, cap.BinCount, cap.AnchorLeftPx, cap.TopYPx, 1.0, inheritVx: 0.0, inheritVy: 35.0 * cap.DpiScale);
            return;
        }

        int clumpsEmitted = 0;
        double halfBin = cap.BinWidthPx * 0.5;
        for (int i = 0; i < cap.BinCount; i++)
        {
            float h = cap.Bins[i];
            if (h <= 0.05f)
            {
                continue;
            }

            double binCenterX = cap.AnchorLeftPx + (i * cap.BinWidthPx) + halfBin;
            bool visible = false;
            for (int s = 0; s < visibleSegments.Count; s++)
            {
                if (visibleSegments[s].ContainsX(binCenterX, margin: halfBin))
                {
                    visible = true;
                    break;
                }
            }

            if (!visible)
            {
                cap.Bins[i] = 0f;
                if (h >= 0.4f && clumpsEmitted < MaxClumpsPerWindowPerStep)
                {
                    EmitClump(binCenterX, cap.TopYPx + 1.0, h, cap.DpiScale, inheritVx: 0.0, inheritVy: 35.0 * cap.DpiScale);
                    clumpsEmitted++;
                }
            }
        }
    }

    private void ShedAllFromCap(CapEntry cap, double inheritVx, double inheritVy)
    {
        ShedBinRange(cap, 0, cap.BinCount, cap.AnchorLeftPx, cap.TopYPx, 1.0, inheritVx, inheritVy);
    }

    private void ShedBinRange(
        CapEntry cap,
        int startBin,
        int endBinExclusive,
        double anchorLeftPx,
        double topYPx,
        double fraction,
        double inheritVx,
        double inheritVy)
    {
        int start = Math.Clamp(startBin, 0, cap.BinCount);
        int end = Math.Clamp(endBinExclusive, start, cap.BinCount);
        if (start >= end || fraction <= 0.0)
        {
            return;
        }

        int nonEmptyCount = 0;
        for (int i = start; i < end; i++)
        {
            if (cap.Bins[i] > 0.1f)
            {
                nonEmptyCount++;
            }
        }

        if (nonEmptyCount == 0)
        {
            return;
        }

        int groupStride = Math.Max(1, (int)Math.Ceiling((double)nonEmptyCount / MaxClumpsPerWindowPerStep));
        int seenNonEmpty = 0;
        double groupMass = 0.0;
        double groupWeightedX = 0.0;
        double halfBin = cap.BinWidthPx * 0.5;

        for (int i = start; i < end; i++)
        {
            float h = cap.Bins[i];
            if (h <= 0.05f)
            {
                continue;
            }

            double shedH = h * fraction;
            cap.Bins[i] = (float)Math.Max(0.0, h - shedH);

            double x = anchorLeftPx + (i * cap.BinWidthPx) + halfBin;
            groupMass += shedH;
            groupWeightedX += x * shedH;
            seenNonEmpty++;

            if (seenNonEmpty % groupStride == 0)
            {
                double cx = groupMass > 1e-6 ? groupWeightedX / groupMass : x;
                EmitClump(cx, topYPx + 1.0, groupMass, cap.DpiScale, inheritVx, inheritVy);
                groupMass = 0.0;
                groupWeightedX = 0.0;
            }
        }

        if (groupMass > 0.15)
        {
            double cx = groupWeightedX / groupMass;
            EmitClump(cx, topYPx + 1.0, groupMass, cap.DpiScale, inheritVx, inheritVy);
        }
    }

    private void EmitClump(
        double xPx,
        double yPx,
        double mass,
        double dpiScale,
        double inheritVx,
        double inheritVy)
    {
        double jitterX = (NextFloatSigned() * 65.0) * dpiScale;
        double jitterY = (NextFloat01() * 35.0) * dpiScale;
        double radius = Math.Clamp((1.8 + Math.Sqrt(mass) * 0.75) * dpiScale, 1.5 * dpiScale, 7.5 * dpiScale);

        _shedClumps.Add(new ShedSnowClump(
            XPx: xPx,
            YPx: yPx,
            VxPxPerSec: inheritVx + jitterX,
            VyPxPerSec: Math.Max(10.0 * dpiScale, inheritVy + jitterY),
            RadiusPx: radius,
            Mass: mass));
    }

    private IReadOnlyList<SnowCapSpan> BuildSpans(bool includeFloors)
    {
        if (_caps.Count == 0)
        {
            return Array.Empty<SnowCapSpan>();
        }

        var spans = new List<SnowCapSpan>(_caps.Count);
        foreach (CapEntry cap in _caps.Values)
        {
            if (cap.TotalHeightPx <= 0.001)
            {
                continue;
            }

            if (!includeFloors && cap.IsFloor)
            {
                continue;
            }

            if (cap.VisibleSegments.Count == 0)
            {
                continue;
            }

            for (int s = 0; s < cap.VisibleSegments.Count; s++)
            {
                PxSegment seg = cap.VisibleSegments[s];
                double clipX0 = Math.Max(cap.AnchorLeftPx, seg.X0);
                double clipX1 = Math.Min(cap.AnchorRightPx, seg.X1);
                if (clipX1 <= clipX0)
                {
                    continue;
                }

                int firstBin = Math.Clamp((int)Math.Floor((clipX0 - cap.AnchorLeftPx) / cap.BinWidthPx), 0, cap.BinCount - 1);
                int lastBin = Math.Clamp((int)Math.Ceiling((clipX1 - cap.AnchorLeftPx) / cap.BinWidthPx) - 1, firstBin, cap.BinCount - 1);
                int count = (lastBin - firstBin) + 1;
                if (count <= 0)
                {
                    continue;
                }

                bool hasSnow = false;
                for (int i = 0; i < count; i++)
                {
                    if (cap.Bins[firstBin + i] > 0.01f)
                    {
                        hasSnow = true;
                        break;
                    }
                }

                if (!hasSnow)
                {
                    continue;
                }

                var heights = new float[count];
                Array.Copy(cap.Bins, firstBin, heights, 0, count);

                double spanX0 = cap.AnchorLeftPx + (firstBin * cap.BinWidthPx);
                double spanX1 = Math.Min(clipX1, spanX0 + (count * cap.BinWidthPx));
                spans.Add(new SnowCapSpan(
                    Hwnd: cap.IsFloor ? 0 : cap.Hwnd,
                    SegmentX0: spanX0,
                    SegmentX1: spanX1,
                    TopY: cap.TopYPx,
                    BinWidthPx: cap.BinWidthPx,
                    HeightsPx: heights));
            }
        }

        return spans;
    }

    private static CapEntry CreateCap(
        nint hwnd,
        bool isFloor,
        double leftPx,
        double rightPx,
        double topYPx,
        double dpiScale,
        PxSegment initialSegment)
    {
        double binWidthPx = BinWidthDip * dpiScale;
        int binCount = Math.Max(1, (int)Math.Ceiling(Math.Max(1.0, rightPx - leftPx) / binWidthPx));
        var cap = new CapEntry(hwnd, isFloor, leftPx, rightPx, topYPx, dpiScale, binWidthPx, binCount);
        cap.VisibleSegments.Add(initialSegment);
        return cap;
    }

    private static void RelaxNeighbor(float[] bins, int idx, int neighborIdx, float maxSlope, float maxHeight)
    {
        if (neighborIdx < 0 || neighborIdx >= bins.Length)
        {
            return;
        }

        float diff = bins[idx] - bins[neighborIdx];
        if (diff > maxSlope)
        {
            float transfer = (diff - maxSlope) * 0.5f;
            bins[idx] -= transfer;
            bins[neighborIdx] = MathF.Min(maxHeight, bins[neighborIdx] + transfer);
        }
    }

    private static nint ComputeFloorKey(PxSegment segment)
    {
        // Deterministic negative key distinguishing floor segments across monitors (including negative coordinates).
        unchecked
        {
            long hash = 17;
            hash = (hash * 31) + (long)Math.Round(segment.X0);
            hash = (hash * 31) + (long)Math.Round(segment.X1);
            hash = (hash * 31) + (long)Math.Round(segment.Y);
            long neg = -(Math.Abs(hash == long.MinValue ? 1L : hash) + 1L);
            return (nint)neg;
        }
    }

    private double NextFloat01()
    {
        uint x = _rngState;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        _rngState = x == 0 ? 0x6D2B79F5u : x;
        return (_rngState & 0x00FFFFFFu) / (double)0x01000000u;
    }

    private double NextFloatSigned() => (NextFloat01() * 2.0) - 1.0;

    private sealed class CapEntry
    {
        public nint Hwnd { get; }
        public bool IsFloor { get; }
        public double AnchorLeftPx { get; set; }
        public double AnchorRightPx { get; set; }
        public double TopYPx { get; set; }
        public double DpiScale { get; set; }
        public double BinWidthPx { get; }
        public float[] Bins { get; private set; }
        public int BinCount { get; private set; }
        public double TotalHeightPx { get; private set; }
        public List<PxSegment> VisibleSegments { get; } = new(2);

        public int LastMoveSignX { get; set; }
        public int ShakeReversals { get; set; }
        public double ShakeWindowStartSec { get; set; } = -10.0;

        public CapEntry(
            nint hwnd,
            bool isFloor,
            double anchorLeftPx,
            double anchorRightPx,
            double topYPx,
            double dpiScale,
            double binWidthPx,
            int binCount)
        {
            Hwnd = hwnd;
            IsFloor = isFloor;
            AnchorLeftPx = anchorLeftPx;
            AnchorRightPx = anchorRightPx;
            TopYPx = topYPx;
            DpiScale = dpiScale;
            BinWidthPx = binWidthPx;
            BinCount = binCount;
            Bins = new float[binCount];
        }

        public int GetBinIndex(double xPx)
        {
            int idx = (int)Math.Floor((xPx - AnchorLeftPx) / BinWidthPx);
            return Math.Clamp(idx, 0, BinCount - 1);
        }

        public void EnsureVisibleSegment(PxSegment seg)
        {
            for (int i = 0; i < VisibleSegments.Count; i++)
            {
                PxSegment existing = VisibleSegments[i];
                if (Math.Abs(existing.X0 - seg.X0) < 0.5 &&
                    Math.Abs(existing.X1 - seg.X1) < 0.5 &&
                    Math.Abs(existing.Y - seg.Y) < 0.5)
                {
                    return;
                }
            }

            VisibleSegments.Add(seg);
        }

        public void ReanchorPreserve(double newLeft, double newRight, double newTopY)
        {
            int newCount = Math.Max(1, (int)Math.Ceiling(Math.Max(1.0, newRight - newLeft) / BinWidthPx));
            var nextBins = new float[newCount];
            int shift = (int)Math.Round((AnchorLeftPx - newLeft) / BinWidthPx);
            for (int i = 0; i < BinCount; i++)
            {
                int dst = i + shift;
                if (dst >= 0 && dst < newCount)
                {
                    nextBins[dst] = Bins[i];
                }
            }

            Bins = nextBins;
            BinCount = newCount;
            AnchorLeftPx = newLeft;
            AnchorRightPx = newRight;
            TopYPx = newTopY;
        }

        public void GrowForWidth(double newWidthPx)
        {
            int needed = Math.Max(1, (int)Math.Ceiling(Math.Max(1.0, newWidthPx) / BinWidthPx));
            if (needed <= BinCount)
            {
                return;
            }

            if (needed > Bins.Length)
            {
                var expanded = new float[Math.Max(needed, Bins.Length * 2)];
                Array.Copy(Bins, expanded, BinCount);
                Bins = expanded;
            }

            BinCount = needed;
        }

        public void TruncateBins(int newBinCount)
        {
            int clamped = Math.Clamp(newBinCount, 1, BinCount);
            for (int i = clamped; i < BinCount; i++)
            {
                Bins[i] = 0f;
            }

            BinCount = clamped;
        }

        public void Melt(float meltPx)
        {
            if (meltPx <= 0f)
            {
                return;
            }

            for (int i = 0; i < BinCount; i++)
            {
                if (Bins[i] > 0f)
                {
                    Bins[i] = MathF.Max(0f, Bins[i] - meltPx);
                }
            }
        }

        public void RecomputeTotal()
        {
            double sum = 0.0;
            for (int i = 0; i < BinCount; i++)
            {
                sum += Bins[i];
            }

            TotalHeightPx = sum;
        }
    }
}
