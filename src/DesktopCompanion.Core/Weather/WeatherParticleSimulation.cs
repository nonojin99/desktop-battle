using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Physics;

namespace DesktopCompanion.Core.Weather;

public struct RainDrop
{
    public bool Active;
    public double X;
    public double Y;
    public double PrevX;
    public double PrevY;
    public double Vx;
    public double Vy;
    public double LengthPx;
    public float Alpha;
}

public struct SnowFlake
{
    public bool Active;
    public double X;
    public double Y;
    public double PrevX;
    public double PrevY;
    public double Vx;
    public double Vy;
    public double RadiusPx;
    public double SwayPhase;
    public double SwayFreq;
    public double SwayAmpPx;
    public float Alpha;
}

public struct SplashParticle
{
    public bool Active;
    public double X;
    public double Y;
    public double Vx;
    public double Vy;
    public double AgeSec;
    public double MaxLifeSec;
    public double RadiusPx;
    public float Alpha;
}

public struct SnowClump
{
    public bool Active;
    public double X;
    public double Y;
    public double PrevX;
    public double PrevY;
    public double SpawnY;
    public double Vx;
    public double Vy;
    public double RadiusPx;
    public double AgeSec;
    public double MaxLifeSec;
    public float Alpha;
    public bool HasBounced;
}

/// <summary>
/// Fixed-budget, zero-allocation per-monitor weather particle simulator operating in canonical ScreenPx
/// coordinates (including negative secondary-monitor coordinates).
/// Performs swept collision against visible top <see cref="PxSegment"/>s from <see cref="PlatformMap"/>,
/// spawns upward-arcing rain splashes, deposits snowflakes into <see cref="SnowCapField"/>,
/// simulates falling shed snow clumps, and enforces WCAG-safe lightning flash bounds (&lt;= 0.30 alpha).
/// </summary>
public sealed class WeatherParticleSimulation
{
    public const int MaxRainDrops = 260;
    public const int MaxSnowFlakes = 220;
    public const int MaxSplashParticles = 160;
    public const int MaxSnowClumps = 120;
    public const double MaxLightningFlashAlpha = 0.30;
    public const double ReducedLightningFlashAlpha = 0.24;
    public const double MaxDtSec = 0.05;
    public const double MinDensityScale = 0.25;
    public const double MaxDensityScale = 1.50;

    private readonly RainDrop[] _rainDrops = new RainDrop[MaxRainDrops];
    private readonly SnowFlake[] _snowFlakes = new SnowFlake[MaxSnowFlakes];
    private readonly SplashParticle[] _splashes = new SplashParticle[MaxSplashParticles];
    private readonly SnowClump[] _snowClumps = new SnowClump[MaxSnowClumps];

    private int _splashCursor;
    private int _clumpCursor;
    private ulong _rngState;

    public MonitorInfo Monitor { get; private set; }

    public ReadOnlySpan<RainDrop> RainDrops => _rainDrops;
    public ReadOnlySpan<SnowFlake> SnowFlakes => _snowFlakes;
    public ReadOnlySpan<SplashParticle> SplashParticles => _splashes;
    public ReadOnlySpan<SnowClump> SnowClumps => _snowClumps;

    public int ActiveRainCount { get; private set; }
    public int ActiveSnowCount { get; private set; }
    public int ActiveSplashCount { get; private set; }
    public int ActiveSnowClumpCount { get; private set; }
    public int CollisionsThisStep { get; private set; }

    /// <summary>
    /// Current lightning flash overlay alpha, strictly bounded to [0.0, 0.30] for eye safety/WCAG.
    /// </summary>
    public double LightningFlashAlpha { get; private set; }

    /// <summary>
    /// Countdown timer in seconds until the next thunderstorm lightning flash.
    /// </summary>
    public double LightningTimer { get; private set; }

    /// <summary>
    /// True on the exact step when a lightning flash triggers.
    /// </summary>
    public bool LightningTriggeredThisStep { get; private set; }

    /// <summary>
    /// Horizontal ScreenPx coordinate of the most recent lightning flash on this monitor.
    /// </summary>
    public double LightningOriginXPx { get; private set; }

