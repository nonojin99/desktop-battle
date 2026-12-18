using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Vfx;

/// <summary>
/// Reason why a trigger signal or direct VFX event was rejected by <see cref="VfxTriggerEngine"/>.
/// </summary>
public enum VfxRejectionReason
{
    None = 0,
    Disabled = 1,
    Suppressed = 2,
    NoMatchingRule = 3,
    RuleCooldown = 4,
    GlobalCooldown = 5,
    MaxConcurrencyReached = 6,
    ThresholdNotMet = 7
}

/// <summary>
/// Platform-agnostic trigger signal fed into <see cref="VfxTriggerEngine"/>.
/// </summary>
public sealed record TriggerSignal(
    VfxTriggerType Type,
    double TimestampSec,
    string? Source = null,
    string? HotkeyGesture = null,
    int? PresetSlot = null,
    string? EffectIdOverride = null,
    KeyChordMatch? KeyChord = null,
    SystemAlert? Alert = null,
    WindowTriggerEventKind WindowEvent = WindowTriggerEventKind.Unknown,
    PxRect? WindowRectPx = null,
    double BeatStrength = 0.0,
    PxPoint? CharacterAnchorPx = null,
    PxPoint? CursorPx = null,
    PxRect? ForegroundWindowRectPx = null,
    PxPoint? ScreenCenterPx = null,
    string? ReplaceGroupOverride = null,
    VfxPriority? PriorityOverride = null)
{
    public static TriggerSignal PresetHotkey(
        int presetSlot,
        double timestampSec,
        PxPoint characterAnchorPx,
        PxPoint? cursorPx = null,
        string? hotkeyGesture = null,
        string? effectIdOverride = null) =>
        new(
            Type: VfxTriggerType.Hotkey,
            TimestampSec: timestampSec,
            Source: "stage3.preset",
            HotkeyGesture: hotkeyGesture,
            PresetSlot: presetSlot,
            EffectIdOverride: effectIdOverride,
            CharacterAnchorPx: characterAnchorPx,
            CursorPx: cursorPx);

    public static TriggerSignal Hotkey(
        string keys,
        double timestampSec,
        PxPoint characterAnchorPx,
        PxPoint? cursorPx = null) =>
        new(
            Type: VfxTriggerType.Hotkey,
            TimestampSec: timestampSec,
            Source: "stage3.hotkey",
            HotkeyGesture: keys,
            CharacterAnchorPx: characterAnchorPx,
            CursorPx: cursorPx);

    public static TriggerSignal FromKeyChord(
        KeyChordMatch match,
        double timestampSec,
        PxPoint characterAnchorPx,
        PxRect? foregroundWindowRectPx = null) =>
        new(
            Type: VfxTriggerType.KeyChord,
            TimestampSec: timestampSec,
            Source: "stage3.keychord",
            KeyChord: match,
            CharacterAnchorPx: characterAnchorPx,
            ForegroundWindowRectPx: foregroundWindowRectPx);

    public static TriggerSignal FromSystemAlert(
        SystemAlert alert,
        double timestampSec,
        PxPoint characterAnchorPx) =>
        new(
            Type: VfxTriggerType.SystemAlert,
            TimestampSec: timestampSec,
            Source: "stage3.system",
            Alert: alert,
            CharacterAnchorPx: characterAnchorPx);

    public static TriggerSignal FromWindowDestroyed(
        PxRect windowRectPx,
        double timestampSec,
        PxPoint? characterAnchorPx = null) =>
        new(
            Type: VfxTriggerType.WindowEvent,
            TimestampSec: timestampSec,
            Source: "stage3.window",
            WindowEvent: WindowTriggerEventKind.Destroyed,
            WindowRectPx: windowRectPx,
            CharacterAnchorPx: characterAnchorPx);

    public static TriggerSignal FromAudioBeat(
        double beatStrength,
        double timestampSec,
        PxPoint characterAnchorPx) =>
        new(
            Type: VfxTriggerType.AudioBeat,
            TimestampSec: timestampSec,
            Source: "stage3.beat",
            BeatStrength: beatStrength,
            CharacterAnchorPx: characterAnchorPx);
}

