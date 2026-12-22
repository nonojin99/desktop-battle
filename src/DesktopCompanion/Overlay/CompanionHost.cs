using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Modules.Ambient;
using DesktopCompanion.Modules.Assistant;
using DesktopCompanion.Modules.Physics;
using DesktopCompanion.Modules.Presenter;
using DesktopCompanion.Modules.Vfx;
using DesktopCompanion.Modules.Weather;
using DesktopCompanion.Shell;
using DesktopCompanion.Win32;
using Forms = System.Windows.Forms;
using WpfApplication = System.Windows.Application;

namespace DesktopCompanion.Overlay;

/// <summary>
/// Root composition container implementing ICompanionHost: wires settings persistence,
/// embedded assets &amp; SkinLibrary/VfxSpriteLibrary, WinEventHookThread, WindowTracker,
/// SuspendController, OverlayHost, VfxBus, FrameLoop, HotkeyManager, AudioEngine,
/// TrayController, Stage 1 PhysicsModule, Stage 2 WeatherModule &amp; AmbientModule,
/// Stage 3 VfxModule, Stage 4 ClipboardAssistantModule, and Stage 5 AppPresenterModule.
/// </summary>
internal sealed class CompanionHost : ICompanionHost, IDisposable
{
    private readonly string _settingsPath;
    private readonly ResourceResolver _resources;
    private readonly SkinLibrary _skinLibrary;
    private readonly VfxSpriteLibrary _vfxSpriteLibrary;
    private readonly UiDispatcher _uiDispatcher;
    private readonly MessageWindow _messageWindow;
    private readonly DisplayManager _displayManager;
    private readonly WinEventHookThread _winEventHookThread;
    private readonly OverlayHost _overlayHost;
    private readonly WindowTracker _windowTracker;
    private readonly HotkeyManager _hotkeyManager;
    private readonly SuspendController _suspendController;
    private readonly FrameLoop _frameLoop;
    private readonly AudioEngine _audioEngine;
    private readonly TrayController _trayController;
    private readonly VfxBus _vfxBus;
    private readonly PhysicsModule _physicsModule;
    private readonly WeatherModule _weatherModule;
    private readonly AmbientModule _ambientModule;
    private readonly VfxModule _vfxModule;
    private readonly ClipboardAssistantModule _assistantModule;
    private readonly AppPresenterModule _presenterModule;
    private readonly ModuleRegistry _moduleRegistry;

    private bool _paused;
    private double _lastTopmostReassertSec;
    private bool _disposed;

    public CompanionSettings Settings { get; }

    public IOverlayHost Overlay => _overlayHost;

    public IWindowTracker Windows => _windowTracker;

    public ISuppressionController Suppression => _suspendController;

    public IHotkeyManager Hotkeys => _hotkeyManager;

    public ITrayMenuService Tray => _trayController;

    public IUiDispatcher Ui => _uiDispatcher;

    public IAudioService Audio => _audioEngine;

    public IVfxBus Vfx => _vfxBus;

    public ICharacterManager Characters => _physicsModule;

    public CompanionHost(Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);

        _settingsPath = Path.Combine(Log.RoamingDataDir, "settings.json");
        Settings = SettingsMigrator.LoadFromFile(_settingsPath);

        _resources = new ResourceResolver();
        _skinLibrary = new SkinLibrary(_resources);
        _vfxSpriteLibrary = new VfxSpriteLibrary(_resources);
        _uiDispatcher = new UiDispatcher(dispatcher);
        _messageWindow = new MessageWindow();
        _displayManager = new DisplayManager();
        _winEventHookThread = new WinEventHookThread();
        _frameLoop = new FrameLoop(dispatcher);
        Func<double> clockSec = () => _frameLoop.CurrentTimeSec;

        _overlayHost = new OverlayHost(_messageWindow, _displayManager, _vfxSpriteLibrary, Settings.Vfx.ReduceFlashing);
        _windowTracker = new WindowTracker(_displayManager, _winEventHookThread, _uiDispatcher, clockSec);
        _hotkeyManager = new HotkeyManager(_messageWindow);
        _suspendController = new SuspendController(
            _messageWindow,
            _windowTracker,
            _displayManager,
            Settings.General.Suppression,
            dispatcher,
            clockSec);

        _overlayHost.AttachSuppression(_suspendController);

        _audioEngine = new AudioEngine(
            _resources,
            _uiDispatcher,
            dispatcher,
            Settings.General.MasterVolume,
            Settings.General.BgmMuted);

