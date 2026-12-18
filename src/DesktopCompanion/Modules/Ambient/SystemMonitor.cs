using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Win32;

namespace DesktopCompanion.Modules.Ambient;

/// <summary>
/// 1Hz Win32 system telemetry sampler computing delta CPU% (GetSystemTimes with EMA smoothing),
/// RAM usage (GlobalMemoryStatusEx), battery/AC status (GetSystemPowerStatus), and user idle
/// time (GetLastInputInfo). Completely paused during Dormant suppression to keep idle CPU ~0%.
/// </summary>
internal sealed class SystemMonitor : IDisposable
{
    private const double CpuEmaAlpha = 0.45;

    private readonly DispatcherTimer _timer;

    private bool _hasPrevCpuTimes;
    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private double _smoothedCpuPercent;
    private bool _running;
    private bool _paused;
    private bool _disposed;

    public SystemMetrics CurrentMetrics { get; private set; } = SystemMetrics.Empty;

    public event Action<SystemMetrics>? Sampled;

    public SystemMonitor(Dispatcher uiDispatcher)
    {
        ArgumentNullException.ThrowIfNull(uiDispatcher);

        _timer = new DispatcherTimer(DispatcherPriority.Background, uiDispatcher)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timer.Tick += OnTimerTick;
    }

    public void Start()
    {
        if (_disposed || _running)
        {
            return;
        }

        _running = true;
        _hasPrevCpuTimes = false;
        if (!_paused)
        {
            // Seed baseline immediately so the next 1Hz tick has an accurate CPU delta.
            SampleNow(emitEvent: true);
            _timer.Start();
        }
    }

