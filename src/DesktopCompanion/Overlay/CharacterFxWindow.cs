using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using DesktopCompanion.Core.Ambient;
using DesktopCompanion.Win32;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfImage = System.Windows.Controls.Image;
using WpfPath = System.Windows.Shapes.Path;
using WpfPoint = System.Windows.Point;

namespace DesktopCompanion.Overlay;

/// <summary>
/// Click-through companion aura, speed-afterimage, and lightweight zero-shader ambient
/// status badge/emote window paired with a CharacterWindow.
/// Synchronized atomically with its CharacterWindow via BeginDeferWindowPos/DeferWindowPos/EndDeferWindowPos
/// so translucent SSJ golden aura glow and status badges never intercept clicks.
/// </summary>
internal sealed class CharacterFxWindow : Window
{
    private const double PaddingDip = 28.0;
    private const double BadgeSizeDip = 32.0;

    private readonly Canvas _canvas;
    private readonly Ellipse _outerGlow;
    private readonly Ellipse _innerGlow;
    private readonly Polygon _flameLeft;
    private readonly Polygon _flameCenter;
    private readonly Polygon _flameRight;
    private readonly WpfImage _afterimage;
    private readonly ScaleTransform _afterimageScale;

    // Lightweight zero-shader vector reaction badge elements (upper-right padding zone).
    private readonly Canvas _badgeCanvas;
    private readonly Ellipse _badgeBackdrop;
    private readonly Canvas _iconOverheat;
    private readonly Canvas _iconMemory;
    private readonly Canvas _iconTired;
    private readonly Canvas _iconPower;
    private readonly Canvas _iconSnow;
    private readonly Canvas _iconThunder;
    private readonly Canvas _iconRain;

    private nint _hwnd;
    private bool _isShown;
    private bool _closed;
    private double _spriteWidthDip = 144.0;
    private double _spriteHeightDip = 144.0;
    private uint _accentArgb = 0xFFFFD54Fu;

    private AmbientReactionKind _activeBadgeKind = AmbientReactionKind.None;
    private double _badgeStartedAtSec;
    private double _badgeExpiresAtSec;

    public nint Handle => _hwnd;

    public bool HasActiveBadge => _activeBadgeKind != AmbientReactionKind.None;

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

        _badgeBackdrop = new Ellipse
        {
            Width = BadgeSizeDip,
            Height = BadgeSizeDip,
            Fill = CreateFrozenBrush(215, 24, 28, 38),
            Stroke = CreateFrozenBrush(235, 255, 213, 79),
            StrokeThickness = 1.8,
            IsHitTestVisible = false
        };

        _iconOverheat = BuildOverheatIcon();
        _iconMemory = BuildMemoryIcon();
        _iconTired = BuildTiredIcon();
        _iconPower = BuildPowerIcon();
        _iconSnow = BuildSnowIcon();
        _iconThunder = BuildThunderIcon();
        _iconRain = BuildRainIcon();

        _badgeCanvas = new Canvas
        {
            Width = BadgeSizeDip,
            Height = BadgeSizeDip,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        _badgeCanvas.Children.Add(_badgeBackdrop);
        _badgeCanvas.Children.Add(_iconOverheat);
        _badgeCanvas.Children.Add(_iconMemory);
        _badgeCanvas.Children.Add(_iconTired);
        _badgeCanvas.Children.Add(_iconPower);
        _badgeCanvas.Children.Add(_iconSnow);
        _badgeCanvas.Children.Add(_iconThunder);
        _badgeCanvas.Children.Add(_iconRain);

        _canvas.Children.Add(_outerGlow);
        _canvas.Children.Add(_innerGlow);
        _canvas.Children.Add(_flameLeft);
        _canvas.Children.Add(_flameCenter);
        _canvas.Children.Add(_flameRight);
        _canvas.Children.Add(_afterimage);
        _canvas.Children.Add(_badgeCanvas);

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

        PositionBadge(0.0);
    }

