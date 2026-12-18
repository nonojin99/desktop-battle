using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Physics;

/// <summary>
/// Result of evaluating attached window horizontal oscillation.
/// </summary>
public readonly record struct ShakeResult(
    bool Triggered,
    double Energy,
    PxPoint ImpulsePxPerSec)
{
    public static ShakeResult None => new(false, 0.0, PxPoint.Zero);
}

/// <summary>
/// Tracks horizontal oscillation of a character's attached window and emits a shake-off impulse
/// when at least <see cref="RequiredReversals"/> direction reversals occur within <see cref="WindowSec"/>
/// with cumulative horizontal amplitude at least <see cref="MinCumulativeAmplitudePx"/> * scale.
/// </summary>
public sealed class ShakeDetector
{
    private readonly record struct ReversalEvent(double TimestampSec, double AmplitudePx);

    private readonly List<ReversalEvent> _reversals = new(8);

    private nint _trackedHwnd;
    private double _strokeStartX;
    private double _strokeExtremeX;
    private double _lastX;
    private double _lastTimestampSec;
    private double _recentVx;
    private int _strokeDirection;
    private bool _initialized;

    public double WindowSec { get; }

    public int RequiredReversals { get; }

    public double MinCumulativeAmplitudePx { get; }

    public double MinReversalDeltaPx { get; }

    public double ShakeUpImpulsePxPerSec { get; }

    public double CurrentEnergy { get; private set; }

    public ShakeDetector(
        double windowSec = 0.6,
        int requiredReversals = 3,
        double minCumulativeAmplitudePx = 90.0,
        double minReversalDeltaPx = 12.0,
        double shakeUpImpulsePxPerSec = 480.0)
    {
        WindowSec = Math.Max(0.1, windowSec);
        RequiredReversals = Math.Max(1, requiredReversals);
        MinCumulativeAmplitudePx = Math.Max(1.0, minCumulativeAmplitudePx);
        MinReversalDeltaPx = Math.Max(1.0, minReversalDeltaPx);
        ShakeUpImpulsePxPerSec = Math.Max(100.0, shakeUpImpulsePxPerSec);
    }

    public void Reset()
    {
        _reversals.Clear();
        _trackedHwnd = 0;
        _strokeDirection = 0;
        _initialized = false;
        _recentVx = 0.0;
        CurrentEnergy = 0.0;
    }

    public ShakeResult Update(nint hwnd, double windowX, double timestampSec, double scale = 1.0)
    {
        if (hwnd == 0)
        {
            Reset();
            return ShakeResult.None;
        }

        double effectiveScale = scale > 0.0 ? scale : 1.0;

        if (!_initialized || hwnd != _trackedHwnd || timestampSec < _lastTimestampSec)
        {
            _reversals.Clear();
            _trackedHwnd = hwnd;
            _strokeStartX = windowX;
            _strokeExtremeX = windowX;
            _lastX = windowX;
            _lastTimestampSec = timestampSec;
            _strokeDirection = 0;
            _recentVx = 0.0;
            _initialized = true;
            CurrentEnergy = 0.0;
            return ShakeResult.None;
        }

        double dt = timestampSec - _lastTimestampSec;
        double dx = windowX - _lastX;
        if (dt > 1e-4)
        {
            _recentVx = dx / dt;
        }

        _lastX = windowX;
        _lastTimestampSec = timestampSec;

        double minStroke = MinReversalDeltaPx * effectiveScale;

        if (_strokeDirection == 0)
        {
            double disp = windowX - _strokeStartX;
            if (Math.Abs(disp) >= minStroke)
            {
                _strokeDirection = Math.Sign(disp);
                _strokeExtremeX = windowX;
            }
        }
        else if (_strokeDirection > 0)
        {
            if (windowX >= _strokeExtremeX)
            {
                _strokeExtremeX = windowX;
            }
            else if (_strokeExtremeX - windowX >= minStroke)
            {
                // Direction reversed from right (+1) to left (-1).
                double amp = Math.Abs(_strokeExtremeX - _strokeStartX);
                _reversals.Add(new ReversalEvent(timestampSec, amp));
                _strokeStartX = _strokeExtremeX;
                _strokeExtremeX = windowX;
                _strokeDirection = -1;
            }
        }
        else // _strokeDirection < 0
        {
            if (windowX <= _strokeExtremeX)
            {
                _strokeExtremeX = windowX;
            }
            else if (windowX - _strokeExtremeX >= minStroke)
            {
                // Direction reversed from left (-1) to right (+1).
                double amp = Math.Abs(_strokeExtremeX - _strokeStartX);
                _reversals.Add(new ReversalEvent(timestampSec, amp));
                _strokeStartX = _strokeExtremeX;
                _strokeExtremeX = windowX;
                _strokeDirection = 1;
            }
        }

        // Prune reversals outside the sliding time window.
        double cutoff = timestampSec - WindowSec;
        for (int i = _reversals.Count - 1; i >= 0; i--)
        {
            if (_reversals[i].TimestampSec < cutoff)
            {
                _reversals.RemoveAt(i);
            }
        }

        double cumulativeAmplitude = Math.Abs(windowX - _strokeStartX);
        for (int i = 0; i < _reversals.Count; i++)
        {
            cumulativeAmplitude += _reversals[i].AmplitudePx;
        }

        double requiredAmplitude = MinCumulativeAmplitudePx * effectiveScale;
        double reversalRatio = (double)_reversals.Count / RequiredReversals;
        double amplitudeRatio = cumulativeAmplitude / requiredAmplitude;
        CurrentEnergy = Math.Clamp(Math.Min(reversalRatio, amplitudeRatio), 0.0, 1.0);

        if (_reversals.Count >= RequiredReversals && cumulativeAmplitude >= requiredAmplitude)
        {
            double vx = Math.Clamp(_recentVx * 0.55, -750.0 * effectiveScale, 750.0 * effectiveScale);
            if (Math.Abs(vx) < 120.0 * effectiveScale)
            {
                vx = (_strokeDirection == 0 ? 1 : _strokeDirection) * 180.0 * effectiveScale;
            }

            var impulse = new PxPoint(vx, -ShakeUpImpulsePxPerSec * effectiveScale);

            // Reset reversal history to avoid double-triggering on consecutive frames.
            _reversals.Clear();
            _strokeStartX = windowX;
            _strokeExtremeX = windowX;
            _strokeDirection = 0;
            CurrentEnergy = 1.0;

            return new ShakeResult(true, 1.0, impulse);
        }

        return new ShakeResult(false, CurrentEnergy, PxPoint.Zero);
    }
}