/// <summary>
/// Evaluated VFX dispatch output produced by <see cref="VfxTriggerEngine"/> for WPF rendering &amp; audio playback.
/// </summary>
public sealed record VfxTriggerAction(
    VfxEvent Event,
    string? SfxKey,
    double SfxVolumeScale,
    CharacterIntent? CharacterPose,
    double PoseDurationSec,
    string RuleId);

/// <summary>
/// Tracks an active VFX instance inside <see cref="VfxTriggerEngine"/> for concurrency &amp; ReplaceGroup governance.
/// </summary>
public readonly record struct ActiveVfxEntry(
    string RuleId,
    VfxEvent Event,
    double StartedAtSec,
    double ExpiresAtSec);

/// <summary>
/// Pure .NET 8 Stage 3 VFX trigger evaluator, cooldown/concurrency governor, ReplaceGroup manager,
/// and SuppressionState gatekeeper.
/// </summary>
public sealed class VfxTriggerEngine
{
    private readonly List<VfxRuleDefinition> _rules = new();
    private readonly Dictionary<string, double> _lastRuleTriggerSec = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ActiveVfxEntry> _activeEffects = new();

    private VfxSettings _settings;
    private double _lastGlobalTriggerSec = double.NegativeInfinity;

    public VfxTriggerEngine(IEnumerable<VfxRuleDefinition> rules, VfxSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _settings = settings ?? new VfxSettings();
        _rules.AddRange(rules);
    }

    public VfxTriggerEngine(VfxRuleSet ruleSet, VfxSettings? settings = null)
        : this(ruleSet?.Rules ?? throw new ArgumentNullException(nameof(ruleSet)), settings)
    {
    }

    public IReadOnlyList<VfxRuleDefinition> Rules => _rules;

    public IReadOnlyList<ActiveVfxEntry> ActiveEffects => _activeEffects;

    public int ActiveCount => _activeEffects.Count;

    public double LastGlobalTriggerSec => _lastGlobalTriggerSec;

