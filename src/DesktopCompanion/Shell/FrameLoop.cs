using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopCompanion.Shell;

internal enum FrameLoopTier
{
    Off = 0,
    Low = 1,
    Full = 2
}

/// <summary>
/// 3-tier frame loop: Off (unsubscribed), Low (10Hz DispatcherTimer), Full (CompositionTarget.Rendering).
/// Automatically unsubscribes CompositionTarget.Rendering when Low/Off or Dormant to save idle GPU/CPU power.
/// Clamps dt &lt;= 0.05s using Stopwatch.
/// </summary>
internal sealed class FrameLoop : IDisposable
{
    private const double MaxDtSec = 0.05;
    private const double SoftwareRenderMinFrameSec = 1.0 / 30.0;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DispatcherTimer _lowTierTimer;

    private FrameLoopTier _requestedTier = FrameLoopTier.Off;
    private FrameLoopTier _activeTier = FrameLoopTier.Off;
    private bool _suppressedDormant;
    private bool _paused;
    private double _lastTickSec;
    private bool _subscribedRendering;
    private bool _disposed;

    public FrameLoopTier ActiveTier => _activeTier;

    public double CurrentTimeSec => _clock.Elapsed.TotalSeconds;

    /// <summary>
    /// Fired on UI thread with (dtSec, totalTimeSec).
    /// </summary>
    public event Action<double, double>? Tick;

    public FrameLoop(Dispatcher uiDispatcher)
    {
        _lowTierTimer = new DispatcherTimer(DispatcherPriority.Render, uiDispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _lowTierTimer.Tick += OnLowTierTick;
        _lastTickSec = _clock.Elapsed.TotalSeconds;
    }

    public void SetTier(FrameLoopTier tier)
    {
        _requestedTier = tier;
        ApplyEffectiveTier();
    }

    public void SetSuppressed(bool isDormant)
    {
        if (_suppressedDormant == isDormant)
        {
            return;
        }

        _suppressedDormant = isDormant;
        ApplyEffectiveTier();
    }

    public void SetPaused(bool isPaused)
    {
        if (_paused == isPaused)
        {
            return;
        }

        _paused = isPaused;
        ApplyEffectiveTier();
    }

    private void ApplyEffectiveTier()
    {
        if (_disposed)
        {
            return;
        }

        FrameLoopTier target = (_suppressedDormant || _paused) ? FrameLoopTier.Off : _requestedTier;
        if (target == _activeTier)
        {
            return;
        }

        _activeTier = target;
        _lastTickSec = _clock.Elapsed.TotalSeconds;

        switch (target)
        {
            case FrameLoopTier.Off:
                UnsubscribeRendering();
                _lowTierTimer.Stop();
                break;

            case FrameLoopTier.Low:
                UnsubscribeRendering();
                _lowTierTimer.Start();
                break;

            case FrameLoopTier.Full:
                _lowTierTimer.Stop();
                SubscribeRendering();
                break;
        }
    }

    private void SubscribeRendering()
    {
        if (!_subscribedRendering)
        {
            CompositionTarget.Rendering += OnCompositionRendering;
            _subscribedRendering = true;
        }
    }

    private void UnsubscribeRendering()
    {
        if (_subscribedRendering)
        {
            CompositionTarget.Rendering -= OnCompositionRendering;
            _subscribedRendering = false;
        }
    }

    private void OnCompositionRendering(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        double rawDt = now - _lastTickSec;

        // Throttle to 30fps on software rendering tier (e.g. RDP).
        if ((RenderCapability.Tier >> 16) == 0 && rawDt < SoftwareRenderMinFrameSec)
        {
            return;
        }

        if (rawDt <= 0.0005)
        {
            return;
        }

        _lastTickSec = now;
        double dt = Math.Min(rawDt, MaxDtSec);
        Tick?.Invoke(dt, now);
    }

    private void OnLowTierTick(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        double rawDt = now - _lastTickSec;
        if (rawDt <= 0.0)
        {
            return;
        }

        _lastTickSec = now;
        double dt = Math.Min(rawDt, MaxDtSec);
        Tick?.Invoke(dt, now);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnsubscribeRendering();
        _lowTierTimer.Stop();
    }
}