    public void SetAccentArgb(uint argb)
    {
        _accentArgb = argb;
        byte r = (byte)((argb >> 16) & 0xFF);
        byte g = (byte)((argb >> 8) & 0xFF);
        byte b = (byte)(argb & 0xFF);

        SolidColorBrush outerBrush = CreateFrozenBrush(46, r, g, b);
        SolidColorBrush outerStroke = CreateFrozenBrush(145, r, g, b);
        SolidColorBrush innerBrush = CreateFrozenBrush(62, 255, 250, 196);
        SolidColorBrush flameBrush = CreateFrozenBrush(95, r, g, b);

        _outerGlow.Fill = outerBrush;
        _outerGlow.Stroke = outerStroke;
        _outerGlow.StrokeThickness = 1.8;
        _innerGlow.Fill = innerBrush;
        _flameLeft.Fill = flameBrush;
        _flameCenter.Fill = flameBrush;
        _flameRight.Fill = flameBrush;
    }

    /// <summary>
    /// Displays a lightweight zero-shader vector status badge/emote above the character for <paramref name="durationSec"/>.
    /// </summary>
    public void ShowReactionBadge(AmbientReactionKind kind, double durationSec, double currentTimeSec)
    {
        if (_closed)
        {
            return;
        }

        if (kind == AmbientReactionKind.None || durationSec <= 0.05)
        {
            ClearReactionBadge();
            return;
        }

        _activeBadgeKind = kind;
        _badgeStartedAtSec = currentTimeSec;
        _badgeExpiresAtSec = currentTimeSec + Math.Clamp(durationSec, 0.5, 10.0);

        ApplyActiveBadgeVisual(kind);
        PositionBadge(0.0);
        _badgeCanvas.Opacity = 1.0;
        _badgeCanvas.Visibility = Visibility.Visible;
        EnsureShown();
    }

    public void ClearReactionBadge()
    {
        _activeBadgeKind = AmbientReactionKind.None;
        _badgeExpiresAtSec = 0.0;
        _badgeCanvas.Visibility = Visibility.Collapsed;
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

        if (_activeBadgeKind != AmbientReactionKind.None && timeSec >= _badgeExpiresAtSec)
        {
            ClearReactionBadge();
        }

        bool hasBadge = _activeBadgeKind != AmbientReactionKind.None;
        bool needVisible = showAura || (afterimageFrame is not null && afterimageOpacity > 0.02) || hasBadge;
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

        if (hasBadge)
        {
            double elapsed = Math.Max(0.0, timeSec - _badgeStartedAtSec);
            double remaining = Math.Max(0.0, _badgeExpiresAtSec - timeSec);
            double fadeIn = Math.Clamp(elapsed / 0.18, 0.0, 1.0);
            double fadeOut = Math.Clamp(remaining / 0.40, 0.0, 1.0);
            double bobY = Math.Sin(timeSec * 6.5) * 2.4;

            _badgeCanvas.Opacity = Math.Min(fadeIn, fadeOut);
            PositionBadge(bobY);
            _badgeCanvas.Visibility = Visibility.Visible;
        }
        else
        {
            _badgeCanvas.Visibility = Visibility.Collapsed;
        }
    }

    private void PositionBadge(double bobOffsetY)
    {
        double badgeLeft = Math.Max(2.0, Width - BadgeSizeDip - 4.0);
        double badgeTop = Math.Max(1.0, 3.0 + bobOffsetY);
        Canvas.SetLeft(_badgeCanvas, badgeLeft);
        Canvas.SetTop(_badgeCanvas, badgeTop);
    }

