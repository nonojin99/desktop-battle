using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using WarcraftBattle.Battle;
using WarcraftBattle.Engine;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace WarcraftBattle
{
    /// <summary>
    /// 워크래프트 3대 명장면 투명·최상위·클릭 투과 오버레이 창.
    /// - 트레이 우클릭 메뉴 또는 단축키(Ctrl+Alt+0/1/2/3/R/P/M/Q)로 장면 및 오디오 제어
    /// </summary>
    public partial class OverlayWindow : Window
    {
        private const int HotkeyQuit = 1;
        private const int HotkeyRestart = 2;
        private const int HotkeyPause = 3;
        private const int HotkeyMuteBgm = 4;
        private const int HotkeyModeAuto = 10;
        private const int HotkeyModeOnyxia = 11;
        private const int HotkeyModeDeathwing = 12;
        private const int HotkeyModeDuel = 13;

        private readonly SpriteLibrary _library;
        private readonly AudioEngine _audio = new();
        private readonly Stopwatch _clock = new();
        private TimeSpan _lastTick;
        private double _accumulator;
        private bool _paused;
        private BattleDirector? _director;
        private HwndSource? _source;
        private IntPtr _hwnd;
        private WinForms.NotifyIcon? _trayIcon;
        private WinForms.ToolStripMenuItem? _pauseMenuItem;
        private WinForms.ToolStripMenuItem? _bgmMuteItem;
        private WinForms.ToolStripMenuItem? _sfxMuteItem;
        private WinForms.ToolStripMenuItem? _resetBgmItem;
        private readonly List<(BattleMode Mode, WinForms.ToolStripMenuItem Item)> _modeItems = new();
        private readonly List<(double Vol, WinForms.ToolStripMenuItem Item)> _volItems = new();

        public OverlayWindow(SpriteLibrary library)
        {
            _library = library;
            InitializeComponent();
            FitToWorkArea();

            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            Closed += OnClosed;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        }

        private void FitToWorkArea()
        {
            Rect area = SystemParameters.WorkArea;
            Left = area.Left;
            Top = area.Top;
            Width = area.Width;
            Height = area.Height;
        }

        private void OnDisplaySettingsChanged(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(() =>
            {
                FitToWorkArea();
                var mode = _director?.Mode ?? _audio.SavedMode;
                _director = new BattleDirector(StageCanvas, _library, ActualWidth, ActualHeight, _audio, mode);
            });
        }

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.MakeClickThroughOverlay(_hwnd);

            _source = HwndSource.FromHwnd(_hwnd);
            _source.AddHook(WndProc);

            uint mods = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT;
            Native.RegisterHotKey(_hwnd, HotkeyQuit, mods, 0x51);           // Q
            Native.RegisterHotKey(_hwnd, HotkeyRestart, mods, 0x52);        // R
            Native.RegisterHotKey(_hwnd, HotkeyPause, mods, 0x50);          // P
            Native.RegisterHotKey(_hwnd, HotkeyMuteBgm, mods, 0x4D);        // M
            Native.RegisterHotKey(_hwnd, HotkeyModeAuto, mods, 0x30);       // 0
            Native.RegisterHotKey(_hwnd, HotkeyModeOnyxia, mods, 0x31);     // 1
            Native.RegisterHotKey(_hwnd, HotkeyModeDeathwing, mods, 0x32);  // 2
            Native.RegisterHotKey(_hwnd, HotkeyModeDuel, mods, 0x33);       // 3

            SetupTrayIcon();
        }

        private void SetupTrayIcon()
        {
            Drawing.Icon icon = LoadTrayIcon();
            var menu = new WinForms.ContextMenuStrip();

            var titleItem = new WinForms.ToolStripMenuItem("워크래프트 데스크톱 배틀") { Enabled = false };

            var modeMenu = new WinForms.ToolStripMenuItem("전투 장면 선택");
            AddModeItem(modeMenu, BattleMode.AutoCycle, "3장면 자동 순환 (Ctrl+Alt+0)");
            AddModeItem(modeMenu, BattleMode.OnyxiaRaid, "1. 오닉시아의 둥지 — 깊은 숨결 (Ctrl+Alt+1)");
            AddModeItem(modeMenu, BattleMode.DeathwingCataclysm, "2. 대격변 — 데스윙 강림 (Ctrl+Alt+2)");
            AddModeItem(modeMenu, BattleMode.IllidanVsSylvanas, "3. 어둠의 대결 — 일리단 vs 실바나스 (Ctrl+Alt+3)");

            var restartItem = new WinForms.ToolStripMenuItem("현재 장면 다시 시작 (Ctrl+Alt+R)", null, (_, _) => Dispatcher.Invoke(() => _director?.Reset()));
            _pauseMenuItem = new WinForms.ToolStripMenuItem("일시정지 (Ctrl+Alt+P)", null, (_, _) => Dispatcher.Invoke(TogglePause));

            _bgmMuteItem = new WinForms.ToolStripMenuItem("BGM 재생 (Ctrl+Alt+M)", null, (_, _) => Dispatcher.Invoke(ToggleBgmMute));
            _sfxMuteItem = new WinForms.ToolStripMenuItem("전투 효과음(SFX) 재생", null, (_, _) => Dispatcher.Invoke(ToggleSfxMute));

            var volumeMenu = new WinForms.ToolStripMenuItem("BGM 볼륨");
            foreach (double level in new[] { 0.25, 0.50, 0.75, 1.00 })
            {
                double captured = level;
                var vi = new WinForms.ToolStripMenuItem($"{(int)(level * 100)}%", null, (_, _) => Dispatcher.Invoke(() =>
                {
                    _audio.SetBgmVolume(captured);
                    SyncMenuChecks();
                }));
                _volItems.Add((captured, vi));
                volumeMenu.DropDownItems.Add(vi);
            }

            var pickBgmItem = new WinForms.ToolStripMenuItem("사용자 BGM 파일 선택...", null, (_, _) => Dispatcher.Invoke(PickCustomBgm));
            _resetBgmItem = new WinForms.ToolStripMenuItem("기본 BGM으로 복원", null, (_, _) => Dispatcher.Invoke(() =>
            {
                _audio.SetCustomBgm(null);
                SyncMenuChecks();
            }));

            var quitItem = new WinForms.ToolStripMenuItem("종료 (Ctrl+Alt+Q)", null, (_, _) => Dispatcher.Invoke(Close));

            menu.Items.Add(titleItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add(modeMenu);
            menu.Items.Add(restartItem);
            menu.Items.Add(_pauseMenuItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add(_bgmMuteItem);
            menu.Items.Add(_sfxMuteItem);
            menu.Items.Add(volumeMenu);
            menu.Items.Add(pickBgmItem);
            menu.Items.Add(_resetBgmItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add(quitItem);

            _trayIcon = new WinForms.NotifyIcon
            {
                Icon = icon,
                Text = "WarcraftBattle (우클릭: 메뉴)",
                ContextMenuStrip = menu,
                Visible = true,
            };

            SyncMenuChecks();
        }

        private void AddModeItem(WinForms.ToolStripMenuItem parent, BattleMode mode, string label)
        {
            var item = new WinForms.ToolStripMenuItem(label, null, (_, _) => Dispatcher.Invoke(() => SelectMode(mode)));
            _modeItems.Add((mode, item));
            parent.DropDownItems.Add(item);
        }

        private void SelectMode(BattleMode mode)
        {
            _audio.SaveMode(mode);
            _director?.SetMode(mode);
            SyncMenuChecks();
        }

        private void TogglePause()
        {
            _paused = !_paused;
            _audio.SetPaused(_paused);
            SyncMenuChecks();
        }

        private void ToggleBgmMute()
        {
            _audio.ToggleBgmMute();
            SyncMenuChecks();
        }

        private void ToggleSfxMute()
        {
            _audio.ToggleSfxMute();
            SyncMenuChecks();
        }

        private void PickCustomBgm()
        {
            var dlg = new OpenFileDialog
            {
                Title = "워크래프트 전투 BGM 선택",
                Filter = "오디오 파일|*.mp3;*.wav;*.m4a;*.wma|모든 파일|*.*",
                CheckFileExists = true,
            };
            if (dlg.ShowDialog() == true)
            {
                _audio.SetCustomBgm(dlg.FileName);
                SyncMenuChecks();
            }
        }

        private void SyncMenuChecks()
        {
            BattleMode currentMode = _director?.Mode ?? _audio.SavedMode;
            foreach (var (mode, item) in _modeItems)
                item.Checked = mode == currentMode;
            foreach (var (vol, item) in _volItems)
                item.Checked = Math.Abs(_audio.BgmVolume - vol) < 0.05;
            if (_pauseMenuItem != null) _pauseMenuItem.Checked = _paused;
            if (_bgmMuteItem != null) _bgmMuteItem.Checked = !_audio.BgmMuted;
            if (_sfxMuteItem != null) _sfxMuteItem.Checked = !_audio.SfxMuted;
            if (_resetBgmItem != null) _resetBgmItem.Enabled = !string.IsNullOrWhiteSpace(_audio.CustomBgmPath);
        }

        private static Drawing.Icon LoadTrayIcon()
        {
            try
            {
                string external = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
                if (File.Exists(external)) return new Drawing.Icon(external);
                var asm = Assembly.GetExecutingAssembly();
                using var s = asm.GetManifestResourceStream("WarcraftBattle.Assets.app.ico");
                if (s != null) return new Drawing.Icon(s);
            }
            catch { }
            return Drawing.SystemIcons.Application;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _director = new BattleDirector(StageCanvas, _library, ActualWidth, ActualHeight, _audio, _audio.SavedMode);
            SyncMenuChecks();
            _audio.StartBgm();

            _clock.Start();
            _lastTick = _clock.Elapsed;
            CompositionTarget.Rendering += OnRendering;
        }

        private void OnRendering(object? sender, EventArgs e)
        {
            TimeSpan now = _clock.Elapsed;
            double dt = Math.Min((now - _lastTick).TotalSeconds, 0.05);
            _lastTick = now;

            if (_paused || _director == null) return;

            double step = 1.0 / BattleConfig.TargetFps;
            _accumulator += dt;
            while (_accumulator >= step)
            {
                _director.Update(step);
                _accumulator -= step;
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                switch (id)
                {
                    case HotkeyQuit: Close(); handled = true; break;
                    case HotkeyRestart: _director?.Reset(); handled = true; break;
                    case HotkeyPause: TogglePause(); handled = true; break;
                    case HotkeyMuteBgm: ToggleBgmMute(); handled = true; break;
                    case HotkeyModeAuto: SelectMode(BattleMode.AutoCycle); handled = true; break;
                    case HotkeyModeOnyxia: SelectMode(BattleMode.OnyxiaRaid); handled = true; break;
                    case HotkeyModeDeathwing: SelectMode(BattleMode.DeathwingCataclysm); handled = true; break;
                    case HotkeyModeDuel: SelectMode(BattleMode.IllidanVsSylvanas); handled = true; break;
                }
            }
            return IntPtr.Zero;
        }

        private void OnClosed(object? sender, EventArgs e)
        {
            CompositionTarget.Rendering -= OnRendering;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

            if (_hwnd != IntPtr.Zero)
            {
                foreach (int id in new[] { HotkeyQuit, HotkeyRestart, HotkeyPause, HotkeyMuteBgm, HotkeyModeAuto, HotkeyModeOnyxia, HotkeyModeDeathwing, HotkeyModeDuel })
                    Native.UnregisterHotKey(_hwnd, id);
            }
            _source?.RemoveHook(WndProc);
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            _audio.Dispose();
        }
    }
}
