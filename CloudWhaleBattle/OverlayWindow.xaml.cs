using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using CloudWhaleBattle.Battle;
using CloudWhaleBattle.Engine;

namespace CloudWhaleBattle
{
    /// <summary>
    /// 작업 영역 전체를 덮는 투명·최상위·클릭 통과 창.
    /// 단축키: Ctrl+Alt+Q 종료, Ctrl+Alt+R 처음부터 다시.
    /// </summary>
    public partial class OverlayWindow : Window
    {
        private const int HotkeyQuit = 1;
        private const int HotkeyRestart = 2;

        private readonly SpriteLibrary _library;
        private readonly Stopwatch _clock = new();
        private TimeSpan _lastTick;
        private double _accumulator;
        private BattleDirector? _director;
        private HwndSource? _source;

        public OverlayWindow(SpriteLibrary library)
        {
            _library = library;
            InitializeComponent();

            // 작업 표시줄을 뺀 영역. 창 바닥 = 작업 표시줄 위 가장자리라서 기사들이 그 위에 섭니다.
            Rect area = SystemParameters.WorkArea;
            Left = area.Left;
            Top = area.Top;
            Width = area.Width;
            Height = area.Height;

            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            Closed += OnClosed;
        }

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            Native.MakeClickThroughOverlay(hwnd);

            _source = HwndSource.FromHwnd(hwnd);
            _source.AddHook(WndProc);
            uint mods = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT;
            Native.RegisterHotKey(hwnd, HotkeyQuit, mods, 0x51);    // Q
            Native.RegisterHotKey(hwnd, HotkeyRestart, mods, 0x52); // R
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _director = new BattleDirector(StageCanvas, _library, ActualWidth, ActualHeight);
            _clock.Start();
            _lastTick = _clock.Elapsed;
            // DispatcherTimer 대신 렌더 루프에 맞춰 경과 시간으로 진행합니다.
            CompositionTarget.Rendering += OnRendering;
        }

        private void OnRendering(object? sender, EventArgs e)
        {
            TimeSpan now = _clock.Elapsed;
            double dt = (now - _lastTick).TotalSeconds;
            _lastTick = now;

            _accumulator += dt;
            double step = BattleConfig.TargetFps > 0 ? 1.0 / BattleConfig.TargetFps : 0;
            if (_accumulator < step) return; // 화면을 바꾸지 않으면 WPF도 다시 그리지 않아요.

            double elapsed = Math.Min(_accumulator, 0.1); // 창이 멈췄다 돌아와도 순간이동 방지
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
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void OnClosed(object? sender, EventArgs e)
        {
            CompositionTarget.Rendering -= OnRendering;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            Native.UnregisterHotKey(hwnd, HotkeyQuit);
            Native.UnregisterHotKey(hwnd, HotkeyRestart);
            _source?.RemoveHook(WndProc);
        }
    }
}
