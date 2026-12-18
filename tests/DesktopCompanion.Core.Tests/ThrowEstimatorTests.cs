using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Physics;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class ThrowEstimatorTests
{
    [Fact]
    public void EstimateVelocity_ExactLinearMotion_RecoversExactVelocity()
    {
        var estimator = new ThrowEstimator(windowSec: 0.080, maxSpeedPxPerSec: 3500.0);
        const double vx = 1200.0;
        const double vy = -650.0;

        for (int i = 0; i <= 8; i++)
        {
            double t = 1.0 + (i * 0.010);
            estimator.AddSample(new PxPoint(100.0 + (vx * (t - 1.0)), 500.0 + (vy * (t - 1.0))), t);
        }

        PxPoint est = estimator.EstimateVelocity(nowTimestampSec: 1.080, scale: 1.0);

        Assert.InRange(est.X, vx - 1.0, vx + 1.0);
        Assert.InRange(est.Y, vy - 1.0, vy + 1.0);
    }

    [Fact]
    public void EstimateVelocity_StationaryRelease_ReturnsNearZeroVelocity()
    {
        var estimator = new ThrowEstimator();

        for (int i = 0; i <= 6; i++)
        {
            estimator.AddSample(new PxPoint(420.0, 310.0), 2.0 + (i * 0.010));
        }

        PxPoint est = estimator.EstimateVelocity(nowTimestampSec: 2.060);

        Assert.True(est.Length < 1e-3);
    }

    [Fact]
    public void EstimateVelocity_ExtremeSpeed_ClampsAtMaxSpeedPreservingDirection()
    {
        var estimator = new ThrowEstimator(windowSec: 0.080, maxSpeedPxPerSec: 3500.0);

        // Move at (6000, 8000) px/s -> magnitude 10,000 px/s, direction (0.6, 0.8).
        for (int i = 0; i <= 5; i++)
        {
            double dt = i * 0.010;
            estimator.AddSample(new PxPoint(6000.0 * dt, 8000.0 * dt), 5.0 + dt);
        }

        PxPoint est = estimator.EstimateVelocity(nowTimestampSec: 5.050, scale: 1.0);

        Assert.Equal(3500.0, est.Length, precision: 2);
        Assert.Equal(3500.0 * 0.6, est.X, precision: 2);
        Assert.Equal(3500.0 * 0.8, est.Y, precision: 2);
    }

    [Fact]
    public void EstimateVelocity_StaleSamplesOlderThanWindow_Ignored()
    {
        var estimator = new ThrowEstimator(windowSec: 0.080);

        // Fast flick at t=0.00..0.05, then nothing until t=0.25.
        estimator.AddSample(new PxPoint(0, 0), 0.00);
        estimator.AddSample(new PxPoint(100, 0), 0.05);

        PxPoint est = estimator.EstimateVelocity(nowTimestampSec: 0.25);

        Assert.Equal(PxPoint.Zero, est);
    }
}
