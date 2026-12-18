using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Shell;
using DesktopCompanion.Win32;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfImage = System.Windows.Controls.Image;
using WpfPoint = System.Windows.Point;

namespace DesktopCompanion.Overlay;

/// <summary>
/// Small layered WPF window hosting one character sprite.
/// Keeps WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE (NO WS_EX_TRANSPARENT normally) so alpha-0 pixels
/// pass clicks through at OS level while opaque sprite pixels capture drag/click/double-click/right-click.
/// Returns MA_NOACTIVATE on WM_MOUSEACTIVATE so user interaction never steals foreground focus.
/// </summary>
internal sealed class CharacterWindow : Window
{
    private readonly WpfImage _spriteImage;
    private readonly ScaleTransform _flipTransform;
    private readonly RotateTransform _tiltTransform;
    private readonly TranslateTransform _bobTransform;
    private readonly Func<IReadOnlyList<SkinDefinition>> _skinsProvider;

    private nint _hwnd;
    private HwndSource? _hwndSource;
    private bool _ghostMode;
    private bool _isDragging;
    private bool _isShown;
    private bool _closed;
    private double _grabOffsetPxX;
    private double _grabOffsetPxY;
    private double _lastScale = 1.0;
    private double _footAnchorRatio = 0.92;
    private double _spriteWidthDip = 144.0;
    private double _spriteHeightDip = 144.0;
    private PxPoint _lastFeetPx;
    private bool _hasPositioned;
    private CharacterFxWindow? _lastFxWindow;
    private bool _fxWasVisible;

    public nint Handle => _hwnd;

    public double SpriteWidthDip => _spriteWidthDip;

    public double SpriteHeightDip => _spriteHeightDip;

    public bool IsGhostMode => _ghostMode;

    public event Action<PxPoint>? DragStarted;
    public event Action<PxPoint>? DragMoved;
    public event Action? DragEnded;
    public event Action? DoubleClicked;
    public event Action<string>? SkinSelected;
    public event Action? CelebrateRequested;
    public event Action? GhostToggleRequested;
    public event Action? QuitRequested;

