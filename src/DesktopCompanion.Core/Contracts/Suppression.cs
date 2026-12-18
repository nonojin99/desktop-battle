namespace DesktopCompanion.Core.Contracts;

/// <summary>
/// Effective overlay suppression state in priority order:
/// Dormant > MonitorHidden > PresentationPresenter > PresentationGhost > Active.
/// </summary>
public enum SuppressionState
{
    Active = 0,
    PresentationGhost = 1,
    PresentationPresenter = 2,
    MonitorHidden = 3,
    Dormant = 4
}

/// <summary>
/// Requested presentation handshake policy for QUNS_PRESENTATION_MODE / slide-show sessions.
/// </summary>
public enum PresentationPolicy
{
    DefaultGhost = 0,
    PresenterActive = 1
}

/// <summary>
/// Coordinates fullscreen/game/session suppression and Stage 5 presentation-mode leases.
/// </summary>
public interface ISuppressionController
{
    SuppressionState State { get; }

    event Action<SuppressionState>? StateChanged;

    bool IsMonitorHidden(nint monitorHandle);

    IDisposable AcquirePresentationMode(string moduleId, PresentationPolicy policy);
}
