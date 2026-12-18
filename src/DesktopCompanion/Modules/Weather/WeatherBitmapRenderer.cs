using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media.Imaging;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Weather;

namespace DesktopCompanion.Modules.Weather;

/// <summary>
/// High-performance unsafe half-resolution Bgra32 WriteableBitmap renderer for per-monitor
/// Stage 2 weather visuals: angled rain streaks, arc splash droplets, soft snowflakes,
/// falling snow clumps, smooth rounded window snow caps, and WCAG-safe lightning flash tint.
/// Handles negative secondary-monitor ScreenPx coordinates accurately with zero per-frame allocations.
/// </summary>
internal sealed class WeatherBitmapRenderer
{
    private const double MinVisibleAlpha = 0.004;

    /// <summary>
    /// Returns true if the simulation or snow-cap spans contain any visible elements overlapping <paramref name="monitor"/>.
    /// </summary>
    public static bool HasVisibleContent(
        WeatherParticleSimulation simulation,
        IReadOnlyList<SnowCapSpan>? snowCaps,
        MonitorInfo monitor)
    {
        if (simulation.ActiveRainCount > 0 ||
            simulation.ActiveSnowCount > 0 ||
            simulation.ActiveSplashCount > 0 ||
            simulation.ActiveSnowClumpCount > 0 ||
            simulation.LightningFlashAlpha > MinVisibleAlpha)
        {
            return true;
        }

        if (snowCaps is not null && snowCaps.Count > 0)
        {
            PxRect bounds = monitor.BoundsPx;
            double padY = 80.0 * Math.Max(0.5, monitor.Scale);
            for (int i = 0; i < snowCaps.Count; i++)
            {
                SnowCapSpan span = snowCaps[i];
                if (span.HeightsPx.Length == 0)
                {
                    continue;
                }

                if (span.SegmentX1 >= bounds.Left &&
                    span.SegmentX0 <= bounds.Right &&
                    span.TopY >= bounds.Top - padY &&
                    span.TopY <= bounds.Bottom + padY)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Renders all weather particles, snow caps, and lightning tint directly into <paramref name="bitmap"/>.
    /// Returns <see langword="false"/> if nothing was rendered (caller can hide the weather image/window).
    /// </summary>
    public unsafe bool Render(
        WriteableBitmap bitmap,
        MonitorInfo monitor,
        WeatherParticleSimulation simulation,
        IReadOnlyList<SnowCapSpan>? snowCaps)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(simulation);

        int width = bitmap.PixelWidth;
        int height = bitmap.PixelHeight;
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        if (!HasVisibleContent(simulation, snowCaps, monitor))
        {
            return false;
        }

        double monLeft = monitor.BoundsPx.Left;
        double monTop = monitor.BoundsPx.Top;
        double monWidth = Math.Max(1.0, monitor.BoundsPx.Width);
        double monHeight = Math.Max(1.0, monitor.BoundsPx.Height);
        double scaleX = width / monWidth;
        double scaleY = height / monHeight;

        bitmap.Lock();
        try
        {
            byte* buffer = (byte*)bitmap.BackBuffer;
            int stride = bitmap.BackBufferStride;
            if (buffer == null || stride <= 0)
            {
                return false;
            }

            // 1. Fast zero clear of the entire half-resolution backbuffer.
            uint byteCount = checked((uint)(stride * height));
            Unsafe.InitBlockUnaligned(buffer, 0, byteCount);

            // 2. Subtle WCAG-safe lightning flash tint (strictly capped <= 0.30 alpha).
            double flashAlpha = Math.Clamp(simulation.LightningFlashAlpha, 0.0, WeatherParticleSimulation.MaxLightningFlashAlpha);
            if (flashAlpha > MinVisibleAlpha)
            {
                DrawLightningTint(buffer, stride, width, height, flashAlpha);
            }

            // 3. Smooth rounded snow caps along visible open window tops and taskbar floors.
            if (snowCaps is not null && snowCaps.Count > 0)
            {
                DrawSnowCaps(buffer, stride, width, height, snowCaps, monLeft, monTop, monitor.BoundsPx, scaleX, scaleY);
            }

            // 4. Angled rain streaks.
            if (simulation.ActiveRainCount > 0)
            {
                DrawRainDrops(buffer, stride, width, height, simulation.RainDrops, monLeft, monTop, scaleX, scaleY);
            }

            // 5. Arc splash droplets.
            if (simulation.ActiveSplashCount > 0)
            {
                DrawSplashes(buffer, stride, width, height, simulation.SplashParticles, monLeft, monTop, scaleX, scaleY);
            }

            // 6. Soft snowflakes.
            if (simulation.ActiveSnowCount > 0)
            {
                DrawSnowFlakes(buffer, stride, width, height, simulation.SnowFlakes, monLeft, monTop, scaleX, scaleY);
            }

            // 7. Falling shed snow clumps.
            if (simulation.ActiveSnowClumpCount > 0)
            {
                DrawSnowClumps(buffer, stride, width, height, simulation.SnowClumps, monLeft, monTop, scaleX, scaleY);
            }

            bitmap.AddDirtyRect(new Int32Rect(0, 0, width, height));
        }
        finally
        {
            bitmap.Unlock();
        }

        return true;
    }

    private static unsafe void DrawLightningTint(
        byte* buffer,
        int stride,
        int width,
        int height,
        double flashAlpha)
    {
        // Cool pale blue-white atmospheric sky flash stronger near top, fading softly downward.
        const byte tintB = 255;
        const byte tintG = 238;
        const byte tintR = 220;
        double invHeight = 1.0 / Math.Max(1, height - 1);

        for (int y = 0; y < height; y++)
        {
            double verticalFactor = 1.0 - (0.65 * (y * invHeight));
            int a = (int)Math.Round(flashAlpha * verticalFactor * 255.0);
            if (a <= 0)
            {
                continue;
            }

            byte alphaByte = (byte)Math.Clamp(a, 0, 77); // 77/255 ~= 0.302 hard safety cap
            uint pixel = ((uint)alphaByte << 24) | ((uint)tintR << 16) | ((uint)tintG << 8) | tintB;
            uint* row = (uint*)(buffer + (y * stride));
            for (int x = 0; x < width; x++)
            {
                row[x] = pixel;
            }
        }
    }

    private static unsafe void DrawSnowCaps(
        byte* buffer,
        int stride,
        int width,
        int height,
        IReadOnlyList<SnowCapSpan> spans,
        double monLeft,
        double monTop,
        PxRect monitorBounds,
        double scaleX,
        double scaleY)
    {
        double invScaleX = 1.0 / Math.Max(1e-6, scaleX);

        for (int s = 0; s < spans.Count; s++)
        {
            SnowCapSpan span = spans[s];
            float[] heights = span.HeightsPx;
            int binCount = heights.Length;
            if (binCount == 0 || span.BinWidthPx <= 0.0)
            {
                continue;
            }

            if (span.SegmentX1 < monitorBounds.Left || span.SegmentX0 > monitorBounds.Right)
            {
                continue;
            }

            double localTopY = (span.TopY - monTop) * scaleY;
            if (localTopY < -24.0 || localTopY > height + 40.0)
            {
                continue;
            }

            double localX0 = (span.SegmentX0 - monLeft) * scaleX;
            double localX1 = (span.SegmentX1 - monLeft) * scaleX;
            int startX = Math.Clamp((int)Math.Floor(localX0), 0, width - 1);
            int endX = Math.Clamp((int)Math.Ceiling(localX1), 0, width - 1);
            if (endX <= startX)
            {
                continue;
            }

            int baseY = (int)Math.Round(localTopY);
            double spanLenLocal = Math.Max(1.0, localX1 - localX0);
            double edgeTaperPx = Math.Min(6.0, spanLenLocal * 0.25);

            for (int x = startX; x <= endX; x++)
            {
                double worldX = monLeft + ((x + 0.5) * invScaleX);
                double binPos = ((worldX - span.SegmentX0) / span.BinWidthPx) - 0.5;

                // Linearly interpolate bin heights for smooth curved snow crests.
                float sampledHeightPx;
                if (binCount == 1)
                {
                    sampledHeightPx = heights[0];
                }
                else
                {
                    double clampedPos = Math.Clamp(binPos, 0.0, binCount - 1);
                    int i0 = (int)Math.Floor(clampedPos);
                    int i1 = Math.Min(binCount - 1, i0 + 1);
                    float frac = (float)(clampedPos - i0);
                    sampledHeightPx = heights[i0] + ((heights[i1] - heights[i0]) * frac);
                }

                if (sampledHeightPx <= 0.05f)
                {
                    continue;
                }

                // Rounded smooth taper near segment endpoints.
                double distFromLeft = x - localX0;
                double distFromRight = localX1 - x;
                double edgeDist = Math.Min(distFromLeft, distFromRight);
                double edgeFactor = edgeTaperPx > 0.5 && edgeDist < edgeTaperPx
                    ? Math.Sqrt(Math.Clamp(edgeDist / edgeTaperPx, 0.0, 1.0))
                    : 1.0;

                double capHeightLocal = sampledHeightPx * scaleY * edgeFactor;
                if (capHeightLocal < 0.25)
                {
                    continue;
                }

                double topFloat = localTopY - capHeightLocal;
                int yTop = (int)Math.Floor(topFloat);
                int yBottom = Math.Min(height - 1, baseY);
                if (yBottom < 0 || yTop >= height)
                {
                    continue;
                }

                // Soft anti-aliased top pixel.
                if (yTop >= 0 && yTop < height)
                {
                    double topCoverage = 1.0 - (topFloat - yTop);
                    byte crestAlpha = (byte)Math.Clamp((int)Math.Round(topCoverage * 242.0), 0, 245);
                    if (crestAlpha > 2)
                    {
                        BlendPixel(buffer, stride, x, yTop, 255, 252, 248, crestAlpha);
                    }
                }

                int fillStart = Math.Max(0, yTop + 1);
                for (int y = fillStart; y <= yBottom; y++)
                {
                    int distFromBottom = yBottom - y;
                    if (distFromBottom == 0)
                    {
                        // Subtle icy shadow rim where snow meets the window border.
                        BlendPixel(buffer, stride, x, y, 246, 226, 206, 232);
                    }
                    else if (y <= yTop + 2)
                    {
                        // Bright sunlit snow crest.
                        BlendPixel(buffer, stride, x, y, 255, 253, 250, 244);
                    }
                    else
                    {
                        // Soft snowy body.
                        BlendPixel(buffer, stride, x, y, 255, 247, 239, 238);
                    }
                }
            }
        }
    }

    private static unsafe void DrawRainDrops(
        byte* buffer,
        int stride,
        int width,
        int height,
        ReadOnlySpan<RainDrop> drops,
        double monLeft,
        double monTop,
        double scaleX,
        double scaleY)
    {
        for (int i = 0; i < drops.Length; i++)
        {
            ref readonly RainDrop drop = ref drops[i];
            if (!drop.Active || drop.Alpha <= MinVisibleAlpha)
            {
                continue;
            }

            double speedSq = (drop.Vx * drop.Vx) + (drop.Vy * drop.Vy);
            double dirX = 0.0;
            double dirY = 1.0;
            if (speedSq > 1e-6)
            {
                double invSpeed = 1.0 / Math.Sqrt(speedSq);
                dirX = drop.Vx * invSpeed;
                dirY = drop.Vy * invSpeed;
            }

            double headX = (drop.X - monLeft) * scaleX;
            double headY = (drop.Y - monTop) * scaleY;
            double tailX = (drop.X - (dirX * drop.LengthPx) - monLeft) * scaleX;
            double tailY = (drop.Y - (dirY * drop.LengthPx) - monTop) * scaleY;

            // Coarse bounds reject before rasterizing streak.
            if ((headX < -2.0 && tailX < -2.0) || (headX > width + 2.0 && tailX > width + 2.0) ||
                (headY < -2.0 && tailY < -2.0) || (headY > height + 2.0 && tailY > height + 2.0))
            {
                continue;
            }

            DrawTaperedStreak(buffer, stride, width, height, tailX, tailY, headX, headY, drop.Alpha);
        }
    }

    private static unsafe void DrawTaperedStreak(
        byte* buffer,
        int stride,
        int width,
        int height,
        double x0,
        double y0,
        double x1,
        double y1,
        float baseAlpha)
    {
        double dx = x1 - x0;
        double dy = y1 - y0;
        int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy))));
        double stepX = dx / steps;
        double stepY = dy / steps;
        double invSteps = 1.0 / steps;
        double maxAlpha = Math.Clamp(baseAlpha, 0.0f, 1.0f) * 230.0;

        for (int s = 0; s <= steps; s++)
        {
            double t = s * invSteps; // 0 = translucent tail, 1 = bright drop head
            double px = x0 + (stepX * s);
            double py = y0 + (stepY * s);

            int ix = (int)Math.Floor(px);
            int iy = (int)Math.Floor(py);
            if (ix < 0 || ix >= width || iy < 0 || iy >= height)
            {
                continue;
            }

            double taper = 0.25 + (0.75 * t);
            byte r = (byte)(172 + (46 * t));
            byte g = (byte)(206 + (34 * t));
            byte b = 255;

            double fracX = px - ix;
            int aPrimary = (int)Math.Round(maxAlpha * taper * (1.0 - (fracX * 0.45)));
            if (aPrimary > 2)
            {
                BlendPixel(buffer, stride, ix, iy, b, g, r, (byte)Math.Min(255, aPrimary));
            }

            int ixNext = ix + 1;
            if (ixNext < width && fracX > 0.15)
            {
                int aSide = (int)Math.Round(maxAlpha * taper * fracX * 0.55);
                if (aSide > 2)
                {
                    BlendPixel(buffer, stride, ixNext, iy, b, g, r, (byte)Math.Min(255, aSide));
                }
            }
        }
    }

    private static unsafe void DrawSplashes(
        byte* buffer,
        int stride,
        int width,
        int height,
        ReadOnlySpan<SplashParticle> splashes,
        double monLeft,
        double monTop,
        double scaleX,
        double scaleY)
    {
        for (int i = 0; i < splashes.Length; i++)
        {
            ref readonly SplashParticle p = ref splashes[i];
            if (!p.Active || p.Alpha <= MinVisibleAlpha)
            {
                continue;
            }

            double cx = (p.X - monLeft) * scaleX;
            double cy = (p.Y - monTop) * scaleY;
            double radius = Math.Clamp(p.RadiusPx * scaleX, 0.9, 4.0);
            DrawSoftCircle(buffer, stride, width, height, cx, cy, radius, b: 255, g: 238, r: 214, alpha: p.Alpha);
        }
    }

    private static unsafe void DrawSnowFlakes(
        byte* buffer,
        int stride,
        int width,
        int height,
        ReadOnlySpan<SnowFlake> flakes,
        double monLeft,
        double monTop,
        double scaleX,
        double scaleY)
    {
        for (int i = 0; i < flakes.Length; i++)
        {
            ref readonly SnowFlake f = ref flakes[i];
            if (!f.Active || f.Alpha <= MinVisibleAlpha)
            {
                continue;
            }

            double cx = (f.X - monLeft) * scaleX;
            double cy = (f.Y - monTop) * scaleY;
            double radius = Math.Clamp(f.RadiusPx * scaleX, 1.0, 5.5);
            DrawSoftCircle(buffer, stride, width, height, cx, cy, radius, b: 255, g: 252, r: 248, alpha: f.Alpha);
        }
    }

    private static unsafe void DrawSnowClumps(
        byte* buffer,
        int stride,
        int width,
        int height,
        ReadOnlySpan<SnowClump> clumps,
        double monLeft,
        double monTop,
        double scaleX,
        double scaleY)
    {
        for (int i = 0; i < clumps.Length; i++)
        {
            ref readonly SnowClump c = ref clumps[i];
            if (!c.Active || c.Alpha <= MinVisibleAlpha)
            {
                continue;
            }

            double cx = (c.X - monLeft) * scaleX;
            double cy = (c.Y - monTop) * scaleY;
            double radius = Math.Clamp(c.RadiusPx * scaleX, 1.3, 7.0);
            DrawShadedSnowClump(buffer, stride, width, height, cx, cy, radius, c.Alpha);
        }
    }

    private static unsafe void DrawSoftCircle(
        byte* buffer,
        int stride,
        int width,
        int height,
        double cx,
        double cy,
        double radius,
        byte b,
        byte g,
        byte r,
        float alpha)
    {
        double outerR = radius + 0.65;
        int minX = Math.Max(0, (int)Math.Floor(cx - outerR));
        int maxX = Math.Min(width - 1, (int)Math.Ceiling(cx + outerR));
        int minY = Math.Max(0, (int)Math.Floor(cy - outerR));
        int maxY = Math.Min(height - 1, (int)Math.Ceiling(cy + outerR));

        if (minX > maxX || minY > maxY)
        {
            return;
        }

        double maxA = Math.Clamp(alpha, 0.0f, 1.0f) * 255.0;
        double outerRSq = outerR * outerR;
        double invOuterR = 1.0 / outerR;

        for (int y = minY; y <= maxY; y++)
        {
            double dy = (y + 0.5) - cy;
            double dySq = dy * dy;
            for (int x = minX; x <= maxX; x++)
            {
                double dx = (x + 0.5) - cx;
                double distSq = (dx * dx) + dySq;
                if (distSq >= outerRSq)
                {
                    continue;
                }

                double norm = Math.Sqrt(distSq) * invOuterR;
                // Smooth radial falloff: bright dense core, feathered edge.
                double falloff = 1.0 - (norm * norm);
                int a = (int)Math.Round(maxA * falloff);
                if (a > 2)
                {
                    BlendPixel(buffer, stride, x, y, b, g, r, (byte)Math.Min(255, a));
                }
            }
        }
    }

    private static unsafe void DrawShadedSnowClump(
        byte* buffer,
        int stride,
        int width,
        int height,
        double cx,
        double cy,
        double radius,
        float alpha)
    {
        double outerR = radius + 0.6;
        int minX = Math.Max(0, (int)Math.Floor(cx - outerR));
        int maxX = Math.Min(width - 1, (int)Math.Ceiling(cx + outerR));
        int minY = Math.Max(0, (int)Math.Floor(cy - outerR));
        int maxY = Math.Min(height - 1, (int)Math.Ceiling(cy + outerR));

        if (minX > maxX || minY > maxY)
        {
            return;
        }

        double maxA = Math.Clamp(alpha, 0.0f, 1.0f) * 250.0;
        double outerRSq = outerR * outerR;
        double invOuterR = 1.0 / outerR;

        for (int y = minY; y <= maxY; y++)
        {
            double dy = (y + 0.5) - cy;
            double dySq = dy * dy;
            double shade = Math.Clamp((dy * invOuterR * 0.5) + 0.5, 0.0, 1.0); // 0 = bright top, 1 = cool bottom
            byte r = (byte)(250 - (40 * shade));
            byte g = (byte)(253 - (24 * shade));
            byte b = (byte)(255 - (8 * shade));

            for (int x = minX; x <= maxX; x++)
            {
                double dx = (x + 0.5) - cx;
                double distSq = (dx * dx) + dySq;
                if (distSq >= outerRSq)
                {
                    continue;
                }

                double dist = Math.Sqrt(distSq);
                double edgeCov = dist <= radius ? 1.0 : Math.Clamp(1.0 - ((dist - radius) / 0.6), 0.0, 1.0);
                int a = (int)Math.Round(maxA * edgeCov);
                if (a > 2)
                {
                    BlendPixel(buffer, stride, x, y, b, g, r, (byte)Math.Min(255, a));
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static unsafe void BlendPixel(
        byte* buffer,
        int stride,
        int x,
        int y,
        byte srcB,
        byte srcG,
        byte srcR,
        byte srcA)
    {
        byte* px = buffer + (y * stride) + (x * 4);
        byte dstA = px[3];
        if (dstA == 0)
        {
            px[0] = srcB;
            px[1] = srcG;
            px[2] = srcR;
            px[3] = srcA;
            return;
        }

        if (srcA == 255)
        {
            px[0] = srcB;
            px[1] = srcG;
            px[2] = srcR;
            px[3] = 255;
            return;
        }

        int invSrcA = 255 - srcA;
        int outA = srcA + (((dstA * invSrcA) + 127) / 255);
        if (outA <= 0)
        {
            return;
        }

        int dstWeight = (dstA * invSrcA) / 255;
        px[0] = (byte)Math.Min(255, ((srcB * srcA) + (px[0] * dstWeight)) / outA);
        px[1] = (byte)Math.Min(255, ((srcG * srcA) + (px[1] * dstWeight)) / outA);
        px[2] = (byte)Math.Min(255, ((srcR * srcA) + (px[2] * dstWeight)) / outA);
        px[3] = (byte)Math.Min(255, outA);
    }
}