    public WeatherParticleSimulation(MonitorInfo monitor, int seed = 1337)
    {
        Monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _rngState = seed == 0 ? 0x9E3779B97F4A7C15UL : (ulong)(uint)seed * 0x9E3779B97F4A7C15UL;
        LightningTimer = 4.0 + (NextDouble01() * 6.0);
        LightningOriginXPx = monitor.BoundsPx.Center.X;
    }

    public void UpdateMonitor(MonitorInfo monitor)
    {
        Monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
    }

    /// <summary>
    /// Enqueues shed snow clumps from <see cref="SnowCapField"/> that overlap this monitor.
    /// </summary>
    public void AddShedClumps(IReadOnlyList<ShedSnowClump> clumps)
    {
        if (clumps is null || clumps.Count == 0)
        {
            return;
        }

        for (int i = 0; i < clumps.Count; i++)
        {
            AddShedClump(clumps[i]);
        }
    }

    /// <summary>
    /// Enqueues a single shed snow clump into the fixed-size clump pool if it belongs to this monitor.
    /// </summary>
    public bool AddShedClump(ShedSnowClump clump)
    {
        double dpi = GetDpiScale();
        double margin = 64.0 * dpi;
        PxRect bounds = Monitor.BoundsPx;
        if (clump.XPx < bounds.Left - margin || clump.XPx > bounds.Right + margin ||
            clump.YPx < bounds.Top - margin || clump.YPx > bounds.Bottom + margin)
        {
            return false;
        }

        int slot = FindClumpSlot();
        _snowClumps[slot] = new SnowClump
        {
            Active = true,
            X = clump.XPx,
            Y = clump.YPx,
            PrevX = clump.XPx,
            PrevY = clump.YPx,
            SpawnY = clump.YPx,
            Vx = clump.VxPxPerSec,
            Vy = clump.VyPxPerSec,
            RadiusPx = Math.Clamp(clump.RadiusPx, 1.5 * dpi, 8.0 * dpi),
            AgeSec = 0.0,
            MaxLifeSec = 4.5,
            Alpha = 0.95f,
            HasBounced = false
        };

        return true;
    }

    /// <summary>
    /// Advances all particle pools, swept ledge collisions, snow deposition, clump gravity, and lightning by <paramref name="dt"/>.
    /// Allocates zero heap memory per frame.
    /// </summary>
    public void Step(
        double dt,
        WeatherState weather,
        PlatformMap map,
        SnowCapField? snowCaps = null,
        double densityScale = 1.0,
        bool snowAccumulationEnabled = true,
        bool lightningEnabled = true,
        bool reduceFlashing = true)
    {
        ArgumentNullException.ThrowIfNull(weather);
        ArgumentNullException.ThrowIfNull(map);

        LightningTriggeredThisStep = false;
        CollisionsThisStep = 0;

        if (!double.IsFinite(dt) || dt <= 0.0)
        {
            return;
        }

        double stepDt = Math.Clamp(dt, 0.0, MaxDtSec);
        double clampedDensity = double.IsFinite(densityScale)
            ? Math.Clamp(densityScale, MinDensityScale, MaxDensityScale)
            : 1.0;

        double dpi = GetDpiScale();
        PxRect bounds = Monitor.BoundsPx;
        double intensity = Math.Clamp(weather.Intensity, 0.0, 1.0);
        double windPxPerSec = ComputeWindVelocityPxPerSec(weather, dpi);

        bool rainActive = WmoWeatherMapper.IsRainLike(weather.Kind) && intensity > 0.01;
        bool snowActive = WmoWeatherMapper.IsSnowLike(weather.Kind) && intensity > 0.01;

        int targetRain = rainActive
            ? Math.Clamp((int)Math.Round(MaxRainDrops * (0.20 + (0.55 * intensity)) * clampedDensity), 1, MaxRainDrops)
            : 0;

        int targetSnow = snowActive
            ? Math.Clamp((int)Math.Round(MaxSnowFlakes * (0.20 + (0.55 * intensity)) * clampedDensity), 1, MaxSnowFlakes)
            : 0;

        StepRain(stepDt, targetRain, intensity, windPxPerSec, dpi, bounds, map);
        StepSnow(stepDt, targetSnow, intensity, windPxPerSec, dpi, bounds, map, snowCaps, snowAccumulationEnabled);
        StepSplashes(stepDt, dpi, bounds);
        StepSnowClumps(stepDt, windPxPerSec * 0.25, dpi, bounds, map);
        StepLightning(stepDt, weather, lightningEnabled, reduceFlashing, bounds);
    }