    public void UpdateSettings(VfxSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    public void ReloadRules(IEnumerable<VfxRuleDefinition> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules.Clear();
        _rules.AddRange(rules);
    }

    public void ResetState()
    {
        _lastRuleTriggerSec.Clear();
        _activeEffects.Clear();
        _lastGlobalTriggerSec = double.NegativeInfinity;
    }

    public void PruneExpired(double nowSec)
    {
        if (!double.IsFinite(nowSec))
        {
            return;
        }

        for (int i = _activeEffects.Count - 1; i >= 0; i--)
        {
            if (_activeEffects[i].ExpiresAtSec <= nowSec)
            {
                _activeEffects.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Evaluates a trigger signal against loaded rules, settings, suppression state, cooldowns, and concurrency caps.
    /// Returns null if rejected.
    /// </summary>
    public VfxTriggerAction? Evaluate(
        TriggerSignal signal,
        SuppressionState suppression = SuppressionState.Active,
        bool? reduceFlashingOverride = null)
    {
        TryEvaluate(signal, suppression, out VfxTriggerAction? action, out _, reduceFlashingOverride);
        return action;
    }

    /// <summary>
    /// Evaluates a trigger signal and reports the exact <see cref="VfxRejectionReason"/> when rejected.
    /// </summary>
    public bool TryEvaluate(
        TriggerSignal signal,
        SuppressionState suppression,
        out VfxTriggerAction? action,
        out VfxRejectionReason rejectionReason,
        bool? reduceFlashingOverride = null)
    {
        ArgumentNullException.ThrowIfNull(signal);
        action = null;
        rejectionReason = VfxRejectionReason.None;

        double now = signal.TimestampSec;
        if (!double.IsFinite(now))
        {
            rejectionReason = VfxRejectionReason.Disabled;
            return false;
        }

        PruneExpired(now);

        bool isStage5Source = string.Equals(signal.Source, "stage5", StringComparison.OrdinalIgnoreCase);
        bool isStage1Source = string.Equals(signal.Source, "stage1", StringComparison.OrdinalIgnoreCase);

        // 1. Suppression state gating (#8 §2.2).
        if (!IsAllowedBySuppression(suppression, isStage5Source, isStage1Source))
        {
            rejectionReason = VfxRejectionReason.Suppressed;
            return false;
        }

        // 2. Global & per-trigger-type settings toggles.
        if (!isStage5Source && !isStage1Source && !IsTriggerTypeEnabled(signal.Type))
        {
            rejectionReason = VfxRejectionReason.Disabled;
            return false;
        }

        // 3. Find matching rule (or resolve explicit preset override if no rule matched a preset slot).
        VfxRuleDefinition? rule = FindMatchingRule(signal, out bool thresholdFailed);
        if (rule is null)
        {
            if (signal.Type == VfxTriggerType.Hotkey && (signal.PresetSlot.HasValue || !string.IsNullOrWhiteSpace(signal.EffectIdOverride)))
            {
                rule = CreateAdHocPresetRule(signal);
            }
            else
            {
                rejectionReason = thresholdFailed
                    ? VfxRejectionReason.ThresholdNotMet
                    : VfxRejectionReason.NoMatchingRule;
                return false;
            }
        }

        // 4. Determine effect preset (supporting user-customized Preset1/2/3 effect overrides).
        string effectId = ResolveEffectId(signal, rule);
        VfxPresetDefinition preset = VfxPresetCatalog.GetOrFallback(effectId);

        VfxPriority priority = signal.PriorityOverride ?? rule.Priority;
        string? replaceGroup = signal.ReplaceGroupOverride ?? rule.ReplaceGroup ?? preset.DefaultReplaceGroup;

        bool isExplicitPresetHotkey = signal.Type == VfxTriggerType.Hotkey || signal.PresetSlot.HasValue;
        bool isCritical = priority == VfxPriority.Critical;
        bool hasActiveReplaceTarget = !string.IsNullOrEmpty(replaceGroup) && HasActiveReplaceGroup(replaceGroup);

        // #8 §4.6: Stage 5, Stage 1 movement, explicit Preset hotkeys, Critical priority,
        // and active ReplaceGroup replacements are exempt from the global cooldown.
        bool exemptFromGlobalCooldown =
            isStage5Source ||
            isStage1Source ||
            isExplicitPresetHotkey ||
            isCritical ||
            hasActiveReplaceTarget;

        // Stage 5 and Critical events also bypass per-rule cooldowns.
        bool exemptFromRuleCooldown = isStage5Source || isCritical;

        // 5. Per-rule cooldown check.
        if (!exemptFromRuleCooldown &&
            rule.CooldownSec > 0.0 &&
            _lastRuleTriggerSec.TryGetValue(rule.Id, out double lastRuleSec) &&
            (now - lastRuleSec) < rule.CooldownSec)
        {
            rejectionReason = VfxRejectionReason.RuleCooldown;
            return false;
        }

        // 6. Global cooldown check.
        double globalCooldownSec = ResolveEffectiveGlobalCooldownSec();
        if (!exemptFromGlobalCooldown &&
            globalCooldownSec > 0.0 &&
            (now - _lastGlobalTriggerSec) < globalCooldownSec)
        {
            rejectionReason = VfxRejectionReason.GlobalCooldown;
            return false;
        }

        // 7. Build VfxEvent with anchor resolution & WCAG-safe intensity capping.
        double baseIntensity = signal.Type == VfxTriggerType.AudioBeat
            ? Math.Clamp(signal.BeatStrength, 0.05, 1.0)
            : rule.Intensity;

        bool reduceFlashing = reduceFlashingOverride ?? _settings.ReduceFlashing;
        double effectiveIntensity = ComputeEffectiveIntensity(baseIntensity, preset.MaxFlashIntensity, reduceFlashing);

        (PxPoint originPx, PxPoint targetPx, PxRect? targetRectPx) = ResolveAnchor(signal, rule, preset);
        string source = !string.IsNullOrWhiteSpace(signal.Source) ? signal.Source : "stage3";

        var vfxEvent = new VfxEvent(
            Kind: preset.Kind,
            Source: source,
            OriginPx: originPx,
            TargetPx: targetPx,
            TargetRectPx: targetRectPx,
            AccentArgb: preset.AccentArgb,
            DurationSec: preset.DurationSec,
            ReplaceGroup: replaceGroup,
            Priority: priority,
            Intensity: effectiveIntensity,
            CustomEffectId: preset.EffectId);

        // 8. Concurrency & ReplaceGroup enforcement.
        if (!TryReserveConcurrencySlot(rule.Id, vfxEvent, now, isStage5Source))
        {
            rejectionReason = VfxRejectionReason.MaxConcurrencyReached;
            return false;
        }

        // 9. Commit cooldown timestamps.
        _lastRuleTriggerSec[rule.Id] = now;
        if (!exemptFromGlobalCooldown)
        {
            _lastGlobalTriggerSec = now;
        }

        string? sfxKey = !string.IsNullOrWhiteSpace(rule.SfxKey) ? rule.SfxKey : preset.PrimarySfxKey;
        // Keep AudioBeat silent unless a rule explicitly specifies an SFX key.
        if (signal.Type == VfxTriggerType.AudioBeat && string.IsNullOrWhiteSpace(rule.SfxKey))
        {
            sfxKey = null;
        }

        CharacterIntent? pose = rule.CharacterPose ?? preset.DefaultCharacterPose;
        double poseDuration = rule.PoseDurationSec > 0.0 ? rule.PoseDurationSec : preset.DefaultPoseDurationSec;
        if (!pose.HasValue)
        {
            poseDuration = 0.0;
        }

        action = new VfxTriggerAction(
            Event: vfxEvent,
            SfxKey: sfxKey,
            SfxVolumeScale: rule.SfxVolumeScale,
            CharacterPose: pose,
            PoseDurationSec: poseDuration,
            RuleId: rule.Id);

        return true;
    }

    /// <summary>
    /// Governs a direct <see cref="VfxEvent"/> (such as Stage 5 rapid slide highlights or Stage 1 movement VFX)
    /// through the same SuppressionState, ReplaceGroup, cooldown exemption, and concurrency governor.
    /// </summary>
    public bool TryAcceptDirectEvent(
        VfxEvent vfxEvent,
        double timestampSec,
        SuppressionState suppression,
        out VfxEvent? acceptedEvent,
        out VfxRejectionReason rejectionReason,
        bool? reduceFlashingOverride = null)
    {
        ArgumentNullException.ThrowIfNull(vfxEvent);
        acceptedEvent = null;
        rejectionReason = VfxRejectionReason.None;

        if (!double.IsFinite(timestampSec))
        {
            rejectionReason = VfxRejectionReason.Disabled;
            return false;
        }

        PruneExpired(timestampSec);

        bool isStage5 = string.Equals(vfxEvent.Source, "stage5", StringComparison.OrdinalIgnoreCase);
        bool isStage1 = string.Equals(vfxEvent.Source, "stage1", StringComparison.OrdinalIgnoreCase);

        if (!IsAllowedBySuppression(suppression, isStage5, isStage1))
        {
            rejectionReason = VfxRejectionReason.Suppressed;
            return false;
        }

        bool hasActiveReplace = !string.IsNullOrEmpty(vfxEvent.ReplaceGroup) &&
                                HasActiveReplaceGroup(vfxEvent.ReplaceGroup);

        bool exemptFromGlobalCooldown =
            isStage5 ||
            isStage1 ||
            vfxEvent.Priority == VfxPriority.Critical ||
            hasActiveReplace;

        double globalCooldownSec = ResolveEffectiveGlobalCooldownSec();
        if (!exemptFromGlobalCooldown &&
            globalCooldownSec > 0.0 &&
            (timestampSec - _lastGlobalTriggerSec) < globalCooldownSec)
        {
            rejectionReason = VfxRejectionReason.GlobalCooldown;
            return false;
        }

        bool reduceFlashing = reduceFlashingOverride ?? _settings.ReduceFlashing;
        double maxFlash = VfxPresetCatalog.TryGet(vfxEvent.CustomEffectId, out VfxPresetDefinition preset)
            ? preset.MaxFlashIntensity
            : VfxPresetCatalog.WcagMaxFlashIntensity;

        double adjustedIntensity = ComputeEffectiveIntensity(vfxEvent.Intensity, maxFlash, reduceFlashing);
        VfxEvent effectiveEvent = Math.Abs(adjustedIntensity - vfxEvent.Intensity) > 1e-6
            ? vfxEvent with { Intensity = adjustedIntensity }
            : vfxEvent;

        string ruleKey = !string.IsNullOrWhiteSpace(vfxEvent.CustomEffectId)
            ? vfxEvent.CustomEffectId
            : $"direct.{vfxEvent.Source}.{vfxEvent.Kind}";

        if (!TryReserveConcurrencySlot(ruleKey, effectiveEvent, timestampSec, isStage5))
        {
            rejectionReason = VfxRejectionReason.MaxConcurrencyReached;
            return false;
        }

        if (!exemptFromGlobalCooldown)
        {
            _lastGlobalTriggerSec = timestampSec;
        }

        acceptedEvent = effectiveEvent;
        return true;
    }

    private static bool IsAllowedBySuppression(SuppressionState suppression, bool isStage5, bool isStage1) => suppression switch
    {
        SuppressionState.Active => true,
        SuppressionState.PresentationPresenter => isStage5 || isStage1,
        SuppressionState.PresentationGhost => false,
        SuppressionState.MonitorHidden => false,
        SuppressionState.Dormant => false,
        _ => false
    };

    private bool IsTriggerTypeEnabled(VfxTriggerType type)
    {
        if (!_settings.Enabled)
        {
            return false;
        }

        return type switch
        {
            VfxTriggerType.Hotkey => true,
            VfxTriggerType.KeyChord => _settings.EnableKeyChordHook && _settings.KeyboardTriggersEnabled,
            VfxTriggerType.WindowEvent => _settings.EnableWindowCloseVfx,
            VfxTriggerType.SystemAlert => _settings.EnableSystemAlertVfx,
            VfxTriggerType.AudioBeat => _settings.EnableAudioBeatVfx || _settings.WasapiBeatEnabled,
            _ => false
        };
    }

    private VfxRuleDefinition? FindMatchingRule(TriggerSignal signal, out bool thresholdFailed)
    {
        thresholdFailed = false;

        for (int i = 0; i < _rules.Count; i++)
        {
            VfxRuleDefinition rule = _rules[i];
            if (rule.When.Type != signal.Type)
            {
                continue;
            }

            // AudioBeat rules in vfx_rules.default.json ship with enabled=false because
            // audio beat VFX is opt-in via VfxSettings.EnableAudioBeatVfx / WasapiBeatEnabled.
            if (!rule.Enabled && signal.Type != VfxTriggerType.AudioBeat)
            {
                continue;
            }

            switch (signal.Type)
            {
                case VfxTriggerType.Hotkey:
                    if (signal.PresetSlot.HasValue && rule.When.PresetSlot == signal.PresetSlot)
                    {
                        return rule;
                    }

                    if (!string.IsNullOrWhiteSpace(signal.HotkeyGesture) &&
                        !string.IsNullOrWhiteSpace(rule.When.Keys) &&
                        string.Equals(rule.When.Keys, signal.HotkeyGesture.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        return rule;
                    }
                    break;

                case VfxTriggerType.KeyChord:
                    if (signal.KeyChord.HasValue)
                    {
                        KeyChordMatch match = signal.KeyChord.Value;
                        if (string.Equals(rule.Id, match.RuleId, StringComparison.OrdinalIgnoreCase))
                        {
                            return rule;
                        }

                        if (rule.When.ParsedChord.HasValue && rule.When.ParsedChord.Value.Equals(match.Chord))
                        {
                            return rule;
                        }
                    }
                    break;

                case VfxTriggerType.SystemAlert:
                    if (signal.Alert.HasValue && rule.When.Alert == signal.Alert)
                    {
                        return rule;
                    }
                    break;

                case VfxTriggerType.WindowEvent:
                    if (rule.When.WindowEvent == signal.WindowEvent)
                    {
                        double area = signal.WindowRectPx?.Area ?? 0.0;
                        if (rule.When.MinAreaPx > 0.0 && area < rule.When.MinAreaPx)
                        {
                            thresholdFailed = true;
                            continue;
                        }

                        return rule;
                    }
                    break;

                case VfxTriggerType.AudioBeat:
                    if (signal.BeatStrength < rule.When.MinStrength)
                    {
                        thresholdFailed = true;
                        continue;
                    }

                    return rule;
            }
        }

        return null;
    }

    private VfxRuleDefinition CreateAdHocPresetRule(TriggerSignal signal)
    {
        string effectId = ResolvePresetSlotEffect(signal.PresetSlot, signal.EffectIdOverride);
        VfxPresetDefinition preset = VfxPresetCatalog.GetOrFallback(effectId);
        int slot = signal.PresetSlot ?? 0;

        return new VfxRuleDefinition(
            Id: slot > 0 ? $"preset_{slot}" : $"preset_{preset.EffectId}",
            Enabled: true,
            When: new VfxTriggerCondition(VfxTriggerType.Hotkey, Keys: signal.HotkeyGesture, PresetSlot: signal.PresetSlot),
            EffectId: preset.EffectId,
            Anchor: preset.Kind == VfxKind.ThunderSpear ? VfxAnchorKind.Cursor : VfxAnchorKind.Character,
            Priority: preset.DefaultPriority,
            SfxKey: preset.PrimarySfxKey,
            SfxVolumeScale: preset.DefaultSfxVolumeScale,
            CooldownSec: 0.0,
            ReplaceGroup: preset.DefaultReplaceGroup,
            CharacterPose: preset.DefaultCharacterPose,
            PoseDurationSec: preset.DefaultPoseDurationSec,
            Intensity: 1.0);
    }

    private string ResolveEffectId(TriggerSignal signal, VfxRuleDefinition rule)
    {
        if (!string.IsNullOrWhiteSpace(signal.EffectIdOverride))
        {
            return signal.EffectIdOverride.Trim();
        }

        if (signal.Type == VfxTriggerType.Hotkey)
        {
            int? slot = signal.PresetSlot ?? rule.When.PresetSlot;
            if (slot.HasValue)
            {
                string configured = slot.Value switch
                {
                    1 => _settings.Preset1Effect,
                    2 => _settings.Preset2Effect,
                    3 => _settings.Preset3Effect,
                    _ => rule.EffectId
                };

                if (!string.IsNullOrWhiteSpace(configured))
                {
                    return configured.Trim();
                }
            }
        }

        return rule.EffectId;
    }

    private string ResolvePresetSlotEffect(int? slot, string? effectOverride)
    {
        if (!string.IsNullOrWhiteSpace(effectOverride))
        {
            return effectOverride.Trim();
        }

        return slot switch
        {
            1 => _settings.Preset1Effect,
            2 => _settings.Preset2Effect,
            3 => _settings.Preset3Effect,
            _ => "dbz.kamehameha"
        };
    }

    private double ResolveEffectiveGlobalCooldownSec()
    {
        double primary = double.IsFinite(_settings.GlobalCooldownSeconds)
            ? Math.Max(0.0, _settings.GlobalCooldownSeconds)
            : 1.2;

        // Backward compatibility: if caller explicitly customized legacy GlobalCooldownSec
        // while leaving GlobalCooldownSeconds at its default (1.2), honor GlobalCooldownSec.
        if (Math.Abs(primary - 1.2) < 1e-6 &&
            double.IsFinite(_settings.GlobalCooldownSec) &&
            Math.Abs(_settings.GlobalCooldownSec - 1.2) >= 1e-6)
        {
            return Math.Max(0.0, _settings.GlobalCooldownSec);
        }

        return primary;
    }

    private double ComputeEffectiveIntensity(double baseIntensity, double presetFlashCap, bool reduceFlashing)
    {
        double scale = double.IsFinite(_settings.IntensityScale)
            ? Math.Clamp(_settings.IntensityScale, 0.1, 2.0)
            : 1.0;

        double intensity = Math.Clamp(baseIntensity * scale, 0.05, 1.0);
        if (reduceFlashing)
        {
            double cap = Math.Min(Math.Clamp(presetFlashCap, 0.1, VfxPresetCatalog.WcagMaxFlashIntensity), VfxPresetCatalog.WcagMaxFlashIntensity);
            intensity = Math.Min(intensity, cap);
        }

        return intensity;
    }

    private static (PxPoint Origin, PxPoint Target, PxRect? TargetRect) ResolveAnchor(
        TriggerSignal signal,
        VfxRuleDefinition rule,
        VfxPresetDefinition preset)
    {
        PxPoint characterPx = signal.CharacterAnchorPx ?? PxPoint.Zero;
        PxPoint cursorPx = signal.CursorPx ?? characterPx;

        switch (rule.Anchor)
        {
            case VfxAnchorKind.Cursor:
                if (preset.Kind == VfxKind.ThunderSpear && signal.CharacterAnchorPx.HasValue && signal.CursorPx.HasValue)
                {
                    return (characterPx, cursorPx, null);
                }

                return (cursorPx, cursorPx, null);

            case VfxAnchorKind.ForegroundWindowTop:
                if (signal.ForegroundWindowRectPx is { IsEmpty: false } fgRect)
                {
                    var topCenter = new PxPoint(fgRect.Center.X, fgRect.Top);
                    return (topCenter, topCenter, fgRect);
                }

                return (characterPx, characterPx, null);

            case VfxAnchorKind.Window:
                if (signal.WindowRectPx is { IsEmpty: false } winRect)
                {
                    return (winRect.Center, winRect.Center, winRect);
                }

                return (characterPx, characterPx, null);

            case VfxAnchorKind.ScreenCenter:
                PxPoint center = signal.ScreenCenterPx ?? characterPx;
                return (center, center, null);

            case VfxAnchorKind.Character:
            default:
                if (preset.Kind is VfxKind.Kamehameha or VfxKind.Beam)
                {
                    PxPoint beamTarget = signal.CursorPx ?? new PxPoint(characterPx.X + 360.0, characterPx.Y);
                    return (characterPx, beamTarget, null);
                }

                return (characterPx, characterPx, null);
        }
    }

    private bool HasActiveReplaceGroup(string replaceGroup)
    {
        for (int i = 0; i < _activeEffects.Count; i++)
        {
            if (string.Equals(_activeEffects[i].Event.ReplaceGroup, replaceGroup, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private bool TryReserveConcurrencySlot(string ruleId, VfxEvent incoming, double now, bool isStage5)
    {
        // Replace any existing active effect in the same ReplaceGroup first.
        if (!string.IsNullOrEmpty(incoming.ReplaceGroup))
        {
            for (int i = _activeEffects.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_activeEffects[i].Event.ReplaceGroup, incoming.ReplaceGroup, StringComparison.OrdinalIgnoreCase))
                {
                    _activeEffects.RemoveAt(i);
                }
            }
        }

        int maxConcurrent = Math.Max(1, _settings.MaxConcurrentEffects);
        if (_activeEffects.Count >= maxConcurrent)
        {
            // Evict the oldest lowest-priority active effect if incoming has strictly higher priority
            // (or is Critical / Stage 5).
            int evictIdx = -1;
            VfxPriority lowestPriority = VfxPriority.Critical;
            double oldestStart = double.PositiveInfinity;

            for (int i = 0; i < _activeEffects.Count; i++)
            {
                ActiveVfxEntry entry = _activeEffects[i];
                if (entry.Event.Priority < lowestPriority ||
                    (entry.Event.Priority == lowestPriority && entry.StartedAtSec < oldestStart))
                {
                    lowestPriority = entry.Event.Priority;
                    oldestStart = entry.StartedAtSec;
                    evictIdx = i;
                }
            }

            bool canEvict = evictIdx >= 0 &&
                            (incoming.Priority > lowestPriority ||
                             incoming.Priority == VfxPriority.Critical ||
                             isStage5);

            if (!canEvict)
            {
                return false;
            }

            _activeEffects.RemoveAt(evictIdx);
        }

        double duration = double.IsFinite(incoming.DurationSec) ? Math.Clamp(incoming.DurationSec, 0.05, 10.0) : 0.8;
        _activeEffects.Add(new ActiveVfxEntry(ruleId, incoming, now, now + duration));
        return true;
    }
}
