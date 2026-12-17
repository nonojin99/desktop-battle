using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using DragonBallBattle.Battle;
using DragonBallBattle.Engine;
using Microsoft.Win32;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace DragonBallBattle
{
    /// <summary>
    /// 드래곤볼 Z 3대 명장면 투명·최상위·클릭 투과 오버레이 창.
    /// - 트레이 우클릭 메뉴 또는 단축키로 3장면(프리저전/셀전/마인부우전/자동순환) 및 BGM·효과음·볼륨 제어
    /// </summary>
    public partial class OverlayWindow : Window
    {
        private const int HotkeyQuit = 1;
        private const int HotkeyRestart = 2;
        private const int HotkeyPause = 3;
        private const int HotkeyMuteBgm = 4;
        private const int HotkeyModeAuto = 10;
        private const int HotkeyModeNamek = 11;
        private const int HotkeyModeCell = 12;
        private const int HotkeyModeBuu = 13;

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
            Left = area.Left; Top = area.Top; Width = area.Width; Height = area.Height;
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
            Native.RegisterHotKey(_hwnd, HotkeyQuit, mods, 0x51);      // Q
            Native.RegisterHotKey(_hwnd, HotkeyRestart, mods, 0x52);   // R
            Native.RegisterHotKey(_hwnd, HotkeyPause, mods, 0x50);     // P
            Native.RegisterHotKey(_hwnd, HotkeyMuteBgm, mods, 0x4D);   // M
            Native.RegisterHotKey(_hwnd, HotkeyModeAuto, mods, 0x30);  // 0
            Native.RegisterHotKey(_hwnd, HotkeyModeNamek, mods, 0x31); // 1
            Native.RegisterHotKey(_hwnd, HotkeyModeCell, mods, 0x32);  // 2
            Native.RegisterHotKey(_hwnd, HotkeyModeBuu, mods, 0x33);   // 3

            SetupTrayIcon();
        }

        private void SetupTrayIcon()
        {
            Drawing.Icon icon = LoadTrayIcon();
            var menu = new WinForms.ContextMenuStrip();

            var titleItem = new WinForms.ToolStripMenuItem("드래곤볼 Z 데스크톱 배틀") { Enabled = false };

            var modeMenu = new WinForms.ToolStripMenuItem("전투 장면 선택");
            AddModeItem(modeMenu, BattleMode.AutoCycle, "3장면 자동 순환 (Ctrl+Alt+0)");
            AddModeItem(modeMenu, BattleMode.NamekFrieza, "1. 나메크성 프리저전 — 초사이어인 각성 (Ctrl+Alt+1)");
            AddModeItem(modeMenu, BattleMode.CellGame, "2. 셀 게임 — 부자 에네르기파 (Ctrl+Alt+2)");
            AddModeItem(modeMenu, BattleMode.BuuGotenks, "3. 마인부우 vs 초사이어인 3 오천크스 (Ctrl+Alt+3)");

            var restartItem = new WinForms.ToolStripMenuItem("현재 장면 다시 시작 (Ctrl+Alt+R)", null, (_, _) => Dispatcher.Invoke(() => _director?.Reset()));
            _pauseMenuItem = new WinForms.ToolStripMenuItem("일시정지 (Ctrl+Alt+P)", null, (_, _) => Dispatcher.Invoke(TogglePause));

            _bgmMuteItem = new WinForms.ToolStripMenuItem("BGM 재생 (Ctrl+Alt+M)", null, (_, _) => Dispatcher.Invoke(ToggleBgmMute));
            _sfxMuteItem = new WinForms.ToolStripMenuItem("전투 효과음(SFX) 재생", null, (_, _) => Dispatcher.Invoke(ToggleSfxMute));

            var volumeMenu = new WinForms.ToolStripMenuItem("BGM 볼륨");
            foreach (double level in new[] { 0.25, 0.50, 0.75, 1.00 })
            {
                double captured = level;
                var item = new WinForms.ToolStripMenuItem($"{(int)(captured * 100)}%", null, (_, _) => Dispatcher.Invoke(() =>
                {
                    _audio.SetBgmVolume(captured);
                    SyncMenuState();
                }));
                _volItems.Add((captured, item));
                volumeMenu.DropDownItems.Add(item);
            }

            var pickBgmItem = new WinForms.ToolStripMenuItem("BGM 파일 선택 (MP3/WAV)...", null, (_, _) => Dispatcher.Invoke(PickCustomBgm));
            _resetBgmItem = new WinForms.ToolStripMenuItem("기본 전투 BGM으로 복원", null, (_, _) => Dispatcher.Invoke(() =>
            {
                _audio.SetCustomBgm(null);
                SyncMenuState();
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
                Text = "드래곤볼 Z 데스크톱 배틀 (우클릭: 장면/BGM 메뉴)",
                ContextMenuStrip = menu,
                Visible = true,
            };
            _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(() => _director?.Reset());
            SyncMenuState();
        }

        private void AddModeItem(WinForms.ToolStripMenuItem parent, BattleMode mode, string label)
        {
            var item = new WinForms.ToolStripMenuItem(label, null, (_, _) => Dispatcher.Invoke(() => SwitchMode(mode)));
            _modeItems.Add((mode, item));
            parent.DropDownItems.Add(item);
        }

        private void SwitchMode(BattleMode mode)
        {
            _audio.SaveMode(mode);
            _director?.SetMode(mode);
            SyncMenuState();
        }

        private void SyncMenuState()
        {
            var activeMode = _director?.Mode ?? _audio.SavedMode;
            foreach (var (m, item) in _modeItems)
                item.Checked = (m == activeMode);

            if (_bgmMuteItem != null) _bgmMuteItem.Checked = !_audio.BgmMuted;
            if (_sfxMuteItem != null) _sfxMuteItem.Checked = !_audio.SfxMuted;
            if (_resetBgmItem != null) _resetBgmItem.Enabled = !string.IsNullOrWhiteSpace(_audio.CustomBgmPath);

            double cur = _audio.BgmVolume;
            foreach (var (vol, item) in _volItems)
                item.Checked = Math.Abs(cur - vol) < 0.13;
        }

        private void PickCustomBgm()
        {
            var dlg = new OpenFileDialog
            {
                Title = "드래곤볼 Z 데스크톱 배틀 - BGM 파일 선택",
                Filter = "오디오 파일 (*.mp3;*.wav;*.m4a;*.wma)|*.mp3;*.wav;*.m4a;*.wma|모든 파일 (*.*)|*.*",
                CheckFileExists = true,
            };
            if (!string.IsNullOrWhiteSpace(_audio.CustomBgmPath))
            {
                string? dir = Path.GetDirectoryName(_audio.CustomBgmPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
            }
            if (dlg.ShowDialog() == true)
            {
                _audio.SetCustomBgm(dlg.FileName);
                SyncMenuState();
            }
        }

        private void ToggleBgmMute() { _audio.ToggleBgmMute(); SyncMenuState(); }
        private void ToggleSfxMute() { _audio.ToggleSfxMute(); SyncMenuState(); }

        private void TogglePause()
        {
            _paused = !_paused;
            _audio.SetPaused(_paused);
            if (_pauseMenuItem != null) _pauseMenuItem.Text = _paused ? "재개 (Ctrl+Alt+P)" : "일시정지 (Ctrl+Alt+P)";
            if (!_paused) { _lastTick = _clock.Elapsed; _accumulator = 0; }
        }

        private static Drawing.Icon LoadTrayIcon()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using var stream = asm.GetManifestResourceStream("DragonBallBattle.Assets.app.ico");
                if (stream != null) return new Drawing.Icon(stream);
            }
            catch { }
            return Drawing.SystemIcons.Application;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _director = new BattleDirector(StageCanvas, _library, ActualWidth, ActualHeight, _audio, _audio.SavedMode);
            SyncMenuState();
            _audio.StartBgm();
            _clock.Start();
            _lastTick = _clock.Elapsed;
            CompositionTarget.Rendering += OnRendering;
        }

        private void OnRendering(object? sender, EventArgs e)
        {
            TimeSpan now = _clock.Elapsed;
            double dt = (now - _lastTick).TotalSeconds;
            _lastTick = now;
            if (_paused) return;

            _accumulator += dt;
            double step = BattleConfig.TargetFps > 0 ? 1.0 / BattleConfig.TargetFps : 0;
            if (_accumulator < step) return;

            double elapsed = Math.Min(_accumulator, 0.08);
            _accumulator = 0;
            _director?.Update(elapsed);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_HOTKEY)
            {
                switch (wParam.ToInt32())
                {
                    case HotkeyQuit: Close(); break;
                    case HotkeyRestart: _director?.Reset(); break;
                    case HotkeyPause: TogglePause(); break;
                    case HotkeyMuteBgm: ToggleBgmMute(); break;
                    case HotkeyModeAuto: SwitchMode(BattleMode.AutoCycle); break;
                    case HotkeyModeNamek: SwitchMode(BattleMode.NamekFrieza); break;
                    case HotkeyModeCell: SwitchMode(BattleMode.CellGame); break;
                    case HotkeyModeBuu: SwitchMode(BattleMode.BuuGotenks); break;
                }
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void OnClosed(object? sender, EventArgs e)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            CompositionTarget.Rendering -= OnRendering;
            if (_hwnd != IntPtr.Zero)
            {
                foreach (int id in new[] { HotkeyQuit, HotkeyRestart, HotkeyPause, HotkeyMuteBgm, HotkeyModeAuto, HotkeyModeNamek, HotkeyModeCell, HotkeyModeBuu })
                    Native.UnregisterHotKey(_hwnd, id);
            }
            _source?.RemoveHook(WndProc);
            _audio.Dispose();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.ContextMenuStrip?.Dispose();
                _trayIcon.Icon?.Dispose();
                _trayIcon.Dispose();
                _trayIcon = null;
            }
        }
    }
}