    public void Clear()
    {
        Array.Clear(_rainDrops);
        Array.Clear(_snowFlakes);
        Array.Clear(_splashes);
        Array.Clear(_snowClumps);
        ActiveRainCount = 0;
        ActiveSnowCount = 0;
        ActiveSplashCount = 0;
        ActiveSnowClumpCount = 0;
        CollisionsThisStep = 0;
        LightningFlashAlpha = 0.0;
        LightningTriggeredThisStep = false;
    }

    private void StepRain(
        double dt,
        int targetCount,
        double intensity,
        double windPxPerSec,
        double dpi,
        PxRect bounds,
        PlatformMap map)
    {
        int active = 0;
        double marginX = 180.0 * dpi;
        double bottomKill = bounds.Bottom + (32.0 * dpi);

        for (int i = 0; i < MaxRainDrops; i++)
        {
            ref RainDrop drop = ref _rainDrops[i];
            if (!drop.Active)
            {
                continue;
            }

            drop.PrevX = drop.X;
            drop.PrevY = drop.Y;
            drop.X += drop.Vx * dt;
            drop.Y += drop.Vy * dt;

            PxSegment? hit = map.FindLandingSegment(
                new PxPoint(drop.PrevX, drop.PrevY),
                new PxPoint(drop.X, drop.Y));

            if (hit.HasValue)
            {
                PxSegment seg = hit.Value;
                double dy = drop.Y - drop.PrevY;
                double t = dy > 1e-9 ? Math.Clamp((seg.Y - drop.PrevY) / dy, 0.0, 1.0) : 1.0;
                double hitX = drop.PrevX + ((drop.X - drop.PrevX) * t);

                SpawnSplashes(hitX, seg.Y - 1.0, dpi, intensity);
                drop.Active = false;
                CollisionsThisStep++;
                continue;
            }

            if (drop.Y > bottomKill || drop.X < bounds.Left - marginX || drop.X > bounds.Right + marginX)
            {
                drop.Active = false;
                continue;
            }

            active++;
        }

        // Gradually spawn raindrops up to target budget (cap per-step burst for natural curtains).
        int deficit = targetCount - active;
        if (deficit > 0)
        {
            int maxSpawnThisStep = Math.Max(4, (int)Math.Ceiling(targetCount * dt * 3.5));
            int toSpawn = Math.Min(deficit, maxSpawnThisStep);
            double windSpan = Math.Abs(windPxPerSec) * 0.45;
            double spawnLeft = bounds.Left - windSpan;
            double spawnWidth = bounds.Width + (windSpan * 2.0);

            for (int i = 0; i < MaxRainDrops && toSpawn > 0; i++)
            {
                if (_rainDrops[i].Active)
                {
                    continue;
                }

                double speedScale = 0.85 + (NextDouble01() * 0.35);
                double vy = (680.0 + (360.0 * intensity)) * dpi * speedScale;
                double vx = windPxPerSec + (NextDoubleSigned() * 25.0 * dpi);
                double x = spawnLeft + (NextDouble01() * spawnWidth);
                double y = bounds.Top - (NextDouble01() * 24.0 * dpi);

                _rainDrops[i] = new RainDrop
                {
                    Active = true,
                    X = x,
                    Y = y,
                    PrevX = x,
                    PrevY = y,
                    Vx = vx,
                    Vy = vy,
                    LengthPx = (10.0 + (12.0 * intensity) + (NextDouble01() * 6.0)) * dpi,
                    Alpha = (float)(0.42 + (0.35 * intensity) + (NextDouble01() * 0.15))
                };

                active++;
                toSpawn--;
            }
        }

        ActiveRainCount = active;
    }

