using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Physics;
using DesktopCompanion.Shell;

namespace DesktopCompanion.Modules.Physics;

/// <summary>
/// Stage 1 Physics module managing desktop Shimeji characters, PlatformMap rebuilds,
/// suppression-state reactions (Dormant / MonitorHidden / PresentationGhost / PresentationPresenter),
/// and multi-character spawning up to Settings.Physics.MaxCharacters.
/// </summary>
internal sealed class PhysicsModule : ICompanionModule, ICharacterManager
{
    private readonly SkinLibrary _skinLibrary;
    private readonly Func<double> _clockSec;
    private readonly List<CharacterAgent> _agents = new(4);

    private ICompanionHost? _host;
    private PlatformMap _currentMap = PlatformMap.Build(DesktopSnapshot.Empty);
    private PlatformMap? _previousMap;
    private bool _running;
    private bool _userGhostMode;
    private bool _disposed;

    public string ModuleId => "stage1Physics";

    public string DisplayName => "Stage 1: Window Physics";

    public ModuleNeeds Needs => ModuleNeeds.FrameLoop | ModuleNeeds.WindowTracking | ModuleNeeds.ForegroundEvents;

    public IReadOnlyList<ICharacterController> Characters => _agents;

    public ICharacterController? Primary => _agents.Count > 0 ? _agents[0] : null;

    public bool IsUserGhostMode => _userGhostMode;

    public bool AnyCharacterActiveMotion
    {
        get
        {
            for (int i = 0; i < _agents.Count; i++)
            {
                if (_agents[i].NeedsFullFramerate)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public event Action<ICharacterController>? CharacterAdded;
    public event Action<ICharacterController>? CharacterRemoved;
    public event Action? QuitRequested;
    public event Action? StateChangedForTray;

    public PhysicsModule(SkinLibrary skinLibrary, Func<double> clockSec)
    {
        _skinLibrary = skinLibrary ?? throw new ArgumentNullException(nameof(skinLibrary));
        _clockSec = clockSec ?? throw new ArgumentNullException(nameof(clockSec));
    }

    public void Initialize(ICompanionHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _host.Windows.SnapshotUpdated += OnSnapshotUpdated;
        _host.Suppression.StateChanged += OnSuppressionChanged;

        RebuildPlatformMap(_host.Windows.Current);
    }

    public void Start()
    {
        if (_disposed || _running || _host is null)
        {
            return;
        }

        _running = true;

        if (_agents.Count == 0)
        {
            SpawnInitialCharacters();
        }
        else
        {
            ApplySuppressionState(_host.Suppression.State);
        }
    }

    public void Stop()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        for (int i = 0; i < _agents.Count; i++)
        {
            _agents[i].SetVisible(false);
        }
    }

    public void OnSettingsChanged(CompanionSettings settings)
    {
        if (_host is null)
        {
            return;
        }

        for (int i = 0; i < _agents.Count; i++)
        {
            _agents[i].ApplyPhysicsSettings(settings.Physics);
        }

        RebuildPlatformMap(_host.Windows.Current);
    }

    public ICharacterController Spawn(string skinId, PxPoint positionPx)
    {
        if (_host is null)
        {
            throw new InvalidOperationException("PhysicsModule must be initialized before spawning characters.");
        }

        string effectiveSkin = string.IsNullOrWhiteSpace(skinId)
            ? _host.Settings.General.DefaultSkinId
            : skinId;

        string id = _agents.Count == 0 ? "primary" : $"c{_agents.Count + 1}_{Guid.NewGuid().ToString("N")[..4]}";
        var agent = new CharacterAgent(
            id,
            effectiveSkin,
            positionPx,
            _host.Settings.Physics,
            _skinLibrary,
            _host.Windows,
            _host.Vfx,
            _host.Audio,
            _clockSec);

        agent.SkinChangedByUser += OnAgentSkinChangedByUser;
        agent.GhostToggleRequested += ToggleUserGhostMode;
        agent.QuitRequested += () => QuitRequested?.Invoke();

        _agents.Add(agent);
        ApplySuppressionToAgent(agent, _host.Suppression.State);
        CharacterAdded?.Invoke(agent);
        StateChangedForTray?.Invoke();
        return agent;
    }

    public bool Remove(string characterId)
    {
        for (int i = _agents.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_agents[i].Id, characterId, StringComparison.OrdinalIgnoreCase))
            {
                CharacterAgent agent = _agents[i];
                _agents.RemoveAt(i);
                agent.Dispose();
                CharacterRemoved?.Invoke(agent);
                StateChangedForTray?.Invoke();
                return true;
            }
        }

        return false;
    }

