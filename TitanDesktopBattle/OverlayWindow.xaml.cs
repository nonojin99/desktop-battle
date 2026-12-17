using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using TitanDesktopBattle.Battle;
using TitanDesktopBattle.Engine;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace TitanDesktopBattle
{
    /// <summary>
    /// 작업 영역 전체를 덮는 투명·최상위·클릭 투과 오버레이 창.
    /// - 단축키: Ctrl+Alt+Q 종료 / Ctrl+Alt+R 처음부터 다시 / Ctrl+Alt+P 일시정지·재개
    /// - 시스템 트레이 아이콘 우클릭 메뉴로도 프롬프트 없이 간편 제어 가능
    /// </summary>
    public partial class OverlayWindow : Window
    {
        private const int HotkeyQuit = 1;
        private const int HotkeyRestart = 2;
        private const int HotkeyPause = 3;

        private readonly SpriteLibrary _library;
        private readonly Stopwatch _clock = new();
        private TimeSpan _lastTick;
        private double _accumulator;
        private bool _paused;
        private BattleDirector? _director;
        private HwndSource? _source;
        private IntPtr _hwnd;
        private WinForms.NotifyIcon? _trayIcon;
        private WinForms.ToolStripMenuItem? _pauseMenuItem;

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
            // 작업 표시줄을 뺀 작업 영역 (창 바닥 = 작업 표시줄 위 가장자리)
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
                _director = new BattleDirector(StageCanvas, _library, ActualWidth, ActualHeight, QueryWindowAnchors);
            });
        }

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.MakeClickThroughOverlay(_hwnd);

            _source = HwndSource.FromHwnd(_hwnd);
            _source.AddHook(WndProc);

            uint mods = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT;
            Native.RegisterHotKey(_hwnd, HotkeyQuit, mods, 0x51);    // Q
            Native.RegisterHotKey(_hwnd, HotkeyRestart, mods, 0x52); // R
            Native.RegisterHotKey(_hwnd, HotkeyPause, mods, 0x50);   // P

            SetupTrayIcon();
        }

        private void SetupTrayIcon()
        {
            Drawing.Icon icon = LoadTrayIcon();
            var menu = new WinForms.ContextMenuStrip();

            var titleItem = new WinForms.ToolStripMenuItem("진격의 거인 데스크톱 배틀") { Enabled = false };
            var restartItem = new WinForms.ToolStripMenuItem("처음부터 다시 (Ctrl+Alt+R)", null, (_, _) => Dispatcher.Invoke(() => _director?.Reset()));
            _pauseMenuItem = new WinForms.ToolStripMenuItem("일시정지 (Ctrl+Alt+P)", null, (_, _) => Dispatcher.Invoke(TogglePause));
            var quitItem = new WinForms.ToolStripMenuItem("종료 (Ctrl+Alt+Q)", null, (_, _) => Dispatcher.Invoke(Close));

            menu.Items.Add(titleItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add(restartItem);
            menu.Items.Add(_pauseMenuItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add(quitItem);

            _trayIcon = new WinForms.NotifyIcon
            {
                Icon = icon,
                Text = "진격의 거인 데스크톱 배틀 (우클릭: 메뉴)",
                ContextMenuStrip = menu,
                Visible = true,
            };
            _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(() => _director?.Reset());
        }

        private static Drawing.Icon LoadTrayIcon()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using var stream = asm.GetManifestResourceStream("TitanDesktopBattle.Assets.app.ico");
                if (stream != null) return new Drawing.Icon(stream);
            }
            catch { }
            return Drawing.SystemIcons.Application;
        }

        private void TogglePause()
        {
            _paused = !_paused;
            if (_pauseMenuItem != null)
                _pauseMenuItem.Text = _paused ? "재개 (Ctrl+Alt+P)" : "일시정지 (Ctrl+Alt+P)";
            if (!_paused)
            {
                _lastTick = _clock.Elapsed;
                _accumulator = 0;
            }
        }

        private IReadOnlyList<Point> QueryWindowAnchors()
        {
            if (_hwnd == IntPtr.Zero) return Array.Empty<Point>();
            var ps = PresentationSource.FromVisual(this);
            Matrix fromDevice = ps?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            return Native.GetOpenWindowAnchors(_hwnd, fromDevice, Left, Top, ActualWidth, ActualHeight);
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _director = new BattleDirector(StageCanvas, _library, ActualWidth, ActualHeight, QueryWindowAnchors);
            _clock.Start();
            _lastTick = _clock.Elapsed;
            // CompositionTarget.Rendering + Stopwatch 델타 타임 루프 (60fps 부드러운 입체기동)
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
                int id = wParam.ToInt32();
                if (id == HotkeyQuit) Close();
                else if (id == HotkeyRestart) _director?.Reset();
                else if (id == HotkeyPause) TogglePause();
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
                Native.UnregisterHotKey(_hwnd, HotkeyQuit);
                Native.UnregisterHotKey(_hwnd, HotkeyRestart);
                Native.UnregisterHotKey(_hwnd, HotkeyPause);
            }
            _source?.RemoveHook(WndProc);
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