    private void StepSnow(
        double dt,
        int targetCount,
        double intensity,
        double windPxPerSec,
        double dpi,
        PxRect bounds,
        PlatformMap map,
        SnowCapField? snowCaps,
        bool snowAccumulationEnabled)
    {
        int active = 0;
        double marginX = 160.0 * dpi;
        double bottomKill = bounds.Bottom + (24.0 * dpi);

        for (int i = 0; i < MaxSnowFlakes; i++)
        {
            ref SnowFlake flake = ref _snowFlakes[i];
            if (!flake.Active)
            {
                continue;
            }

            flake.PrevX = flake.X;
            flake.PrevY = flake.Y;
            flake.SwayPhase += flake.SwayFreq * dt;

            double swayVx = Math.Cos(flake.SwayPhase) * flake.SwayAmpPx;
            flake.X += (flake.Vx + swayVx) * dt;
            flake.Y += flake.Vy * dt;

            PxSegment? hit = map.FindLandingSegment(
                new PxPoint(flake.PrevX, flake.PrevY),
                new PxPoint(flake.X, flake.Y));

            if (hit.HasValue)
            {
                PxSegment seg = hit.Value;
                double dy = flake.Y - flake.PrevY;
                double t = dy > 1e-9 ? Math.Clamp((seg.Y - flake.PrevY) / dy, 0.0, 1.0) : 1.0;
                double hitX = flake.PrevX + ((flake.X - flake.PrevX) * t);

                if (snowAccumulationEnabled && snowCaps is not null)
                {
                    double depositPx = (0.50 + (0.35 * intensity)) * dpi;
                    snowCaps.Deposit(seg.Hwnd, hitX, depositPx, seg, dpi);
                }

                flake.Active = false;
                CollisionsThisStep++;
                continue;
            }

            if (flake.Y > bottomKill || flake.X < bounds.Left - marginX || flake.X > bounds.Right + marginX)
            {
                flake.Active = false;
                continue;
            }

            active++;
        }

        int deficit = targetCount - active;
        if (deficit > 0)
        {
            int maxSpawnThisStep = Math.Max(3, (int)Math.Ceiling(targetCount * dt * 2.5));
            int toSpawn = Math.Min(deficit, maxSpawnThisStep);
            double windSpan = Math.Abs(windPxPerSec) * 0.6;
            double spawnLeft = bounds.Left - windSpan;
            double spawnWidth = bounds.Width + (windSpan * 2.0);

            for (int i = 0; i < MaxSnowFlakes && toSpawn > 0; i++)
            {
                if (_snowFlakes[i].Active)
                {
                    continue;
                }

                double x = spawnLeft + (NextDouble01() * spawnWidth);
                double y = bounds.Top - (NextDouble01() * 20.0 * dpi);
                double vy = (58.0 + (62.0 * intensity) + (NextDouble01() * 38.0)) * dpi;
                double vx = (windPxPerSec * 0.45) + (NextDoubleSigned() * 14.0 * dpi);

                _snowFlakes[i] = new SnowFlake
                {
                    Active = true,
                    X = x,
                    Y = y,
                    PrevX = x,
                    PrevY = y,
                    Vx = vx,
                    Vy = vy,
                    RadiusPx = (1.6 + (NextDouble01() * 2.4)) * dpi,
                    SwayPhase = NextDouble01() * Math.PI * 2.0,
                    SwayFreq = 1.6 + (NextDouble01() * 2.2),
                    SwayAmpPx = (14.0 + (NextDouble01() * 24.0)) * dpi,
                    Alpha = (float)(0.65 + (NextDouble01() * 0.30))
                };

                active++;
                toSpawn--;
            }
        }

        ActiveSnowCount = active;
    }

    private void StepSplashes(double dt, double dpi, PxRect bounds)
    {
        int active = 0;
        double gravity = 640.0 * dpi;
        double bottomKill = bounds.Bottom + (24.0 * dpi);

        for (int i = 0; i < MaxSplashParticles; i++)
        {
            ref SplashParticle p = ref _splashes[i];
            if (!p.Active)
            {
                continue;
            }

            p.AgeSec += dt;
            if (p.AgeSec >= p.MaxLifeSec || p.Y > bottomKill)
            {
                p.Active = false;
                continue;
            }

            p.Vy += gravity * dt;
            p.X += p.Vx * dt;
            p.Y += p.Vy * dt;

            double lifeRatio = 1.0 - (p.AgeSec / p.MaxLifeSec);
            p.Alpha = (float)Math.Clamp(lifeRatio * 0.85, 0.0, 1.0);
            active++;
        }

        ActiveSplashCount = active;
    }