        _trayController = new TrayController(_resources, _uiDispatcher);
        _vfxBus = new VfxBus(_overlayHost, _suspendController, Settings.Vfx, clockSec);
        _physicsModule = new PhysicsModule(_skinLibrary, clockSec);
        _weatherModule = new WeatherModule(_overlayHost);
        _ambientModule = new AmbientModule(_weatherModule, dispatcher);
        _vfxModule = new VfxModule(_resources, _ambientModule, clockSec);
        _assistantModule = new ClipboardAssistantModule(_overlayHost, dispatcher);
        _presenterModule = new AppPresenterModule(_overlayHost, dispatcher);
        _moduleRegistry = new ModuleRegistry((title, text) => _trayController.ShowBalloonTip(title, text, Forms.ToolTipIcon.Warning));

        _moduleRegistry.Register(_physicsModule);
        _moduleRegistry.Register(_weatherModule);
        _moduleRegistry.Register(_ambientModule);
        _moduleRegistry.Register(_vfxModule);
        _moduleRegistry.Register(_assistantModule);
        _moduleRegistry.Register(_presenterModule);

        WireEvents();
    }

    public void Start()
    {
        if (_disposed)
        {
            return;
        }

        _winEventHookThread.Start();
        _windowTracker.ForceRefresh(_frameLoop.CurrentTimeSec);

        _moduleRegistry.InitializeAll(this);
        _moduleRegistry.StartEnabled(Settings);

        RegisterCoreHotkeys();
        RegisterCoreTraySections();

        _frameLoop.SetSuppressed(_suspendController.State == SuppressionState.Dormant);
        _frameLoop.SetTier(FrameLoopTier.Full);

        Log.Info($"DesktopCompanion started. DefaultSkin={Settings.General.DefaultSkinId}, Monitors={_displayManager.Monitors.Count}");
    }

    public void SaveSettings()
    {
        try
        {
            SettingsMigrator.SaveToFile(_settingsPath, Settings);
        }
        catch (Exception ex)
        {
            Log.Error($"Failed saving settings to '{_settingsPath}'.", ex);
        }
    }

    private void WireEvents()
    {
        _frameLoop.Tick += OnFrameTick;
        _suspendController.StateChanged += OnSuppressionStateChanged;
        _windowTracker.ForegroundWindowChanged += OnForegroundWindowChanged;
        _hotkeyManager.RegistrationConflict += (id, gesture) =>
        {
            _trayController.ShowBalloonTip(
                "DesktopCompanion",
                $"단축키 충돌: {id} ({gesture})",
                Forms.ToolTipIcon.Warning);
        };
        _trayController.TrayDoubleClicked += () => _physicsModule.SummonAllToPrimaryMonitor();
        _physicsModule.QuitRequested += QuitApplication;
        _physicsModule.StateChangedForTray += () => _trayController.RequestRebuild();
    }

    private void OnFrameTick(double dtSec, double totalTimeSec)
    {
        if (_disposed)
        {
            return;
        }

        _windowTracker.Tick(totalTimeSec);
        _physicsModule.Step(dtSec, totalTimeSec);
        _weatherModule.Step(dtSec, totalTimeSec);
        _vfxBus.Update(dtSec);

        // Periodic 5-second topmost re-assert fallback (never every frame).
        if (totalTimeSec - _lastTopmostReassertSec >= 5.0 && _suspendController.State != SuppressionState.Dormant)
        {
            _lastTopmostReassertSec = totalTimeSec;
            _overlayHost.ReassertTopmost();
            _physicsModule.ReassertTopmost();
        }

        // Dynamic FrameLoop tiering: drop to Low (10Hz) when characters are idle/sitting, weather has no visuals, and no VFX are active.
        bool needFull = _vfxBus.HasAnyActiveEffects ||
                        _physicsModule.AnyCharacterActiveMotion ||
                        _weatherModule.HasActiveVisuals;
        _frameLoop.SetTier(needFull ? FrameLoopTier.Full : FrameLoopTier.Low);
    }

    private void OnSuppressionStateChanged(SuppressionState state)
    {
        bool dormant = state == SuppressionState.Dormant;
        _frameLoop.SetSuppressed(dormant);
        _winEventHookThread.SetLocationChangeHookEnabled(!dormant);
        _trayController.RequestRebuild();
    }

    private void OnForegroundWindowChanged(WindowSnapshot? _)
    {
        if (_suspendController.State != SuppressionState.Dormant)
        {
            _overlayHost.ReassertTopmost();
            _physicsModule.ReassertTopmost();
        }
    }

    private void RegisterCoreHotkeys()
    {
        HotkeySettings hk = Settings.Hotkeys;
        _hotkeyManager.Register("quit", hk.Quit, QuitApplication);
        _hotkeyManager.Register("restart", hk.Restart, RestartApplication);
        _hotkeyManager.Register("pause", hk.Pause, TogglePause);
        _hotkeyManager.Register("muteBgm", hk.MuteBgm, ToggleBgmMute);
        _hotkeyManager.Register("ghostToggle", hk.GhostToggle, () => _physicsModule.ToggleUserGhostMode());
        _hotkeyManager.Register("summonCharacters", hk.SummonCharacters, () => _physicsModule.SummonAllToPrimaryMonitor());
        _hotkeyManager.Register("dismissBubble", hk.DismissBubble, () =>
        {
            _assistantModule.DismissBubble();
            _presenterModule.DismissBubble();
        });
    }

    private void RegisterCoreTraySections()
    {
        _trayController.RegisterSection("core.skins", 10, BuildSkinTrayItems);
        _trayController.RegisterSection("core.controls", 20, BuildControlTrayItems);
        _trayController.RegisterSection("core.system", 90, BuildSystemTrayItems);
    }

    private IReadOnlyList<TrayItemSpec> BuildSkinTrayItems()
    {
        string activeSkin = _physicsModule.Primary?.SkinId ?? Settings.General.DefaultSkinId;
        IReadOnlyList<SkinDefinition> skins = _skinLibrary.Skins;
        var skinItems = new List<TrayItemSpec>(skins.Count);

        for (int i = 0; i < skins.Count; i++)
        {
            SkinDefinition skin = skins[i];
            string id = skin.Id;
            skinItems.Add(new TrayItemSpec(
                Id: $"skin.{id}",
                Label: skin.DisplayName,
                Kind: TrayItemKind.Toggle,
                IsChecked: string.Equals(activeSkin, id, StringComparison.OrdinalIgnoreCase),
                OnClick: () => _physicsModule.SetPrimarySkin(id)));
        }

        return new[]
        {
            new TrayItemSpec(
                Id: "skins.submenu",
                Label: "캐릭터 스킨 (Skin)",
                Kind: TrayItemKind.Submenu,
                Children: skinItems)
        };
    }

    private IReadOnlyList<TrayItemSpec> BuildControlTrayItems()
    {
        HotkeySettings hk = Settings.Hotkeys;
        return new[]
        {
            new TrayItemSpec(
                Id: "ctrl.summon",
                Label: "캐릭터 소환 (Summon)",
                Kind: TrayItemKind.Action,
                ShortcutHint: hk.SummonCharacters,
                OnClick: () => _physicsModule.SummonAllToPrimaryMonitor()),
            new TrayItemSpec(
                Id: "ctrl.addChar",
                Label: $"캐릭터 추가 (Add Character, {_physicsModule.Characters.Count}/{Settings.Physics.MaxCharacters})",
                Kind: TrayItemKind.Action,
                IsEnabled: _physicsModule.CanAddMoreCharacters,
                OnClick: () => _physicsModule.AddExtraCharacter()),
            new TrayItemSpec(
                Id: "ctrl.removeChar",
                Label: "추가 캐릭터 제거 (Remove Extra)",
                Kind: TrayItemKind.Action,
                IsEnabled: _physicsModule.HasExtraCharacters,
                OnClick: () => _physicsModule.RemoveExtraCharacter()),
            TrayItemSpec.Separator("sep.ctrl1"),
            new TrayItemSpec(
                Id: "ctrl.ghost",
                Label: "고스트 모드 (Ghost Mode)",
                Kind: TrayItemKind.Toggle,
                ShortcutHint: hk.GhostToggle,
                IsChecked: _physicsModule.IsUserGhostMode,
                OnClick: () => _physicsModule.ToggleUserGhostMode()),
            new TrayItemSpec(
                Id: "ctrl.pause",
                Label: _paused ? "재개 (Resume)" : "일시정지 (Pause)",
                Kind: TrayItemKind.Toggle,
                ShortcutHint: hk.Pause,
                IsChecked: _paused,
                OnClick: TogglePause),
            TrayItemSpec.Separator("sep.ctrl2"),
            new TrayItemSpec(
                Id: "ctrl.bgm",
                Label: _audioEngine.IsBgmPlaying && !_audioEngine.IsBgmMuted ? "BGM 음소거 (Mute BGM)" : "BGM 재생 (Play BGM)",
                Kind: TrayItemKind.Toggle,
                ShortcutHint: hk.MuteBgm,
                IsChecked: _audioEngine.IsBgmPlaying && !_audioEngine.IsBgmMuted,
                OnClick: ToggleBgmMute),
            new TrayItemSpec(
                Id: "ctrl.customBgm",
                Label: "커스텀 BGM 선택… (Pick Custom BGM)",
                Kind: TrayItemKind.Action,
                OnClick: PickCustomBgm),
            TrayItemSpec.Separator("sep.ctrl3"),
            new TrayItemSpec(
                Id: "ctrl.stage4",
                Label: "AI 클립보드 비서 사용 (Stage 4)",
                Kind: TrayItemKind.Toggle,
                IsChecked: _moduleRegistry.IsRunning(ClipboardAssistantModule.Id),
                OnClick: ToggleClipboardAssistant),
            new TrayItemSpec(
                Id: "ctrl.stage5",
                Label: "발표 / 앱 해설 도우미 사용 (Stage 5)",
                Kind: TrayItemKind.Toggle,
                IsChecked: _moduleRegistry.IsRunning(AppPresenterModule.Id),
                OnClick: ToggleAppPresenter)
        };
    }

    private void ToggleClipboardAssistant()
    {
        bool next = !_moduleRegistry.IsRunning(ClipboardAssistantModule.Id);
        _moduleRegistry.SetEnabled(ClipboardAssistantModule.Id, next, Settings);
        SaveSettings();
        _trayController.RequestRebuild();
    }

    private void ToggleAppPresenter()
    {
        bool next = !_moduleRegistry.IsRunning(AppPresenterModule.Id);
        _moduleRegistry.SetEnabled(AppPresenterModule.Id, next, Settings);
        SaveSettings();
        _trayController.RequestRebuild();
    }

    private IReadOnlyList<TrayItemSpec> BuildSystemTrayItems()
    {
        HotkeySettings hk = Settings.Hotkeys;
        return new[]
        {
            new TrayItemSpec(
                Id: "sys.openSettings",
                Label: "설정 폴더 열기 (Open Settings Folder)",
                Kind: TrayItemKind.Action,
                OnClick: OpenSettingsFolder),
            new TrayItemSpec(
                Id: "sys.restart",
                Label: "재시작 (Restart)",
                Kind: TrayItemKind.Action,
                ShortcutHint: hk.Restart,
                OnClick: RestartApplication),
            new TrayItemSpec(
                Id: "sys.quit",
                Label: "종료 (Quit)",
                Kind: TrayItemKind.Action,
                ShortcutHint: hk.Quit,
                OnClick: QuitApplication)
        };
    }

    private void TogglePause()
    {
        _paused = !_paused;
        _frameLoop.SetPaused(_paused);
        _vfxModule.SetPaused(_paused);
        _trayController.RequestRebuild();
    }

    private void ToggleBgmMute()
    {
        if (!_audioEngine.IsBgmPlaying)
        {
            Settings.General.BgmMuted = false;
            _audioEngine.SetBgmMuted(false);
            _audioEngine.PlayBgm();
        }
        else
        {
            bool nextMuted = !_audioEngine.IsBgmMuted;
            Settings.General.BgmMuted = nextMuted;
            _audioEngine.SetBgmMuted(nextMuted);
        }

        SaveSettings();
        _trayController.RequestRebuild();
    }

    private void PickCustomBgm()
    {
        using var dialog = new Forms.OpenFileDialog
        {
            Title = "Select Custom BGM Audio",
            Filter = "Audio Files (*.wav;*.mp3)|*.wav;*.mp3|All Files (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() == Forms.DialogResult.OK)
        {
            Settings.General.BgmMuted = false;
            _audioEngine.SetBgmMuted(false);
            _audioEngine.PlayBgm(dialog.FileName);
            SaveSettings();
            _trayController.RequestRebuild();
        }
    }

    private void OpenSettingsFolder()
    {
        try
        {
            Directory.CreateDirectory(Log.RoamingDataDir);
            SaveSettings();
            Process.Start(new ProcessStartInfo
            {
                FileName = Log.RoamingDataDir,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Warn($"OpenSettingsFolder failed: {ex.Message}");
        }
    }

    private void RestartApplication()
    {
        try
        {
            SaveSettings();
            if (WpfApplication.Current is App app)
            {
                app.ReleaseSingleInstanceMutex();
            }

            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = "--restart",
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            Log.Error("Restart failed.", ex);
        }
        finally
        {
            QuitApplication();
        }
    }

    private void QuitApplication()
    {
        SaveSettings();
        WpfApplication.Current?.Shutdown(0);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _frameLoop.Tick -= OnFrameTick;
        _suspendController.StateChanged -= OnSuppressionStateChanged;
        _windowTracker.ForegroundWindowChanged -= OnForegroundWindowChanged;

        _frameLoop.Dispose();
        _moduleRegistry.Dispose();
        _trayController.Dispose();
        _audioEngine.Dispose();
        _hotkeyManager.Dispose();
        _suspendController.Dispose();
        _windowTracker.Dispose();
        _winEventHookThread.Dispose();
        _overlayHost.Dispose();
        _displayManager.Dispose();
        _messageWindow.Dispose();
    }
}
