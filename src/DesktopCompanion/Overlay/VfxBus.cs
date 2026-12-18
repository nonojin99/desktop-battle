using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Overlay;

/// <summary>
/// Central visual effects bus dispatching VfxEvents to per-monitor FxLayerWindows.
/// Enforces global cooldown and concurrency budgets while exempting Stage 5 rapid transitions,
/// Stage 1 character movement effects, ReplaceGroup replacements, and Critical priority.
/// </summary>
internal sealed class VfxBus : IVfxBus
{
    private readonly OverlayHost _overlayHost;
    private readonly ISuppressionController _suppression;
    private readonly Func<double> _clockSec;

    private VfxSettings _settings;
    private double _lastGlobalEmitSec = -100.0;

    public event Action<VfxEvent>? Emitted;

    public bool HasAnyActiveEffects => _overlayHost.HasActiveFx();

    public VfxBus(
        OverlayHost overlayHost,
        ISuppressionController suppression,
        VfxSettings settings,
        Func<double> clockSec)
    {
        _overlayHost = overlayHost ?? throw new ArgumentNullException(nameof(overlayHost));
        _suppression = suppression ?? throw new ArgumentNullException(nameof(suppression));
        _settings = settings ?? new VfxSettings();
        _clockSec = clockSec ?? throw new ArgumentNullException(nameof(clockSec));
    }

    public void UpdateSettings(VfxSettings settings)
    {
        _settings = settings ?? new VfxSettings();
        _overlayHost.SetReduceFlashing(_settings.ReduceFlashing);
    }

    public void Emit(VfxEvent vfxEvent)
    {
        ArgumentNullException.ThrowIfNull(vfxEvent);

        SuppressionState state = _suppression.State;
        if (state == SuppressionState.Dormant)
        {
            return;
        }

        if (state == SuppressionState.PresentationGhost)
        {
            return;
        }

        bool isStage5 = string.Equals(vfxEvent.Source, "stage5", StringComparison.OrdinalIgnoreCase);
        bool isStage1 = string.Equals(vfxEvent.Source, "stage1", StringComparison.OrdinalIgnoreCase);
        bool isStage3 = vfxEvent.Source.StartsWith("stage3", StringComparison.OrdinalIgnoreCase);

        if (state == SuppressionState.PresentationPresenter && !isStage5 && !isStage1)
        {
            return;
        }

        // Enforce global cooldown except for Stage 5 transitions, Stage 1 movement VFX,
        // Stage 3 engine-governed events (already cooldown/concurrency-governed by VfxTriggerEngine),
        // explicit ReplaceGroup updates, or Critical priority (#8 §4.6).
        bool cooldownExempt =
            isStage5 ||
            isStage1 ||
            isStage3 ||
            !string.IsNullOrEmpty(vfxEvent.ReplaceGroup) ||
            vfxEvent.Priority == VfxPriority.Critical;

        double globalCooldownSec = double.IsFinite(_settings.GlobalCooldownSeconds)
            ? Math.Max(0.0, _settings.GlobalCooldownSeconds)
            : Math.Max(0.0, _settings.GlobalCooldownSec);

        double now = _clockSec();
        if (!cooldownExempt && (now - _lastGlobalEmitSec) < globalCooldownSec)
        {
            return;
        }

        if (!cooldownExempt)
        {
            _lastGlobalEmitSec = now;
        }

        DispatchToMonitors(vfxEvent);
        Emitted?.Invoke(vfxEvent);
    }

    public void Update(double dtSec)
    {
        _overlayHost.UpdateFxLayers(dtSec);
    }

    private void DispatchToMonitors(VfxEvent ev)
    {
        FxLayerWindow? primaryLayer = _overlayHost.GetFxLayerAt(ev.OriginPx);
        if (primaryLayer is not null && !_suppression.IsMonitorHidden(primaryLayer.Monitor.Handle))
        {
            primaryLayer.SpawnEffect(ev);
        }

        // If an effect spans two monitors (e.g. ODM wire, Kamehameha, or Thunder Spear crossing monitors),
        // also render on the target monitor using its own local DIP coordinate space.
        if (ev.TargetPx != default && ev.TargetPx != ev.OriginPx)
        {
            FxLayerWindow? targetLayer = _overlayHost.GetFxLayerAt(ev.TargetPx);
            if (targetLayer is not null &&
                !ReferenceEquals(targetLayer, primaryLayer) &&
                !_suppression.IsMonitorHidden(targetLayer.Monitor.Handle))
            {
                targetLayer.SpawnEffect(ev);
            }
        }
    }
}
