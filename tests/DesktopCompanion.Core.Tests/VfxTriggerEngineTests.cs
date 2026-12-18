using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Vfx;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class VfxTriggerEngineTests
{
    private static VfxTriggerEngine CreateDefaultEngine(VfxSettings? settings = null) =>
        new(VfxRuleLoader.CreateBuiltInDefaults(), settings ?? new VfxSettings());

    [Fact]
    public void PerRuleCooldown_BlocksRepeatUntilElapsedEvenAfterGlobalCooldown()
    {
        var settings = new VfxSettings { GlobalCooldownSeconds = 1.2 };
        VfxTriggerEngine engine = CreateDefaultEngine(settings);
        KeyChordSpec.TryParse("Ctrl+S", out KeyChordSpec saveSpec);

        var anchor = new PxPoint(400, 300);
        var fgRect = PxRect.FromXYWH(100, 100, 800, 600);

        // First Ctrl+S at t=1.0 succeeds (save_sparkle has 3.0s per-rule cooldown).
        var firstSignal = TriggerSignal.FromKeyChord(new KeyChordMatch("save_sparkle", saveSpec, 1, 1.0), 1.0, anchor, fgRect);
        Assert.True(engine.TryEvaluate(firstSignal, SuppressionState.Active, out VfxTriggerAction? firstAction, out VfxRejectionReason r1));
        Assert.NotNull(firstAction);
        Assert.Equal(VfxRejectionReason.None, r1);
        Assert.Equal("save_sparkle", firstAction!.RuleId);
        Assert.Equal(VfxKind.SaveFlash, firstAction.Event.Kind);
        Assert.Equal("sfx_dbz_clash.wav", firstAction.SfxKey);

        // At t=2.5 (global cooldown 1.2s elapsed, per-rule cooldown 3.0s NOT elapsed) -> rejected with RuleCooldown.
        var secondSignal = TriggerSignal.FromKeyChord(new KeyChordMatch("save_sparkle", saveSpec, 1, 2.5), 2.5, anchor, fgRect);
        Assert.False(engine.TryEvaluate(secondSignal, SuppressionState.Active, out _, out VfxRejectionReason r2));
        Assert.Equal(VfxRejectionReason.RuleCooldown, r2);

        // At t=4.1 (per-rule cooldown 3.0s elapsed) -> succeeds.
        var thirdSignal = TriggerSignal.FromKeyChord(new KeyChordMatch("save_sparkle", saveSpec, 1, 4.1), 4.1, anchor, fgRect);
        Assert.True(engine.TryEvaluate(thirdSignal, SuppressionState.Active, out VfxTriggerAction? thirdAction, out _));
        Assert.NotNull(thirdAction);
    }

    [Fact]
    public void GlobalCooldown_ThrottlesDistinctAmbientRulesUntilElapsed()
    {
        var settings = new VfxSettings { GlobalCooldownSeconds = 1.2 };
        VfxTriggerEngine engine = CreateDefaultEngine(settings);
        KeyChordSpec.TryParse("Ctrl+S", out KeyChordSpec saveSpec);
        var anchor = new PxPoint(300, 300);

        // Trigger save_sparkle at t=1.0.
        Assert.NotNull(engine.Evaluate(TriggerSignal.FromKeyChord(new KeyChordMatch("save_sparkle", saveSpec, 1, 1.0), 1.0, anchor)));

        // Window destroyed 0.5s later is blocked by global cooldown.
        var bigWin = PxRect.FromXYWH(0, 0, 800, 600);
        Assert.False(engine.TryEvaluate(TriggerSignal.FromWindowDestroyed(bigWin, 1.5, anchor), SuppressionState.Active, out _, out VfxRejectionReason reason));
        Assert.Equal(VfxRejectionReason.GlobalCooldown, reason);

        // Window destroyed at t=2.3 (> 1.2s later) succeeds.
        Assert.True(engine.TryEvaluate(TriggerSignal.FromWindowDestroyed(bigWin, 2.3, anchor), SuppressionState.Active, out VfxTriggerAction? winAction, out _));
        Assert.NotNull(winAction);
        Assert.Equal("window_close_steam", winAction!.RuleId);
        Assert.Equal(VfxKind.WindowVanish, winAction.Event.Kind);
    }

    [Fact]
    public void PresetHotkeysAndStage5_AreExemptFromGlobalCooldown()
    {
        var settings = new VfxSettings { GlobalCooldownSeconds = 1.2, MaxConcurrentEffects = 4 };
        VfxTriggerEngine engine = CreateDefaultEngine(settings);
        KeyChordSpec.TryParse("Ctrl+S", out KeyChordSpec saveSpec);
        var anchor = new PxPoint(500, 400);
        var cursor = new PxPoint(900, 350);

        // Trigger key chord at t=1.0 (starts 1.2s global cooldown).
        Assert.NotNull(engine.Evaluate(TriggerSignal.FromKeyChord(new KeyChordMatch("save_sparkle", saveSpec, 1, 1.0), 1.0, anchor)));

        // Explicit Preset 1 hotkey 0.2s later MUST bypass global cooldown.
        VfxTriggerAction? p1 = engine.Evaluate(TriggerSignal.PresetHotkey(1, 1.2, anchor, cursor));
        Assert.NotNull(p1);
        Assert.Equal(VfxKind.ThunderSpear, p1!.Event.Kind);
        Assert.Equal(anchor, p1.Event.OriginPx);
        Assert.Equal(cursor, p1.Event.TargetPx);

        // Explicit Preset 2 hotkey 0.1s later MUST also bypass global cooldown.
        VfxTriggerAction? p2 = engine.Evaluate(TriggerSignal.PresetHotkey(2, 1.3, anchor, cursor));
        Assert.NotNull(p2);
        Assert.Equal(VfxKind.Kamehameha, p2!.Event.Kind);
        Assert.Equal(CharacterIntent.Beam, p2.CharacterPose);

        // Stage 5 rapid slide transitions (3 highlights within 0.6s) bypass global cooldown & replace via ReplaceGroup.
        var slide1 = VfxEvent.HighlightPulse(PxRect.FromXYWH(10, 10, 500, 400), source: "stage5");
        var slide2 = VfxEvent.HighlightPulse(PxRect.FromXYWH(20, 20, 500, 400), source: "stage5");
        var slide3 = VfxEvent.HighlightPulse(PxRect.FromXYWH(30, 30, 500, 400), source: "stage5");

        Assert.True(engine.TryAcceptDirectEvent(slide1, 1.4, SuppressionState.Active, out _, out _));
        Assert.True(engine.TryAcceptDirectEvent(slide2, 1.6, SuppressionState.Active, out _, out _));
        Assert.True(engine.TryAcceptDirectEvent(slide3, 1.8, SuppressionState.Active, out _, out _));
    }

    [Fact]
    public void MaxConcurrencyAndReplaceGroup_EnforceCapAndReplaceInPlace()
    {
        var rules = new List<VfxRuleDefinition>
        {
            new("r1", true, new VfxTriggerCondition(VfxTriggerType.Hotkey, PresetSlot: 1), "aot.thunder_spear", Priority: VfxPriority.Cinematic, ReplaceGroup: "g1"),
            new("r2", true, new VfxTriggerCondition(VfxTriggerType.Hotkey, PresetSlot: 2), "dbz.kamehameha", Priority: VfxPriority.Cinematic, ReplaceGroup: "g2"),
            new("r3", true, new VfxTriggerCondition(VfxTriggerType.Hotkey, PresetSlot: 3), "aot.levi_slash_combo", Priority: VfxPriority.Cinematic, ReplaceGroup: "g3"),
            new("r4", true, new VfxTriggerCondition(VfxTriggerType.Hotkey, Keys: "Ctrl+Alt+4"), "dbz.ssj_transform", Priority: VfxPriority.Cinematic, ReplaceGroup: "g4"),
            new("r5", true, new VfxTriggerCondition(VfxTriggerType.Hotkey, Keys: "Ctrl+Alt+5"), "core.power_burst", Priority: VfxPriority.Cinematic, ReplaceGroup: "g5")
        };

        var settings = new VfxSettings
        {
            GlobalCooldownSeconds = 0.0,
            MaxConcurrentEffects = 4
        };

        var engine = new VfxTriggerEngine(rules, settings);
        var anchor = new PxPoint(200, 200);

        // Fill all 4 concurrency slots at t=1.0..1.3 (all durations >= 1.25s).
        Assert.NotNull(engine.Evaluate(TriggerSignal.PresetHotkey(1, 1.0, anchor)));
        Assert.NotNull(engine.Evaluate(TriggerSignal.PresetHotkey(2, 1.1, anchor)));
        Assert.NotNull(engine.Evaluate(TriggerSignal.PresetHotkey(3, 1.2, anchor)));
        Assert.NotNull(engine.Evaluate(TriggerSignal.Hotkey("Ctrl+Alt+4", 1.3, anchor)));
        Assert.Equal(4, engine.ActiveCount);

        // 5th distinct cinematic effect at t=1.4 must be rejected due to MaxConcurrencyReached.
        Assert.False(engine.TryEvaluate(TriggerSignal.Hotkey("Ctrl+Alt+5", 1.4, anchor), SuppressionState.Active, out _, out VfxRejectionReason reason));
        Assert.Equal(VfxRejectionReason.MaxConcurrencyReached, reason);
        Assert.Equal(4, engine.ActiveCount);

        // Re-triggering group "g2" replaces the existing active g2 effect in-place while staying at ActiveCount == 4.
        Assert.True(engine.TryEvaluate(TriggerSignal.PresetHotkey(2, 1.45, anchor), SuppressionState.Active, out VfxTriggerAction? replaced, out _));
        Assert.NotNull(replaced);
        Assert.Equal(4, engine.ActiveCount);

        // After active effects expire (t=5.0), new effect succeeds cleanly.
        Assert.True(engine.TryEvaluate(TriggerSignal.Hotkey("Ctrl+Alt+5", 5.0, anchor), SuppressionState.Active, out _, out _));
        Assert.Equal(1, engine.ActiveCount);
    }

    [Fact]
    public void SuppressionStates_GateVfxAccordingToContract()
    {
        var settings = new VfxSettings { EnableAudioBeatVfx = true, GlobalCooldownSeconds = 0.0 };
        VfxTriggerEngine engine = CreateDefaultEngine(settings);
        var anchor = new PxPoint(300, 300);

        VfxEvent stage5Highlight = VfxEvent.HighlightPulse(PxRect.FromXYWH(0, 0, 500, 400), source: "stage5");
        VfxEvent stage1Teleport = VfxEvent.TeleportBurst(anchor, anchor, source: "stage1");

        // Dormant, MonitorHidden, and PresentationGhost block everything.
        SuppressionState[] fullBlockStates =
        {
            SuppressionState.Dormant,
            SuppressionState.MonitorHidden,
            SuppressionState.PresentationGhost
        };

        foreach (SuppressionState blocked in fullBlockStates)
        {
            Assert.False(engine.TryEvaluate(TriggerSignal.PresetHotkey(1, 1.0, anchor), blocked, out _, out VfxRejectionReason rPreset));
            Assert.Equal(VfxRejectionReason.Suppressed, rPreset);

            Assert.False(engine.TryEvaluate(TriggerSignal.FromAudioBeat(0.9, 1.0, anchor), blocked, out _, out VfxRejectionReason rBeat));
            Assert.Equal(VfxRejectionReason.Suppressed, rBeat);

            Assert.False(engine.TryAcceptDirectEvent(stage5Highlight, 1.0, blocked, out _, out VfxRejectionReason rS5));
            Assert.Equal(VfxRejectionReason.Suppressed, rS5);
        }

        // PresentationPresenter blocks ambient/keychord/preset/audioBeat VFX,
        // but ALLOWS stage5 highlights and stage1 character movement VFX.
        Assert.False(engine.TryEvaluate(TriggerSignal.PresetHotkey(1, 2.0, anchor), SuppressionState.PresentationPresenter, out _, out VfxRejectionReason presPreset));
        Assert.Equal(VfxRejectionReason.Suppressed, presPreset);

        Assert.False(engine.TryEvaluate(TriggerSignal.FromAudioBeat(0.95, 2.0, anchor), SuppressionState.PresentationPresenter, out _, out VfxRejectionReason presBeat));
        Assert.Equal(VfxRejectionReason.Suppressed, presBeat);

        Assert.True(engine.TryAcceptDirectEvent(stage5Highlight, 2.0, SuppressionState.PresentationPresenter, out VfxEvent? acceptedS5, out _));
        Assert.NotNull(acceptedS5);

        Assert.True(engine.TryAcceptDirectEvent(stage1Teleport, 2.1, SuppressionState.PresentationPresenter, out VfxEvent? acceptedS1, out _));
        Assert.NotNull(acceptedS1);
    }

    [Fact]
    public void WindowAreaThreshold_AudioBeatOptIn_AndWcagReduceFlashing_AreEnforced()
    {
        var anchor = new PxPoint(300, 300);

        // AudioBeat is opt-in (disabled by default).
        VfxTriggerEngine defaultEngine = CreateDefaultEngine(new VfxSettings());
        Assert.False(defaultEngine.TryEvaluate(TriggerSignal.FromAudioBeat(0.9, 1.0, anchor), SuppressionState.Active, out _, out VfxRejectionReason beatDisabled));
        Assert.Equal(VfxRejectionReason.Disabled, beatDisabled);

        // When enabled, AudioBeat respects minStrength (0.6) and stays silent unless SFX configured.
        VfxTriggerEngine beatEngine = CreateDefaultEngine(new VfxSettings { EnableAudioBeatVfx = true, ReduceFlashing = true });
        Assert.False(beatEngine.TryEvaluate(TriggerSignal.FromAudioBeat(0.4, 1.0, anchor), SuppressionState.Active, out _, out VfxRejectionReason weakBeat));
        Assert.Equal(VfxRejectionReason.ThresholdNotMet, weakBeat);

        Assert.True(beatEngine.TryEvaluate(TriggerSignal.FromAudioBeat(0.85, 1.0, anchor), SuppressionState.Active, out VfxTriggerAction? beatAction, out _));
        Assert.NotNull(beatAction);
        Assert.Equal(VfxKind.BeatPulse, beatAction!.Event.Kind);
        Assert.Null(beatAction.SfxKey);
        Assert.True(beatAction.Event.Intensity <= VfxPresetCatalog.WcagMaxFlashIntensity);

        // Window destroy below 200,000 px^2 is rejected.
        var tinyPopup = PxRect.FromXYWH(0, 0, 200, 100); // 20,000 px^2
        Assert.False(beatEngine.TryEvaluate(TriggerSignal.FromWindowDestroyed(tinyPopup, 5.0, anchor), SuppressionState.Active, out _, out VfxRejectionReason tinyReason));
        Assert.Equal(VfxRejectionReason.ThresholdNotMet, tinyReason);

        // ReduceFlashing caps cinematic flash intensity to WCAG limit (<= 0.35).
        VfxTriggerAction? cappedPreset = beatEngine.Evaluate(TriggerSignal.PresetHotkey(2, 6.0, anchor));
        Assert.NotNull(cappedPreset);
        Assert.InRange(cappedPreset!.Event.Intensity, 0.05, VfxPresetCatalog.WcagMaxFlashIntensity);
    }
}