    private void ApplyActiveBadgeVisual(AmbientReactionKind kind)
    {
        _iconOverheat.Visibility = kind == AmbientReactionKind.CpuOverheat ? Visibility.Visible : Visibility.Collapsed;
        _iconMemory.Visibility = kind == AmbientReactionKind.MemoryHeavy ? Visibility.Visible : Visibility.Collapsed;
        _iconTired.Visibility = kind == AmbientReactionKind.LowBatteryTired ? Visibility.Visible : Visibility.Collapsed;
        _iconPower.Visibility = kind == AmbientReactionKind.PowerChargeBurst ? Visibility.Visible : Visibility.Collapsed;
        _iconSnow.Visibility = kind == AmbientReactionKind.SnowPlay ? Visibility.Visible : Visibility.Collapsed;
        _iconThunder.Visibility = kind == AmbientReactionKind.ThunderStartle ? Visibility.Visible : Visibility.Collapsed;
        _iconRain.Visibility = kind == AmbientReactionKind.RainShelter ? Visibility.Visible : Visibility.Collapsed;

        _badgeBackdrop.Stroke = kind switch
        {
            AmbientReactionKind.CpuOverheat => CreateFrozenBrush(245, 255, 112, 67),
            AmbientReactionKind.MemoryHeavy => CreateFrozenBrush(235, 176, 190, 197),
            AmbientReactionKind.LowBatteryTired => CreateFrozenBrush(235, 159, 168, 218),
            AmbientReactionKind.PowerChargeBurst => CreateFrozenBrush(250, 255, 213, 79),
            AmbientReactionKind.SnowPlay => CreateFrozenBrush(240, 179, 229, 252),
            AmbientReactionKind.ThunderStartle => CreateFrozenBrush(250, 255, 238, 88),
            AmbientReactionKind.RainShelter => CreateFrozenBrush(235, 100, 181, 246),
            _ => CreateFrozenBrush(220, 255, 255, 255)
        };
    }