    public void Stop()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        _timer.Stop();
        _hasPrevCpuTimes = false;
    }

    public void SetPaused(bool paused)
    {
        if (_disposed || _paused == paused)
        {
            return;
        }

        _paused = paused;
        if (!_running)
        {
            return;
        }

        if (_paused)
        {
            _timer.Stop();
            _hasPrevCpuTimes = false;
        }
        else
        {
            // Re-seed CPU delta cleanly after Dormant pause so there is no artificial spike.
            SampleNow(emitEvent: true);
            _timer.Start();
        }
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (_disposed || !_running || _paused)
        {
            return;
        }

        SampleNow(emitEvent: true);
    }

    public SystemMetrics SampleNow(bool emitEvent = false)
    {
        (double cpuSmoothed, double cpuRaw) = SampleCpu();
        (double memLoadPct, ulong availBytes, ulong totalBytes) = SampleMemory();
        BatteryInfo battery = SampleBattery();
        TimeSpan idleDuration = SampleUserIdle();

        var metrics = new SystemMetrics(
            TimestampUtc: DateTimeOffset.UtcNow,
            CpuPercent: cpuSmoothed,
            CpuPercentRaw: cpuRaw,
            MemoryLoadPercent: memLoadPct,
            MemoryAvailableBytes: availBytes,
            MemoryTotalBytes: totalBytes,
            Battery: battery,
            UserIdleDuration: idleDuration);

        CurrentMetrics = metrics;
        if (emitEvent)
        {
            Sampled?.Invoke(metrics);
        }

        return metrics;
    }

    public static string FormatTraySummary(SystemMetrics metrics)
    {
        int cpu = (int)Math.Round(Math.Clamp(metrics.CpuPercent, 0.0, 100.0));
        int ram = (int)Math.Round(Math.Clamp(metrics.MemoryLoadPercent, 0.0, 100.0));

        string ramDetail = string.Empty;
        if (metrics.MemoryTotalBytes > 0)
        {
            ulong usedBytes = metrics.MemoryTotalBytes >= metrics.MemoryAvailableBytes
                ? metrics.MemoryTotalBytes - metrics.MemoryAvailableBytes
                : 0UL;
            double usedGb = usedBytes / (1024.0 * 1024.0 * 1024.0);
            double totalGb = metrics.MemoryTotalBytes / (1024.0 * 1024.0 * 1024.0);
            ramDetail = string.Format(CultureInfo.InvariantCulture, " ({0:F1}/{1:F1}GB)", usedGb, totalGb);
        }

        string powerText;
        BatteryInfo bat = metrics.Battery;
        if (!bat.HasBattery || bat.Percent < 0)
        {
            powerText = "AC 전원";
        }
        else if (bat.IsCharging)
        {
            powerText = $"배터리 {bat.Percent}% (충전 중)";
        }
        else if (bat.OnAc)
        {
            powerText = $"배터리 {bat.Percent}% (AC)";
        }
        else
        {
            powerText = bat.SaverOn
                ? $"배터리 {bat.Percent}% (절전)"
                : $"배터리 {bat.Percent}%";
        }

        return $"CPU {cpu}% · RAM {ram}%{ramDetail} · {powerText}";
    }

    private (double smoothed, double raw) SampleCpu()
    {
        if (!Kernel32.GetSystemTimes(out FILETIME idleFt, out FILETIME kernelFt, out FILETIME userFt))
        {
            return (_smoothedCpuPercent, 0.0);
        }

        ulong idle = idleFt.ToUInt64();
        ulong kernel = kernelFt.ToUInt64();
        ulong user = userFt.ToUInt64();

        if (!_hasPrevCpuTimes)
        {
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasPrevCpuTimes = true;
            return (_smoothedCpuPercent, 0.0);
        }

        ulong deltaIdle = idle >= _prevIdle ? idle - _prevIdle : 0UL;
        ulong deltaKernel = kernel >= _prevKernel ? kernel - _prevKernel : 0UL;
        ulong deltaUser = user >= _prevUser ? user - _prevUser : 0UL;

        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        // In Win32 GetSystemTimes, kernel time includes idle time.
        ulong total = deltaKernel + deltaUser;
        if (total == 0UL)
        {
            return (_smoothedCpuPercent, 0.0);
        }

        ulong busy = total >= deltaIdle ? total - deltaIdle : 0UL;
        double raw = Math.Clamp((busy * 100.0) / total, 0.0, 100.0);
        _smoothedCpuPercent = (_smoothedCpuPercent * (1.0 - CpuEmaAlpha)) + (raw * CpuEmaAlpha);
        return (_smoothedCpuPercent, raw);
    }

    private static (double loadPct, ulong availBytes, ulong totalBytes) SampleMemory()
    {
        var status = new MEMORYSTATUSEX
        {
            dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>()
        };

        if (!Kernel32.GlobalMemoryStatusEx(ref status))
        {
            return (0.0, 0UL, 0UL);
        }

        double pct = status.ullTotalPhys > 0UL
            ? Math.Clamp(((double)(status.ullTotalPhys - Math.Min(status.ullTotalPhys, status.ullAvailPhys)) * 100.0) / status.ullTotalPhys, 0.0, 100.0)
            : Math.Clamp(status.dwMemoryLoad, 0u, 100u);

        return (pct, status.ullAvailPhys, status.ullTotalPhys);
    }

    private static BatteryInfo SampleBattery()
    {
        if (!Kernel32.GetSystemPowerStatus(out SYSTEM_POWER_STATUS sps))
        {
            return new BatteryInfo(false, -1, true, false, false, null);
        }

        bool hasBattery = (sps.BatteryFlag & 128) == 0 && sps.BatteryFlag != 255;
        int percent = hasBattery && sps.BatteryLifePercent <= 100 ? sps.BatteryLifePercent : -1;
        bool onAc = sps.ACLineStatus == 1 || !hasBattery || sps.ACLineStatus == 255;
        bool isCharging = hasBattery && (sps.BatteryFlag & 8) != 0;
        bool saverOn = (sps.SystemStatusFlag & 1) != 0;
        int? secondsRemaining = sps.BatteryLifeTime != uint.MaxValue && sps.BatteryLifeTime > 0u
            ? (int)Math.Min(int.MaxValue, sps.BatteryLifeTime)
            : null;

        return new BatteryInfo(hasBattery, percent, onAc, isCharging, saverOn, secondsRemaining);
    }

    private static TimeSpan SampleUserIdle()
    {
        var lii = new LASTINPUTINFO
        {
            cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>()
        };

        if (!User32.GetLastInputInfo(ref lii))
        {
            return TimeSpan.Zero;
        }

        uint elapsedMs = unchecked(Kernel32.GetTickCount() - lii.dwTime);
        return TimeSpan.FromMilliseconds(elapsedMs);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _running = false;
        _timer.Stop();
        _timer.Tick -= OnTimerTick;
    }
}