    public bool CanAddMoreCharacters =>
        _host is not null && _agents.Count < Math.Max(1, _host.Settings.Physics.MaxCharacters);

    public bool HasExtraCharacters => _agents.Count > 1;

    public void AddExtraCharacter()
    {
        if (_host is null || !CanAddMoreCharacters)
        {
            return;
        }

        // Cycle through skins so extra companions feel lively (starting with Levi / Gohan / etc.).
        IReadOnlyList<SkinDefinition> skins = _skinLibrary.Skins;
        string skinId = _host.Settings.General.DefaultSkinId;
        if (skins.Count > 0)
        {
            int idx = (_agents.Count == 1)
                ? FindSkinIndex(skins, "aot_scout_levi", 1 % skins.Count)
                : _agents.Count % skins.Count;
            skinId = skins[idx].Id;
        }

        PxRect work = GetPrimaryWorkArea();
        double offsetX = ((_agents.Count % 2 == 0) ? 1 : -1) * (140.0 * _agents.Count);
        var spawnPx = new PxPoint(
            Math.Clamp(work.Center.X + offsetX, work.Left + 100.0, work.Right - 100.0),
            work.Bottom - 220.0);

        ICharacterController added = Spawn(skinId, spawnPx);
        if (added is CharacterAgent agent)
        {
            agent.TriggerCelebrate();
        }
    }

    public void RemoveExtraCharacter()
    {
        if (_agents.Count <= 1)
        {
            return;
        }

        CharacterAgent last = _agents[^1];
        Remove(last.Id);
    }

    public void SetPrimarySkin(string skinId)
    {
        if (_host is null || string.IsNullOrWhiteSpace(skinId))
        {
            return;
        }

        if (_agents.Count > 0)
        {
            _agents[0].SetSkin(skinId);
        }

        _host.Settings.General.DefaultSkinId = skinId;
        if (_host.Settings.General.Characters.Count > 0)
        {
            _host.Settings.General.Characters[0].SkinId = skinId;
        }

        _host.SaveSettings();
        StateChangedForTray?.Invoke();
    }

    public void SummonAllToPrimaryMonitor()
    {
        if (_host is null)
        {
            return;
        }

        PxRect work = GetPrimaryWorkArea();
        for (int i = 0; i < _agents.Count; i++)
        {
            double spread = (i - ((_agents.Count - 1) * 0.5)) * 130.0;
            var target = new PxPoint(
                Math.Clamp(work.Center.X + spread, work.Left + 80.0, work.Right - 80.0),
                work.Bottom);
            _agents[i].SummonTo(target);
        }
    }

    public void ToggleUserGhostMode()
    {
        SetUserGhostMode(!_userGhostMode);
    }

    public void SetUserGhostMode(bool ghost)
    {
        _userGhostMode = ghost;
        if (_host is not null)
        {
            ApplySuppressionState(_host.Suppression.State);
        }

        StateChangedForTray?.Invoke();
    }

    public void ReassertTopmost()
    {
        if (!_running)
        {
            return;
        }

        for (int i = 0; i < _agents.Count; i++)
        {
            _agents[i].ReassertTopmost();
        }
    }

    public void Step(double dtSec, double timestampSec)
    {
        if (!_running || _disposed || _host is null)
        {
            return;
        }

        SuppressionState state = _host.Suppression.State;
        if (state == SuppressionState.Dormant)
        {
            return;
        }

        for (int i = 0; i < _agents.Count; i++)
        {
            _agents[i].Step(dtSec, timestampSec, _currentMap, _previousMap);
        }

        _previousMap = _currentMap;

        if (state == SuppressionState.MonitorHidden)
        {
            ApplySuppressionState(state);
        }
    }

    private void SpawnInitialCharacters()
    {
        if (_host is null)
        {
            return;
        }

        PxRect work = GetPrimaryWorkArea();
        List<CharacterSlotSettings> configured = _host.Settings.General.Characters;
        int max = Math.Max(1, _host.Settings.Physics.MaxCharacters);

        if (configured.Count == 0)
        {
            Spawn(_host.Settings.General.DefaultSkinId, new PxPoint(work.Center.X, work.Bottom - 180.0));
            return;
        }

        int count = Math.Min(configured.Count, max);
        for (int i = 0; i < count; i++)
        {
            string skinId = string.IsNullOrWhiteSpace(configured[i].SkinId)
                ? _host.Settings.General.DefaultSkinId
                : configured[i].SkinId;
            double x = Math.Clamp(work.Center.X + (i * 140.0), work.Left + 100.0, work.Right - 100.0);
            Spawn(skinId, new PxPoint(x, work.Bottom - 180.0));
        }
    }

