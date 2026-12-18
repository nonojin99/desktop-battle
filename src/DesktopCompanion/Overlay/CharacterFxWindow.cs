using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using DesktopCompanion.Win32;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfImage = System.Windows.Controls.Image;
using WpfPoint = System.Windows.Point;

namespace DesktopCompanion.Overlay;

/// <summary>
/// Click-through companion aura and speed-afterimage window paired with a CharacterWindow.
/// Synchronized atomically with its CharacterWindow via BeginDeferWindowPos/DeferWindowPos/EndDeferWindowPos
/// so translucent SSJ golden aura glow never intercepts clicks.
/// </summary>
internal sealed class CharacterFxWindow : Window
{
    private const double PaddingDip = 28.0;

    private readonly Canvas _canvas;
    private readonly Ellipse _outerGlow;
    private readonly Ellipse _innerGlow;
    private readonly Polygon _flameLeft;
    private readonly Polygon _flameCenter;
    private readonly Polygon _flameRight;
    private readonly WpfImage _afterimage;
    private readonly ScaleTransform _afterimageScale;

    private nint _hwnd;
    private bool _isShown;
    private bool _closed;
    private double _spriteWidthDip = 144.0;
    private double _spriteHeightDip = 144.0;
    private uint _accentArgb = 0xFFFFD54Fu;

    public nint Handle => _hwnd;

    public double PaddingPixels(double dpiScale) => PaddingDip * Math.Max(0.5, dpiScale);

    public CharacterFxWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = WpfBrushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000;
        Top = -32000;

        _canvas = new Canvas
        {
            Background = WpfBrushes.Transparent,
            IsHitTestVisible = false
        };

