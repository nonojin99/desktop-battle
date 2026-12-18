using DesktopCompanion.Core.Vfx;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class KeyChordTrackerTests
{
    private const int VkS = 'S';
    private const int VkZ = 'Z';

    [Fact]
    public void SingleChord_CtrlS_MatchesImmediatelyAndRequiresExactModifiers()
    {
        var tracker = new KeyChordTracker();
        Assert.True(tracker.TryAddRule("save_sparkle", "Ctrl+S"));

        // Wrong modifiers must not match.
        Assert.False(tracker.TryProcess(new KeyPressSample(VkS, Ctrl: true, Alt: false, Shift: true, TimestampSec: 1.0), out _));
        Assert.False(tracker.TryProcess(new KeyPressSample(VkS, Ctrl: false, Alt: true, Shift: false, TimestampSec: 1.2), out _));

        // Exact Ctrl+S matches immediately.
        Assert.True(tracker.TryProcess(new KeyPressSample(VkS, Ctrl: true, Alt: false, Shift: false, TimestampSec: 1.5), out KeyChordMatch match));
        Assert.Equal("save_sparkle", match.RuleId);
        Assert.Equal(1, match.PressCount);
        Assert.Equal(1.5, match.TimestampSec, precision: 4);
    }

    [Fact]
    public void RepeatedChord_CtrlZFiveTimesWithinWindow_TriggersOnFifthAndResets()
    {
        var tracker = new KeyChordTracker();
        Assert.True(tracker.TryAddRule("undo_spam", "Ctrl+Z", repeatCount: 5, withinSec: 2.5));

        double[] times = { 1.0, 1.4, 1.8, 2.2 };
        foreach (double t in times)
        {
            Assert.False(tracker.TryProcess(new KeyPressSample(VkZ, Ctrl: true, Alt: false, Shift: false, TimestampSec: t), out _));
        }

        // 5th press at t=2.6 (span = 1.6s <= 2.5s) triggers.
        Assert.True(tracker.TryProcess(new KeyPressSample(VkZ, Ctrl: true, Alt: false, Shift: false, TimestampSec: 2.6), out KeyChordMatch match));
        Assert.Equal("undo_spam", match.RuleId);
        Assert.Equal(5, match.PressCount);
        Assert.Equal(2.6, match.TimestampSec, precision: 4);

        // Buffer was reset: 6th press at t=2.9 must NOT immediately re-trigger.
        Assert.False(tracker.TryProcess(new KeyPressSample(VkZ, Ctrl: true, Alt: false, Shift: false, TimestampSec: 2.9), out _));
    }

    [Fact]
    public void RepeatedChord_SlowCtrlZOutsideWindow_DoesNotTrigger()
    {
        var tracker = new KeyChordTracker();
        Assert.True(tracker.TryAddRule("undo_spam", "Ctrl+Z", repeatCount: 5, withinSec: 2.5));

        // Presses spaced 0.8s apart: 5th press is at t=3.2s; only presses at 0.8, 1.6, 2.4, 3.2 (4 presses) fall inside [0.7, 3.2].
        for (int i = 0; i < 6; i++)
        {
            double t = i * 0.8;
            Assert.False(tracker.TryProcess(new KeyPressSample(VkZ, Ctrl: true, Alt: false, Shift: false, TimestampSec: t), out _));
        }
    }

    [Fact]
    public void AutoRepeatFlood_BelowMinDebounce_IsSuppressed()
    {
        var tracker = new KeyChordTracker(minInterPressDebounceSec: 0.045);
        Assert.True(tracker.TryAddRule("undo_spam", "Ctrl+Z", repeatCount: 5, withinSec: 2.5));

        // Simulate holding Ctrl+Z down: OS fires WM_KEYDOWN every 30ms.
        for (int i = 0; i < 15; i++)
        {
            double t = 1.0 + (i * 0.030);
            Assert.False(tracker.TryProcess(new KeyPressSample(VkZ, Ctrl: true, Alt: false, Shift: false, TimestampSec: t), out _));
        }
    }

    [Fact]
    public void EscapeAndBareTypingAndImeKeys_AreStrictlyBlocked()
    {
        var tracker = new KeyChordTracker(requireCtrlOrAlt: true);
        Assert.True(tracker.TryAddRule("save_sparkle", "Ctrl+S"));

        // Escape cannot even be registered, with or without modifiers.
        Assert.False(tracker.TryAddRule("bad_esc1", "Esc"));
        Assert.False(tracker.TryAddRule("bad_esc2", "Escape"));
        Assert.False(tracker.TryAddRule("bad_esc3", "Ctrl+Esc"));
        Assert.False(tracker.TryAddRule("bad_esc4", "Alt+Escape"));

        // Bare typing keys cannot be registered when requireCtrlOrAlt is true.
        Assert.False(tracker.TryAddRule("bad_bare_s", "S"));
        Assert.False(tracker.TryAddRule("bad_shift_s", "Shift+S"));

        // Feeding Escape, bare typing, IME sentinels, modifier-only, and injected keys produces zero matches.
        var blockedSamples = new[]
        {
            new KeyPressSample(VirtualKeys.VkEscape, Ctrl: false, Alt: false, Shift: false, TimestampSec: 1.0),
            new KeyPressSample(VirtualKeys.VkEscape, Ctrl: true, Alt: false, Shift: false, TimestampSec: 1.2),
            new KeyPressSample(VkS, Ctrl: false, Alt: false, Shift: false, TimestampSec: 1.4),
            new KeyPressSample(VkS, Ctrl: false, Alt: false, Shift: true, TimestampSec: 1.6),
            new KeyPressSample(VirtualKeys.VkProcessKey, Ctrl: true, Alt: false, Shift: false, TimestampSec: 1.8),
            new KeyPressSample(VirtualKeys.VkHangul, Ctrl: true, Alt: false, Shift: false, TimestampSec: 2.0),
            new KeyPressSample(VirtualKeys.VkHanja, Ctrl: true, Alt: false, Shift: false, TimestampSec: 2.2),
            new KeyPressSample(VirtualKeys.VkPacket, Ctrl: true, Alt: false, Shift: false, TimestampSec: 2.4),
            new KeyPressSample(VirtualKeys.VkLControl, Ctrl: true, Alt: false, Shift: false, TimestampSec: 2.6),
            new KeyPressSample(VkS, Ctrl: true, Alt: false, Shift: false, TimestampSec: 2.8, IsInjected: true)
        };

        foreach (KeyPressSample sample in blockedSamples)
        {
            Assert.False(tracker.TryProcess(sample, out _));
        }

        // Even with requireCtrlOrAlt = false, Escape remains hard-blocked.
        var permissiveTracker = new KeyChordTracker(requireCtrlOrAlt: false);
        Assert.False(permissiveTracker.TryAddRule("still_blocked", "Esc"));
        Assert.False(permissiveTracker.TryProcess(new KeyPressSample(VirtualKeys.VkEscape, false, false, false, 3.0), out _));
    }

    [Fact]
    public void TryProcess_PerformsZeroHeapAllocations()
    {
        var tracker = new KeyChordTracker(VfxRuleLoader.CreateBuiltInDefaults().Rules);

        // Warm up JIT
        tracker.TryProcess(new KeyPressSample(VkS, true, false, false, 0.5), out _);
        tracker.TryProcess(new KeyPressSample(VkZ, true, false, false, 0.8), out _);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++)
        {
            tracker.TryProcess(new KeyPressSample(VkZ, true, false, false, 2.0 + (i * 0.1)), out _);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0L, after - before);
    }
}