    private void StepSnowClumps(
        double dt,
        double windPxPerSec,
        double dpi,
        PxRect bounds,
        PlatformMap map)
    {
        int active = 0;
        double gravity = 920.0 * dpi;
        double bottomKill = bounds.Bottom + (32.0 * dpi);

        for (int i = 0; i < MaxSnowClumps; i++)
        {
            ref SnowClump c = ref _snowClumps[i];
            if (!c.Active)
            {
                continue;
            }

            c.AgeSec += dt;
            if (c.AgeSec >= c.MaxLifeSec || c.Y > bottomKill)
            {
                c.Active = false;
                continue;
            }

            c.PrevX = c.X;
            c.PrevY = c.Y;
            c.Vx += (windPxPerSec - c.Vx) * Math.Min(1.0, 1.2 * dt);
            c.Vy += gravity * dt;
            c.X += c.Vx * dt;
            c.Y += c.Vy * dt;

            // Check swept collision against lower ledges or taskbar floor (skipping the source ledge right at spawn).
            if (c.Vy > 0.0)
            {
                PxSegment? hit = map.FindLandingSegment(
                    new PxPoint(c.PrevX, c.PrevY),
                    new PxPoint(c.X, c.Y));

                if (hit.HasValue)
                {
                    PxSegment seg = hit.Value;
                    bool isSourceLedgeAtSpawn = !seg.IsTaskbar && c.AgeSec < 0.08 && Math.Abs(seg.Y - c.SpawnY) <= 6.0 * dpi;
                    if (!isSourceLedgeAtSpawn)
                    {
                        double dy = c.Y - c.PrevY;
                        double t = dy > 1e-9 ? Math.Clamp((seg.Y - c.PrevY) / dy, 0.0, 1.0) : 1.0;
                        double hitX = c.PrevX + ((c.X - c.PrevX) * t);

                        CollisionsThisStep++;
                        SpawnSnowScatterPuffs(hitX, seg.Y - 1.0, dpi);

                        if (!c.HasBounced && !seg.IsTaskbar && c.RadiusPx > 2.2 * dpi)
                        {
                            // Scatter-bounce off an intermediate lower ledge once with reduced mass.
                            c.HasBounced = true;
                            c.X = hitX;
                            c.Y = seg.Y - 1.5;
                            c.Vx = (c.Vx * 0.4) + (NextDoubleSigned() * 95.0 * dpi);
                            c.Vy = -(75.0 + (NextDouble01() * 65.0)) * dpi;
                            c.RadiusPx *= 0.6;
                            c.MaxLifeSec = Math.Min(c.MaxLifeSec, c.AgeSec + 0.65);
                        }
                        else
                        {
                            // Dissolve on floor or second impact.
                            c.Active = false;
                            continue;
                        }
                    }
                }
            }

            double lifeRemaining = Math.Clamp(1.0 - (c.AgeSec / c.MaxLifeSec), 0.0, 1.0);
            c.Alpha = (float)(0.95 * Math.Min(1.0, lifeRemaining * 2.5));
            active++;
        }

        ActiveSnowClumpCount = active;
    }

    private void StepLightning(
        double dt,
        WeatherState weather,
        bool lightningEnabled,
        bool reduceFlashing,
        PxRect bounds)
    {
        if (!lightningEnabled || !WmoWeatherMapper.IsThunderstorm(weather.Kind))
        {
            LightningFlashAlpha = Math.Max(0.0, LightningFlashAlpha - (dt * 3.0));
            return;
        }

        LightningFlashAlpha = Math.Max(0.0, LightningFlashAlpha - (dt * 1.8));
        LightningTimer -= dt;

        if (LightningTimer <= 0.0)
        {
            double peak = reduceFlashing ? ReducedLightningFlashAlpha : MaxLightningFlashAlpha;
            LightningFlashAlpha = Math.Clamp(peak, 0.0, MaxLightningFlashAlpha);
            LightningTriggeredThisStep = true;
            LightningOriginXPx = bounds.Left + (bounds.Width * (0.15 + (NextDouble01() * 0.70)));

            // Enforce >= 6s (or >= 8s when reduceFlashing is on) between flashes — well below WCAG 3Hz ceiling.
            double minInterval = reduceFlashing ? 8.0 : 6.0;
            double span = reduceFlashing ? 14.0 : 10.0;
            LightningTimer = minInterval + (NextDouble01() * span);
        }
    }