        _outerGlow = new Ellipse { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        _innerGlow = new Ellipse { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        _flameLeft = new Polygon { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        _flameCenter = new Polygon { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        _flameRight = new Polygon { IsHitTestVisible = false, Visibility = Visibility.Collapsed };

        _afterimageScale = new ScaleTransform(1.0, 1.0);
        _afterimage = new WpfImage
        {
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            RenderTransformOrigin = new WpfPoint(0.5, 0.5),
            RenderTransform = _afterimageScale
        };

        _canvas.Children.Add(_outerGlow);
        _canvas.Children.Add(_innerGlow);
        _canvas.Children.Add(_flameLeft);
        _canvas.Children.Add(_flameCenter);
        _canvas.Children.Add(_flameRight);
        _canvas.Children.Add(_afterimage);

        Content = _canvas;
        SetSpriteSizeDip(144.0, 144.0);
        SetAccentArgb(0xFFFFD54Fu);

        SourceInitialized += OnSourceInitialized;
        DpiChanged += (_, _) => SetSpriteSizeDip(_spriteWidthDip, _spriteHeightDip);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == 0)
        {
            return;
        }

        long exStyle = User32.GetWindowLongPtr(_hwnd, NativeConstants.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeConstants.WS_EX_TRANSPARENT | NativeConstants.WS_EX_TOOLWINDOW | NativeConstants.WS_EX_NOACTIVATE;
        User32.SetWindowLongPtr(_hwnd, NativeConstants.GWL_EXSTYLE, new nint(exStyle));
    }

    public void SetSpriteSizeDip(double spriteWidthDip, double spriteHeightDip)
    {
        _spriteWidthDip = Math.Max(32.0, spriteWidthDip);
        _spriteHeightDip = Math.Max(32.0, spriteHeightDip);
        Width = _spriteWidthDip + (PaddingDip * 2.0);
        Height = _spriteHeightDip + (PaddingDip * 2.0);
        _canvas.Width = Width;
        _canvas.Height = Height;

        _afterimage.Width = _spriteWidthDip;
        _afterimage.Height = _spriteHeightDip;
        Canvas.SetLeft(_afterimage, PaddingDip);
        Canvas.SetTop(_afterimage, PaddingDip);
    }

    public void SetAccentArgb(uint argb)
    {
        _accentArgb = argb;
        byte r = (byte)((argb >> 16) & 0xFF);
        byte g = (byte)((argb >> 8) & 0xFF);
        byte b = (byte)(argb & 0xFF);

        var outerBrush = new SolidColorBrush(WpfColor.FromArgb(46, r, g, b));
        outerBrush.Freeze();
        var outerStroke = new SolidColorBrush(WpfColor.FromArgb(145, r, g, b));
        outerStroke.Freeze();

        var innerBrush = new SolidColorBrush(WpfColor.FromArgb(62, 255, 250, 196));
        innerBrush.Freeze();

        var flameBrush = new SolidColorBrush(WpfColor.FromArgb(95, r, g, b));
        flameBrush.Freeze();

        _outerGlow.Fill = outerBrush;
        _outerGlow.Stroke = outerStroke;
        _outerGlow.StrokeThickness = 1.8;
        _innerGlow.Fill = innerBrush;
        _flameLeft.Fill = flameBrush;
        _flameCenter.Fill = flameBrush;
        _flameRight.Fill = flameBrush;
    }

    public void UpdateAura(
        double timeSec,
        bool showAura,
        double intensity,
        ImageSource? afterimageFrame,
        bool facingLeft,
        double afterimageOffsetDipX,
        double afterimageOpacity)
    {
        if (_closed)
        {
            return;
        }

        bool needVisible = showAura || (afterimageFrame is not null && afterimageOpacity > 0.02);
        if (!needVisible)
        {
            HideFx();
            return;
        }

        EnsureShown();

        double cx = Width * 0.5;
        double baseY = Height - PaddingDip - (_spriteHeightDip * 0.08);
        double pulse = 1.0 + (0.08 * Math.Sin(timeSec * 11.0)) + (0.05 * Math.Cos(timeSec * 19.0));
        double scale = Math.Clamp(intensity, 0.35, 1.6) * pulse;

        if (showAura)
        {
            double ow = _spriteWidthDip * 0.72 * scale;
            double oh = _spriteHeightDip * 0.90 * scale;
            _outerGlow.Width = ow;
            _outerGlow.Height = oh;
            Canvas.SetLeft(_outerGlow, cx - (ow * 0.5));
            Canvas.SetTop(_outerGlow, baseY - oh + 6.0);
            _outerGlow.Opacity = Math.Clamp(0.45 * intensity, 0.15, 0.75);
            _outerGlow.Visibility = Visibility.Visible;

            double iw = ow * 0.68;
            double ih = oh * 0.74;
            _innerGlow.Width = iw;
            _innerGlow.Height = ih;
            Canvas.SetLeft(_innerGlow, cx - (iw * 0.5));
            Canvas.SetTop(_innerGlow, baseY - ih + 2.0);
            _innerGlow.Opacity = Math.Clamp(0.35 * intensity, 0.12, 0.55);
            _innerGlow.Visibility = Visibility.Visible;

            UpdateFlame(_flameCenter, cx, baseY, 18.0 * scale, (_spriteHeightDip * 0.95) * scale, Math.Sin(timeSec * 17.0) * 6.0);
            UpdateFlame(_flameLeft, cx - (22.0 * scale), baseY, 13.0 * scale, (_spriteHeightDip * 0.74) * scale, -8.0 + Math.Cos(timeSec * 14.0) * 4.0);
            UpdateFlame(_flameRight, cx + (22.0 * scale), baseY, 13.0 * scale, (_spriteHeightDip * 0.74) * scale, 8.0 + Math.Sin(timeSec * 15.0) * 4.0);
        }
        else
        {
            _outerGlow.Visibility = Visibility.Collapsed;
            _innerGlow.Visibility = Visibility.Collapsed;
            _flameLeft.Visibility = Visibility.Collapsed;
            _flameCenter.Visibility = Visibility.Collapsed;
            _flameRight.Visibility = Visibility.Collapsed;
        }

        if (afterimageFrame is not null && afterimageOpacity > 0.02)
        {
            _afterimage.Source = afterimageFrame;
            _afterimage.Opacity = Math.Clamp(afterimageOpacity, 0.0, 0.45);
            _afterimageScale.ScaleX = facingLeft ? -1.0 : 1.0;
            Canvas.SetLeft(_afterimage, PaddingDip + Math.Clamp(afterimageOffsetDipX, -24.0, 24.0));
            Canvas.SetTop(_afterimage, PaddingDip);
            _afterimage.Visibility = Visibility.Visible;
        }
        else
        {
            _afterimage.Visibility = Visibility.Collapsed;
        }
    }

    private static void UpdateFlame(Polygon poly, double baseX, double baseY, double halfW, double height, double tipSway)
    {
        PointCollection pts = poly.Points;
        if (pts.Count != 5)
        {
            pts.Clear();
            pts.Add(new WpfPoint(baseX - halfW, baseY));
            pts.Add(new WpfPoint(baseX - (halfW * 0.75), baseY - (height * 0.55)));
            pts.Add(new WpfPoint(baseX + tipSway, baseY - height));
            pts.Add(new WpfPoint(baseX + (halfW * 0.75), baseY - (height * 0.55)));
            pts.Add(new WpfPoint(baseX + halfW, baseY));
        }
        else
        {
            pts[0] = new WpfPoint(baseX - halfW, baseY);
            pts[1] = new WpfPoint(baseX - (halfW * 0.75), baseY - (height * 0.55));
            pts[2] = new WpfPoint(baseX + tipSway, baseY - height);
            pts[3] = new WpfPoint(baseX + (halfW * 0.75), baseY - (height * 0.55));
            pts[4] = new WpfPoint(baseX + halfW, baseY);
        }

        poly.Visibility = Visibility.Visible;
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

    public void HideFx()
    {
        if (_closed || !_isShown)
        {
            return;
        }

        Hide();
        _isShown = false;
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        base.OnClosed(e);
    }
}