    public CharacterWindow(Func<IReadOnlyList<SkinDefinition>> skinsProvider)
    {
        _skinsProvider = skinsProvider ?? throw new ArgumentNullException(nameof(skinsProvider));

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = WpfBrushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000;
        Top = -32000;

        _flipTransform = new ScaleTransform(1.0, 1.0);
        _tiltTransform = new RotateTransform(0.0);
        _bobTransform = new TranslateTransform(0.0, 0.0);

        var transforms = new TransformGroup();
        transforms.Children.Add(_flipTransform);
        transforms.Children.Add(_tiltTransform);
        transforms.Children.Add(_bobTransform);

        _spriteImage = new WpfImage
        {
            Stretch = Stretch.Uniform,
            RenderTransformOrigin = new WpfPoint(0.5, 0.5),
            RenderTransform = transforms
        };
        RenderOptions.SetBitmapScalingMode(_spriteImage, BitmapScalingMode.HighQuality);

        Content = _spriteImage;
        SetSpriteSizeDip(144.0, 144.0);

        SourceInitialized += OnSourceInitialized;
        DpiChanged += OnWindowDpiChanged;
        MouseLeftButtonDown += OnMouseLeftButtonDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseLeftButtonUp;
        LostMouseCapture += OnLostMouseCapture;
        MouseRightButtonUp += OnMouseRightButtonUp;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == 0)
        {
            return;
        }

        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);

        ApplyExtendedStyles();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeConstants.WM_MOUSEACTIVATE)
        {
            handled = true;
            return new nint(NativeConstants.MA_NOACTIVATE);
        }

        // Do NOT swallow WM_DPICHANGED: let WPF update HwndTarget DPI scale,
        // then re-snap exact ScreenPx geometry in OnWindowDpiChanged and next tick.
        return 0;
    }

    private void OnWindowDpiChanged(object sender, System.Windows.DpiChangedEventArgs e)
    {
        _lastScale = e.NewDpi.DpiScaleX > 0.0 ? e.NewDpi.DpiScaleX : 1.0;
        Width = _spriteWidthDip;
        Height = _spriteHeightDip;
        _spriteImage.Width = _spriteWidthDip;
        _spriteImage.Height = _spriteHeightDip;

        if (_hasPositioned && !_closed && _hwnd != 0)
        {
            PositionSynchronizedPx(_lastFeetPx, _footAnchorRatio, _lastScale, _lastFxWindow, reassertTopmost: false);
        }
    }

    public void SetSpriteSizeDip(double widthDip, double heightDip)
    {
        _spriteWidthDip = Math.Max(32.0, widthDip);
        _spriteHeightDip = Math.Max(32.0, heightDip);
        Width = _spriteWidthDip;
        Height = _spriteHeightDip;
        _spriteImage.Width = _spriteWidthDip;
        _spriteImage.Height = _spriteHeightDip;
    }

    public void UpdateVisual(ImageSource frame, bool facingLeft, double tiltDegrees, double bobOffsetDipY)
    {
        if (!ReferenceEquals(_spriteImage.Source, frame))
        {
            _spriteImage.Source = frame;
        }

        double sx = facingLeft ? -1.0 : 1.0;
        if (Math.Abs(_flipTransform.ScaleX - sx) > 0.01)
        {
            _flipTransform.ScaleX = sx;
        }

        _tiltTransform.Angle = tiltDegrees;
        _bobTransform.Y = bobOffsetDipY;
    }

    public void SetGhostMode(bool ghost)
    {
        if (_ghostMode == ghost)
        {
            return;
        }

        _ghostMode = ghost;
        Opacity = ghost ? 0.45 : 1.0;
        ApplyExtendedStyles();
    }

    public void EnsureShown()
    {
        if (_closed || _isShown)
        {
            return;
        }

        Show();
        _isShown = true;
    }

    public void HideCharacter()
    {
        if (_closed || !_isShown)
        {
            return;
        }

        if (_isDragging)
        {
            ReleaseMouseCapture();
            _isDragging = false;
            DragEnded?.Invoke();
        }

        Hide();
        _isShown = false;
    }

    /// <summary>
    /// Atomically positions CharacterWindow and its companion CharacterFxWindow in ScreenPx
    /// using BeginDeferWindowPos / DeferWindowPos / EndDeferWindowPos so aura glow stays lockstep.
    /// Always computes pixel size from stored logical DIP dimensions to prevent mixed-DPI feedback loops.
    /// </summary>
    public void PositionSynchronizedPx(
        PxPoint feetPx,
        double footAnchorRatio,
        double dpiScale,
        CharacterFxWindow? fxWindow,
        bool reassertTopmost = false)
    {
        if (_closed || _hwnd == 0)
        {
            return;
        }

        double scale = Math.Max(0.5, dpiScale);
        _lastScale = scale;
        _footAnchorRatio = Math.Clamp(footAnchorRatio, 0.5, 1.0);
        _lastFeetPx = feetPx;
        _lastFxWindow = fxWindow;
        _hasPositioned = true;

        int charW = Math.Max(32, (int)Math.Round(_spriteWidthDip * scale));
        int charH = Math.Max(32, (int)Math.Round(_spriteHeightDip * scale));
        int charX = (int)Math.Round(feetPx.X - (charW * 0.5));
        int charY = (int)Math.Round(feetPx.Y - (charH * _footAnchorRatio));

        bool hasFx = fxWindow is not null && fxWindow.Handle != 0 && fxWindow.IsVisible;
        bool updateZ = reassertTopmost || (hasFx && !_fxWasVisible);
        _fxWasVisible = hasFx;

        uint flags = NativeConstants.SWP_NOACTIVATE | NativeConstants.SWP_NOOWNERZORDER;
        if (!updateZ)
        {
            flags |= NativeConstants.SWP_NOZORDER;
        }

        if (!hasFx)
        {
            User32.SetWindowPos(_hwnd, NativeConstants.HWND_TOPMOST, charX, charY, charW, charH, flags);
            return;
        }

        int padPx = (int)Math.Round(fxWindow!.PaddingPixels(scale));
        int fxX = charX - padPx;
        int fxY = charY - padPx;
        int fxW = charW + (padPx * 2);
        int fxH = charH + (padPx * 2);

        nint hdwp = User32.BeginDeferWindowPos(2);
        if (hdwp != 0)
        {
            // Order CharacterWindow topmost and companion FX immediately behind it.
            hdwp = User32.DeferWindowPos(hdwp, _hwnd, NativeConstants.HWND_TOPMOST, charX, charY, charW, charH, flags);
            if (hdwp != 0)
            {
                hdwp = User32.DeferWindowPos(hdwp, fxWindow.Handle, _hwnd, fxX, fxY, fxW, fxH, flags);
            }

            if (hdwp != 0)
            {
                User32.EndDeferWindowPos(hdwp);
                return;
            }
        }

        // Fallback if DeferWindowPos failed.
        User32.SetWindowPos(_hwnd, NativeConstants.HWND_TOPMOST, charX, charY, charW, charH, flags);
        User32.SetWindowPos(fxWindow.Handle, _hwnd, fxX, fxY, fxW, fxH, flags);
    }

    private void ApplyExtendedStyles()
    {
        if (_hwnd == 0)
        {
            return;
        }

        long exStyle = User32.GetWindowLongPtr(_hwnd, NativeConstants.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeConstants.WS_EX_TOOLWINDOW | NativeConstants.WS_EX_NOACTIVATE;
        if (_ghostMode)
        {
            exStyle |= NativeConstants.WS_EX_TRANSPARENT;
        }
        else
        {
            exStyle &= ~NativeConstants.WS_EX_TRANSPARENT;
        }

        User32.SetWindowLongPtr(_hwnd, NativeConstants.GWL_EXSTYLE, new nint(exStyle));
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount >= 2)
        {
            e.Handled = true;
            DoubleClicked?.Invoke();
            return;
        }

        if (!User32.GetCursorPos(out POINT pt))
        {
            return;
        }

        // Compute grab offset relative to bottom-center feet anchor in ScreenPx.
        WpfPoint localDip = e.GetPosition(this);
        double halfW = _spriteWidthDip * 0.5;
        double footY = _spriteHeightDip * _footAnchorRatio;
        _grabOffsetPxX = (localDip.X - halfW) * _lastScale;
        _grabOffsetPxY = (localDip.Y - footY) * _lastScale;

        _isDragging = true;
        CaptureMouse();
        DragStarted?.Invoke(new PxPoint(pt.X - _grabOffsetPxX, pt.Y - _grabOffsetPxY));
        e.Handled = true;
    }

    private void OnMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        if (User32.GetCursorPos(out POINT pt))
        {
            DragMoved?.Invoke(new PxPoint(pt.X - _grabOffsetPxX, pt.Y - _grabOffsetPxY));
        }
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        ReleaseMouseCapture();
        DragEnded?.Invoke();
        e.Handled = true;
    }

    private void OnLostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        DragEnded?.Invoke();
    }

    private void OnMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var menu = new ContextMenu();

        var skinRoot = new MenuItem { Header = "스킨 변경 (Switch Skin)" };
        IReadOnlyList<SkinDefinition> skins = _skinsProvider();
        for (int i = 0; i < skins.Count; i++)
        {
            SkinDefinition skin = skins[i];
            var item = new MenuItem { Header = skin.DisplayName };
            string skinId = skin.Id;
            item.Click += (_, _) => SkinSelected?.Invoke(skinId);
            skinRoot.Items.Add(item);
        }

        menu.Items.Add(skinRoot);

        var celebrate = new MenuItem { Header = "소환 / 파워업 (Summon / Celebrate)" };
        celebrate.Click += (_, _) => CelebrateRequested?.Invoke();
        menu.Items.Add(celebrate);

        var ghost = new MenuItem
        {
            Header = "고스트 모드 (Ghost Mode)",
            IsCheckable = true,
            IsChecked = _ghostMode
        };
        ghost.Click += (_, _) => GhostToggleRequested?.Invoke();
        menu.Items.Add(ghost);

        menu.Items.Add(new Separator());

        var quit = new MenuItem { Header = "종료 (Quit)" };
        quit.Click += (_, _) => QuitRequested?.Invoke();
        menu.Items.Add(quit);

        menu.PlacementTarget = this;
        menu.IsOpen = true;
        e.Handled = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _hwndSource?.RemoveHook(WndProc);
        base.OnClosed(e);
    }
}