    private static Canvas BuildOverheatIcon()
    {
        // Flame + blue sweat drop (CpuOverheat).
        var c = new Canvas { Width = BadgeSizeDip, Height = BadgeSizeDip, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        var outerFlame = new Polygon
        {
            Fill = CreateFrozenBrush(250, 255, 109, 0),
            Points = new PointCollection
            {
                new WpfPoint(15, 6),
                new WpfPoint(20, 13),
                new WpfPoint(22, 19),
                new WpfPoint(18, 25),
                new WpfPoint(11, 25),
                new WpfPoint(8, 19),
                new WpfPoint(11, 12)
            }
        };
        var innerFlame = new Polygon
        {
            Fill = CreateFrozenBrush(250, 255, 238, 88),
            Points = new PointCollection
            {
                new WpfPoint(15, 12),
                new WpfPoint(18, 19),
                new WpfPoint(15, 24),
                new WpfPoint(12, 19)
            }
        };
        var sweatDrop = new Polygon
        {
            Fill = CreateFrozenBrush(245, 79, 195, 247),
            Points = new PointCollection
            {
                new WpfPoint(24, 9),
                new WpfPoint(26.5, 14),
                new WpfPoint(24, 16.5),
                new WpfPoint(21.5, 14)
            }
        };
        c.Children.Add(outerFlame);
        c.Children.Add(innerFlame);
        c.Children.Add(sweatDrop);
        return c;
    }

    private static Canvas BuildMemoryIcon()
    {
        // Heavy steam puff cloud (MemoryHeavy).
        var c = new Canvas { Width = BadgeSizeDip, Height = BadgeSizeDip, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        SolidColorBrush cloudFill = CreateFrozenBrush(235, 207, 216, 220);
        var e1 = new Ellipse { Width = 12, Height = 12, Fill = cloudFill };
        Canvas.SetLeft(e1, 6);
        Canvas.SetTop(e1, 13);
        var e2 = new Ellipse { Width = 14, Height = 14, Fill = cloudFill };
        Canvas.SetLeft(e2, 11);
        Canvas.SetTop(e2, 9);
        var e3 = new Ellipse { Width = 10, Height = 10, Fill = cloudFill };
        Canvas.SetLeft(e3, 17);
        Canvas.SetTop(e3, 14);
        c.Children.Add(e1);
        c.Children.Add(e2);
        c.Children.Add(e3);
        return c;
    }

    private static Canvas BuildTiredIcon()
    {
        // Sleepy Zzz (LowBatteryTired).
        var c = new Canvas { Width = BadgeSizeDip, Height = BadgeSizeDip, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        var tb = new TextBlock
        {
            Text = "Zzz",
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Foreground = CreateFrozenBrush(250, 197, 202, 233),
            IsHitTestVisible = false
        };
        Canvas.SetLeft(tb, 6);
        Canvas.SetTop(tb, 8);
        c.Children.Add(tb);
        return c;
    }

    private static Canvas BuildPowerIcon()
    {
        // Golden lightning bolt (PowerChargeBurst).
        var c = new Canvas { Width = BadgeSizeDip, Height = BadgeSizeDip, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        var bolt = new Polygon
        {
            Fill = CreateFrozenBrush(255, 255, 234, 0),
            Stroke = CreateFrozenBrush(255, 255, 255, 255),
            StrokeThickness = 0.8,
            Points = new PointCollection
            {
                new WpfPoint(18, 5),
                new WpfPoint(10, 17),
                new WpfPoint(16, 17),
                new WpfPoint(13, 27),
                new WpfPoint(22, 14),
                new WpfPoint(16, 14)
            }
        };
        c.Children.Add(bolt);
        return c;
    }

    private static Canvas BuildSnowIcon()
    {
        // Crisp 6-point snow crystal sparkle (SnowPlay).
        var c = new Canvas { Width = BadgeSizeDip, Height = BadgeSizeDip, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        SolidColorBrush stroke = CreateFrozenBrush(250, 225, 245, 254);
        c.Children.Add(new Line { X1 = 16, Y1 = 6, X2 = 16, Y2 = 26, Stroke = stroke, StrokeThickness = 2.0 });
        c.Children.Add(new Line { X1 = 7.5, Y1 = 11, X2 = 24.5, Y2 = 21, Stroke = stroke, StrokeThickness = 2.0 });
        c.Children.Add(new Line { X1 = 24.5, Y1 = 11, X2 = 7.5, Y2 = 21, Stroke = stroke, StrokeThickness = 2.0 });
        var dot = new Ellipse { Width = 6, Height = 6, Fill = CreateFrozenBrush(255, 255, 255, 255) };
        Canvas.SetLeft(dot, 13);
        Canvas.SetTop(dot, 13);
        c.Children.Add(dot);
        return c;
    }

    private static Canvas BuildThunderIcon()
    {
        // Shock exclamation '!' (ThunderStartle).
        var c = new Canvas { Width = BadgeSizeDip, Height = BadgeSizeDip, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        var bar = new Polygon
        {
            Fill = CreateFrozenBrush(255, 255, 238, 88),
            Points = new PointCollection
            {
                new WpfPoint(13.5, 6),
                new WpfPoint(18.5, 6),
                new WpfPoint(17.5, 19),
                new WpfPoint(14.5, 19)
            }
        };
        var dot = new Ellipse { Width = 4.5, Height = 4.5, Fill = CreateFrozenBrush(255, 255, 82, 82) };
        Canvas.SetLeft(dot, 13.75);
        Canvas.SetTop(dot, 21.5);
        c.Children.Add(bar);
        c.Children.Add(dot);
        return c;
    }

    private static Canvas BuildRainIcon()
    {
        // Sky-blue raindrop (RainShelter).
        var c = new Canvas { Width = BadgeSizeDip, Height = BadgeSizeDip, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        var drop = new WpfPath
        {
            Fill = CreateFrozenBrush(245, 79, 195, 247),
            Stroke = CreateFrozenBrush(230, 225, 245, 254),
            StrokeThickness = 1.0,
            Data = Geometry.Parse("M 16,6 C 16,6 9,15.5 9,19.5 A 7,7 0 0 0 23,19.5 C 23,15.5 16,6 16,6 Z")
        };
        c.Children.Add(drop);
        return c;
    }

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(WpfColor.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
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
