using DesktopCompanion.Core.Physics;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class ShakeDetectorTests
{
    [Fact]
    public void Update_RapidOscillation_TriggersShakeOffWithUpwardImpulse()
    {
        var detector = new ShakeDetector(windowSec: 0.6, requiredReversals: 3, minCumulativeAmplitudePx: 90.0);

        // Oscillate window left/right by 60px per stroke over 0.4s (3 reversals, total amp >> 90px).
        double[] xs = { 200, 260, 200, 260, 200 };
        double t = 0.0;
        ShakeResult last = ShakeResult.None;

        foreach (double x in xs)
        {
            last = detector.Update(hwnd: 101, windowX: x, timestampSec: t, scale: 1.0);
            t += 0.08;
        }

        Assert.True(last.Triggered);
        Assert.Equal(1.0, last.Energy, precision: 4);
        Assert.True(last.ImpulsePxPerSec.Y < -200.0);
    }

    [Fact]
    public void Update_SlowMonotonicDrag_DoesNotTrigger()
    {
        var detector = new ShakeDetector();
        bool anyTriggered = false;

        for (int i = 0; i <= 40; i++)
        {
            double x = 100.0 + (i * 15.0);
            double t = i * 0.016;
            ShakeResult res = detector.Update(hwnd: 101, windowX: x, timestampSec: t, scale: 1.0);
            if (res.Triggered)
            {
                anyTriggered = true;
            }
        }

        Assert.False(anyTriggered);
    }

    [Fact]
    public void Update_TinyJitterBelowReversalThreshold_DoesNotTrigger()
    {
        var detector = new ShakeDetector();
        bool anyTriggered = false;

        for (int i = 0; i < 20; i++)
        {
            double x = (i % 2 == 0) ? 200.0 : 204.0; // only 4px jitter
            ShakeResult res = detector.Update(hwnd: 101, windowX: x, timestampSec: i * 0.02, scale: 1.0);
            if (res.Triggered)
            {
                anyTriggered = true;
            }
        }

        Assert.False(anyTriggered);
    }

    [Fact]
    public void Update_SlowReversalsOutside06sWindow_DoNotTrigger()
    {
        var detector = new ShakeDetector(windowSec: 0.6, requiredReversals: 3, minCumulativeAmplitudePx: 90.0);
        double[] xs = { 200, 280, 200, 280, 200 };
        double t = 0.0;
        bool anyTriggered = false;

        foreach (double x in xs)
        {
            ShakeResult res = detector.Update(hwnd: 101, windowX: x, timestampSec: t, scale: 1.0);
            anyTriggered |= res.Triggered;
            t += 0.45; // each reversal is 0.45s apart -> never 3 within 0.6s
        }

        Assert.False(anyTriggered);
    }

    [Fact]
    public void Update_HighDpiScale_ScalesAmplitudeRequirement()
    {
        var detector = new ShakeDetector(windowSec: 0.6, requiredReversals: 3, minCumulativeAmplitudePx: 90.0);

        // At scale=2.0, required cumulative amplitude is 180px and min stroke is 24px.
        // 30px strokes x 4 = 120px < 180px -> should not trigger at 2.0 scale.
        double[] smallXs = { 200, 230, 200, 230, 200 };
        bool triggeredSmall = false;
        double t = 0.0;
        foreach (double x in smallXs)
        {
            triggeredSmall |= detector.Update(hwnd: 5, windowX: x, timestampSec: t, scale: 2.0).Triggered;
            t += 0.08;
        }

        Assert.False(triggeredSmall);
    }
}