    private void SpawnSplashes(double hitX, double hitY, double dpi, double intensity)
    {
        int count = NextDouble01() < 0.5 ? 2 : 3;
        for (int i = 0; i < count; i++)
        {
            int slot = FindSplashSlot();
            double spreadVx = NextDoubleSigned() * (75.0 + (45.0 * intensity)) * dpi;
            double upwardVy = -(90.0 + (NextDouble01() * 110.0) + (35.0 * intensity)) * dpi;

            _splashes[slot] = new SplashParticle
            {
                Active = true,
                X = hitX,
                Y = hitY,
                Vx = spreadVx,
                Vy = upwardVy,
                AgeSec = 0.0,
                MaxLifeSec = 0.18 + (NextDouble01() * 0.16),
                RadiusPx = (1.2 + (NextDouble01() * 1.1)) * dpi,
                Alpha = 0.85f
            };
        }
    }

    private void SpawnSnowScatterPuffs(double hitX, double hitY, double dpi)
    {
        for (int i = 0; i < 2; i++)
        {
            int slot = FindSplashSlot();
            _splashes[slot] = new SplashParticle
            {
                Active = true,
                X = hitX,
                Y = hitY,
                Vx = NextDoubleSigned() * 65.0 * dpi,
                Vy = -(45.0 + (NextDouble01() * 65.0)) * dpi,
                AgeSec = 0.0,
                MaxLifeSec = 0.22 + (NextDouble01() * 0.14),
                RadiusPx = (1.6 + (NextDouble01() * 1.4)) * dpi,
                Alpha = 0.90f
            };
        }
    }

    private int FindSplashSlot()
    {
        for (int i = 0; i < MaxSplashParticles; i++)
        {
            int idx = (_splashCursor + i) % MaxSplashParticles;
            if (!_splashes[idx].Active)
            {
                _splashCursor = (idx + 1) % MaxSplashParticles;
                return idx;
            }
        }

        int overwrite = _splashCursor;
        _splashCursor = (_splashCursor + 1) % MaxSplashParticles;
        return overwrite;
    }

    private int FindClumpSlot()
    {
        for (int i = 0; i < MaxSnowClumps; i++)
        {
            int idx = (_clumpCursor + i) % MaxSnowClumps;
            if (!_snowClumps[idx].Active)
            {
                _clumpCursor = (idx + 1) % MaxSnowClumps;
                return idx;
            }
        }

        int overwrite = _clumpCursor;
        _clumpCursor = (_clumpCursor + 1) % MaxSnowClumps;
        return overwrite;
    }

    private double GetDpiScale() => Monitor.Scale > 0.0 ? Monitor.Scale : 1.0;

    private static double ComputeWindVelocityPxPerSec(WeatherState weather, double dpi)
    {
        double speedKmh = double.IsFinite(weather.WindSpeedKmh) ? Math.Clamp(weather.WindSpeedKmh, 0.0, 120.0) : 0.0;
        double rad = weather.WindDirectionDeg * (Math.PI / 180.0);
        // Project wind onto horizontal screen drift (gentle slant, capped so precipitation stays readable).
        double horizontalFactor = Math.Sin(rad);
        if (Math.Abs(horizontalFactor) < 0.25 && speedKmh > 1.0)
        {
            horizontalFactor = horizontalFactor < 0.0 ? -0.35 : 0.35;
        }

        return Math.Clamp(horizontalFactor * speedKmh * 4.5 * dpi, -260.0 * dpi, 260.0 * dpi);
    }

    private double NextDouble01()
    {
        // SplitMix64 / XorShift64* — deterministic and zero heap allocation.
        ulong x = _rngState;
        x ^= x >> 12;
        x ^= x << 25;
        x ^= x >> 27;
        _rngState = x == 0 ? 0x9E3779B97F4A7C15UL : x;
        ulong mixed = _rngState * 2685821657736338717UL;
        return (mixed >> 11) * (1.0 / (1UL << 53));
    }

    private double NextDoubleSigned() => (NextDouble01() * 2.0) - 1.0;
}
