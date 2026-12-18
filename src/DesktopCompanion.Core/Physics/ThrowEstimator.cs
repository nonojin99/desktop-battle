using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Physics;

/// <summary>
/// Estimates throw release velocity from an 80ms sliding ring buffer of pointer samples
/// using recency-weighted linear regression (ordinary least squares) with speed clamping.
/// Zero heap allocations during <see cref="AddSample"/> and <see cref="EstimateVelocity"/>.
/// </summary>
public sealed class ThrowEstimator
{
    public const double DefaultWindowSec = 0.080;
    public const double DefaultMaxSpeedPxPerSec = 3500.0;
    private const int BufferCapacity = 32;

    private readonly record struct PointerSample(double X, double Y, double TimeSec);

    private readonly PointerSample[] _buffer = new PointerSample[BufferCapacity];
    private int _writeIndex;
    private int _count;

    public double WindowSec { get; }

    public double MaxSpeedPxPerSec { get; }

    public int SampleCount => _count;

    public ThrowEstimator(
        double windowSec = DefaultWindowSec,
        double maxSpeedPxPerSec = DefaultMaxSpeedPxPerSec)
    {
        WindowSec = Math.Max(0.010, windowSec);
        MaxSpeedPxPerSec = Math.Max(100.0, maxSpeedPxPerSec);
    }

    public void Reset()
    {
        _writeIndex = 0;
        _count = 0;
    }

    public void AddSample(PxPoint positionPx, double timestampSec)
    {
        _buffer[_writeIndex] = new PointerSample(positionPx.X, positionPx.Y, timestampSec);
        _writeIndex = (_writeIndex + 1) % BufferCapacity;
        if (_count < BufferCapacity)
        {
            _count++;
        }
    }

    /// <summary>
    /// Computes recency-weighted least-squares velocity (px/s) over samples within
    /// [<paramref name="nowTimestampSec"/> - <see cref="WindowSec"/>, <paramref name="nowTimestampSec"/>],
    /// clamped to <see cref="MaxSpeedPxPerSec"/> * <paramref name="scale"/>.
    /// </summary>
    public PxPoint EstimateVelocity(double nowTimestampSec, double scale = 1.0)
    {
        if (_count < 2)
        {
            return PxPoint.Zero;
        }

        double effectiveScale = scale > 0.0 ? scale : 1.0;
        double cutoff = nowTimestampSec - WindowSec;

        // First pass: weighted means and valid sample count.
        int valid = 0;
        double minT = double.PositiveInfinity;
        double maxT = double.NegativeInfinity;
        double sumW = 0.0;
        double sumWT = 0.0;
        double sumWX = 0.0;
        double sumWY = 0.0;

        for (int i = 0; i < _count; i++)
        {
            PointerSample s = _buffer[i];
            if (s.TimeSec < cutoff || s.TimeSec > nowTimestampSec + 1e-6)
            {
                continue;
            }

            valid++;
            if (s.TimeSec < minT) minT = s.TimeSec;
            if (s.TimeSec > maxT) maxT = s.TimeSec;

            // Recency weight: exponential decay over the window (recent samples weighted higher,
            // while still recovering exact constant velocity for linear motion).
            double age = Math.Max(0.0, nowTimestampSec - s.TimeSec);
            double w = Math.Exp((-2.0 * age) / WindowSec);

            sumW += w;
            sumWT += w * s.TimeSec;
            sumWX += w * s.X;
            sumWY += w * s.Y;
        }

        if (valid < 2 || sumW <= 1e-12 || (maxT - minT) < 1e-4)
        {
            return PxPoint.Zero;
        }

        // If the pointer stopped moving for most of the tail of the window, release velocity is zero.
        if ((nowTimestampSec - maxT) > WindowSec * 0.75)
        {
            return PxPoint.Zero;
        }

        double meanT = sumWT / sumW;
        double meanX = sumWX / sumW;
        double meanY = sumWY / sumW;

        double stt = 0.0;
        double stx = 0.0;
        double sty = 0.0;

        for (int i = 0; i < _count; i++)
        {
            PointerSample s = _buffer[i];
            if (s.TimeSec < cutoff || s.TimeSec > nowTimestampSec + 1e-6)
            {
                continue;
            }

            double age = Math.Max(0.0, nowTimestampSec - s.TimeSec);
            double w = Math.Exp((-2.0 * age) / WindowSec);
            double dt = s.TimeSec - meanT;
            stt += w * dt * dt;
            stx += w * dt * (s.X - meanX);
            sty += w * dt * (s.Y - meanY);
        }

        if (stt <= 1e-12)
        {
            return PxPoint.Zero;
        }

        double vx = stx / stt;
        double vy = sty / stt;

        double maxSpeed = MaxSpeedPxPerSec * effectiveScale;
        double speedSq = (vx * vx) + (vy * vy);
        if (speedSq > maxSpeed * maxSpeed)
        {
            double speed = Math.Sqrt(speedSq);
            double factor = maxSpeed / speed;
            vx *= factor;
            vy *= factor;
        }

        return new PxPoint(vx, vy);
    }
}
