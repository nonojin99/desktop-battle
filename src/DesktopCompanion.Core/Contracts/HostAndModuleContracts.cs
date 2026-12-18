using DesktopCompanion.Core.Config;

namespace DesktopCompanion.Core.Contracts;

/// <summary>
/// Capabilities required by a companion module, reference-counted by the host
/// so hooks and loops are only active while needed.
/// </summary>
[Flags]
public enum ModuleNeeds
{
    None = 0,
    FrameLoop = 1 << 0,
    WindowTracking = 1 << 1,
    Clipboard = 1 << 2,
    ForegroundEvents = 1 << 3,
    Network = 1 << 4,
    GlobalKeyHook = 1 << 5,
    AudioLoopback = 1 << 6,
    SystemMetrics = 1 << 7
}

/// <summary>
/// Platform-agnostic system tray menu entry kind.
/// </summary>
public enum TrayItemKind
{
    Action = 0,
    Toggle = 1,
    Submenu = 2,
    Separator = 3
}

/// <summary>
/// Declarative specification of a system tray menu item without WinForms/WPF coupling.
/// </summary>
public sealed record TrayItemSpec(
    string Id,
    string Label,
    TrayItemKind Kind = TrayItemKind.Action,
    string? ShortcutHint = null,
    bool IsChecked = false,
    bool IsEnabled = true,
    Action? OnClick = null,
    IReadOnlyList<TrayItemSpec>? Children = null)
{
    public static TrayItemSpec Separator(string? id = null) =>
        new(
            string.IsNullOrWhiteSpace(id) ? $"sep_{Guid.NewGuid():N}" : id,
            string.Empty,
            TrayItemKind.Separator);
}

/// <summary>
/// Manages global hotkey registrations on the host's message-only window.
/// </summary>
public interface IHotkeyManager
{
    bool Register(string id, string gesture, Action callback);

    void Unregister(string id);
}

/// <summary>
/// Builds and updates the system tray context menu from module-contributed sections.
/// </summary>
public interface ITrayMenuService
{
    void RegisterSection(string moduleId, int order, Func<IReadOnlyList<TrayItemSpec>> builder);

    void UnregisterSection(string moduleId);

    void RequestRebuild();
}

/// <summary>
/// Marshals actions onto the host UI thread without taking a WPF Dispatcher dependency in Core.
/// </summary>
public interface IUiDispatcher
{
    Task InvokeAsync(Action action);

    bool CheckAccess();

    void Post(Action action);
}

/// <summary>
/// Playback and ducking control for SFX and background music.
/// </summary>
public interface IAudioService
{
    void PlaySfx(string key, double volumeScale = 1.0);

    void SetBgmMuted(bool muted);

    void DuckBgm(double factor, double durationSec);
}

/// <summary>
/// Low-level overlay host geometry and Win32 message-only window hooks.
/// Hotkey registration and UI dispatching live exclusively on <see cref="ICompanionHost"/>.
/// </summary>
public interface IOverlayHost
{
    nint MessageHwnd { get; }

    IReadOnlyList<MonitorInfo> Monitors { get; }

    MonitorInfo GetMonitorAt(PxPoint pointPx);

    PxRect GetWorkAreaPx(PxPoint pointPx);

    void RegisterWndProcHandler(int msg, Func<nint, nint, bool> handler);

    void UnregisterWndProcHandler(int msg, Func<nint, nint, bool> handler);
}

/// <summary>
/// Plug-in module lifecycle contract implemented by Stage 1–5 feature modules.
/// </summary>
public interface ICompanionModule : IDisposable
{
    string ModuleId { get; }

    string DisplayName { get; }

    ModuleNeeds Needs { get; }

    void Initialize(ICompanionHost host);

    void Start();

    void Stop();

    void OnSettingsChanged(CompanionSettings settings);
}

/// <summary>
/// Root host service facade exposed to all companion modules.
/// </summary>
public interface ICompanionHost
{
    CompanionSettings Settings { get; }

    IOverlayHost Overlay { get; }

    IWindowTracker Windows { get; }

    ISuppressionController Suppression { get; }

    IHotkeyManager Hotkeys { get; }

    ITrayMenuService Tray { get; }

    IUiDispatcher Ui { get; }

    IAudioService Audio { get; }

    IVfxBus Vfx { get; }

    ICharacterManager Characters { get; }

    void SaveSettings();
}