    private PxRect GetPrimaryWorkArea()
    {
        if (_host is not null && _host.Overlay.Monitors.Count > 0)
        {
            for (int i = 0; i < _host.Overlay.Monitors.Count; i++)
            {
                if (_host.Overlay.Monitors[i].IsPrimary)
                {
                    MonitorInfo m = _host.Overlay.Monitors[i];
                    return m.WorkAreaPx.IsEmpty ? m.BoundsPx : m.WorkAreaPx;
                }
            }

            MonitorInfo first = _host.Overlay.Monitors[0];
            return first.WorkAreaPx.IsEmpty ? first.BoundsPx : first.WorkAreaPx;
        }

        return new PxRect(0, 0, 1920, 1040);
    }

    private void OnSnapshotUpdated(DesktopSnapshot snapshot)
    {
        RebuildPlatformMap(snapshot);
    }

    private void RebuildPlatformMap(DesktopSnapshot snapshot)
    {
        if (_host is null)
        {
            return;
        }

        bool perch = _host.Settings.Physics.PerchOnOpenWindows;
        bool avoidCaption = _host.Settings.Physics.AvoidCaptionButtons;

        DesktopSnapshot effective = perch
            ? snapshot
            : new DesktopSnapshot(snapshot.Monitors, Array.Empty<WindowSnapshot>(), snapshot.ForegroundHwnd, snapshot.TimestampSec);

        _previousMap = _currentMap;
        _currentMap = PlatformMap.Build(
            effective,
            minSegmentLengthPx: SegmentMath.DefaultMinSegmentLengthPx,
            headroomPx: 96.0,
            avoidCaptionButtons: avoidCaption);
    }

    private void OnSuppressionChanged(SuppressionState state)
    {
        ApplySuppressionState(state);
    }

    private void ApplySuppressionState(SuppressionState state)
    {
        for (int i = 0; i < _agents.Count; i++)
        {
            ApplySuppressionToAgent(_agents[i], state);
        }
    }

    private void ApplySuppressionToAgent(CharacterAgent agent, SuppressionState state)
    {
        if (!_running || _host is null)
        {
            agent.SetVisible(false);
            return;
        }

        switch (state)
        {
            case SuppressionState.Dormant:
                agent.SetVisible(false);
                break;

            case SuppressionState.MonitorHidden:
                MonitorInfo mon = _host.Overlay.GetMonitorAt(agent.PositionPx);
                bool monitorHidden = _host.Suppression.IsMonitorHidden(mon.Handle);
                agent.SetVisible(!monitorHidden);
                agent.SetGhostMode(_userGhostMode);
                break;

            case SuppressionState.PresentationGhost:
                agent.SetVisible(true);
                agent.SetGhostMode(true);
                break;

            case SuppressionState.PresentationPresenter:
                bool isPrimary = _agents.Count > 0 && ReferenceEquals(_agents[0], agent);
                agent.SetVisible(isPrimary);
                agent.SetGhostMode(false);
                break;

            case SuppressionState.Active:
            default:
                agent.SetVisible(true);
                agent.SetGhostMode(_userGhostMode);
                break;
        }
    }

    private void OnAgentSkinChangedByUser(CharacterAgent agent, string skinId)
    {
        if (_host is not null && _agents.Count > 0 && ReferenceEquals(_agents[0], agent))
        {
            _host.Settings.General.DefaultSkinId = skinId;
            if (_host.Settings.General.Characters.Count > 0)
            {
                _host.Settings.General.Characters[0].SkinId = skinId;
            }

            _host.SaveSettings();
        }

        StateChangedForTray?.Invoke();
    }

    private static int FindSkinIndex(IReadOnlyList<SkinDefinition> skins, string id, int fallback)
    {
        for (int i = 0; i < skins.Count; i++)
        {
            if (string.Equals(skins[i].Id, id, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return fallback;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _running = false;

        if (_host is not null)
        {
            _host.Windows.SnapshotUpdated -= OnSnapshotUpdated;
            _host.Suppression.StateChanged -= OnSuppressionChanged;
        }

        for (int i = 0; i < _agents.Count; i++)
        {
            _agents[i].Dispose();
        }

        _agents.Clear();
    }
}
