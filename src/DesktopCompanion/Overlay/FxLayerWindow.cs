using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Win32;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfRectangle = System.Windows.Shapes.Rectangle;

namespace DesktopCompanion.Overlay;

/// <summary>
/// Per-monitor click-through transparent overlay hosting zero-shader pooled WPF primitives
/// for ODM wires, SSJ teleport bursts, shockwaves, sparks, beams, and Stage 5 highlight pulses.
/// Automatically hides itself when no effects are active or when suppressed (MonitorHidden/Dormant).
/// </summary>
internal sealed class FxLayerWindow : Window
{
    private const int LinePoolCap = 24;
    private const int EllipsePoolCap = 32;
    private const int PolygonPoolCap = 12;
    private const int RectPoolCap = 12;

    private sealed class ActiveEffect
    {
        public VfxKind Kind;
        public string? ReplaceGroup;
        public double ElapsedSec;
        public double DurationSec;
        public double Intensity;
        public WpfPoint OriginDip;
        public WpfPoint TargetDip;
        public Rect TargetRectDip;
        public WpfColor Accent;
        public readonly List<UIElement> Elements = new(6);
    }

    private readonly Canvas _canvas;
    private readonly Stack<Line> _linePool = new(LinePoolCap);
    private readonly Stack<Ellipse> _ellipsePool = new(EllipsePoolCap);
    private readonly Stack<Polygon> _polygonPool = new(PolygonPoolCap);
    private readonly Stack<WpfRectangle> _rectPool = new(RectPoolCap);
    private readonly Dictionary<uint, SolidColorBrush> _brushCache = new(32);
    private readonly List<ActiveEffect> _active = new(16);

    private MonitorInfo _monitor;
    private nint _hwnd;
    private bool _suppressed;
    private bool _isShown;
    private bool _closed;

    public MonitorInfo Monitor => _monitor;

    public bool HasActiveEffects => _active.Count > 0;

    public FxLayerWindow(MonitorInfo monitor)
    {
        _monitor = monitor;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = WpfBrushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        IsHitTestVisible = false;

        _canvas = new Canvas
        {
            Background = WpfBrushes.Transparent,
            IsHitTestVisible = false,
            ClipToBounds = true
        };
        Content = _canvas;

        InitializePools();
        ApplyMonitorGeometry(monitor);

        SourceInitialized += OnSourceInitialized;
    }

    private void InitializePools()
    {
        for (int i = 0; i < LinePoolCap; i++)
        {
            var line = new Line { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            _canvas.Children.Add(line);
            _linePool.Push(line);
        }

        for (int i = 0; i < EllipsePoolCap; i++)
        {
            var ellipse = new Ellipse { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            _canvas.Children.Add(ellipse);
            _ellipsePool.Push(ellipse);
        }

        for (int i = 0; i < PolygonPoolCap; i++)
        {
            var poly = new Polygon { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            _canvas.Children.Add(poly);
            _polygonPool.Push(poly);
        }

        for (int i = 0; i < RectPoolCap; i++)
        {
            var rect = new WpfRectangle { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            _canvas.Children.Add(rect);
            _rectPool.Push(rect);
        }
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

        ApplyNativeBounds();
    }

    public void ApplyMonitorGeometry(MonitorInfo monitor)
    {
        _monitor = monitor;
        double scale = monitor.Scale > 0.0 ? monitor.Scale : 1.0;
        Width = Math.Max(1.0, monitor.BoundsPx.Width / scale);
        Height = Math.Max(1.0, monitor.BoundsPx.Height / scale);
        _canvas.Width = Width;
        _canvas.Height = Height;

        if (_hwnd != 0)
        {
            ApplyNativeBounds();
        }
    }

    public void SetSuppressed(bool suppressed)
    {
        if (_suppressed == suppressed)
        {
            return;
        }

        _suppressed = suppressed;
        if (suppressed)
        {
            ClearAllEffects();
            HideOverlay();
        }
    }

    public void ReassertTopmost()
    {
        if (_closed || !_isShown || _hwnd == 0)
        {
            return;
        }

        User32.SetWindowPos(
            _hwnd,
            NativeConstants.HWND_TOPMOST,
            0, 0, 0, 0,
            NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOACTIVATE);
    }

    public void SpawnEffect(VfxEvent ev)
    {
        if (_closed || _suppressed)
        {
            return;
        }

        if (!string.IsNullOrEmpty(ev.ReplaceGroup))
        {
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_active[i].ReplaceGroup, ev.ReplaceGroup, StringComparison.OrdinalIgnoreCase))
                {
                    RecycleEffect(_active[i]);
                    _active.RemoveAt(i);
                }
            }
        }

        PxPoint localOrigin = _monitor.ToLocalDip(ev.OriginPx);
        PxPoint localTarget = _monitor.ToLocalDip(ev.TargetPx);
        Rect localRect = Rect.Empty;
        if (ev.TargetRectPx is { IsEmpty: false } r)
        {
            PxPoint tl = _monitor.ToLocalDip(r.TopLeft);
            PxPoint br = _monitor.ToLocalDip(r.BottomRight);
            localRect = new Rect(
                Math.Min(tl.X, br.X),
                Math.Min(tl.Y, br.Y),
                Math.Max(1.0, Math.Abs(br.X - tl.X)),
                Math.Max(1.0, Math.Abs(br.Y - tl.Y)));
        }

        var eff = new ActiveEffect
        {
            Kind = ev.Kind,
            ReplaceGroup = ev.ReplaceGroup,
            ElapsedSec = 0.0,
            DurationSec = Math.Clamp(ev.DurationSec, 0.12, 4.0),
            Intensity = Math.Clamp(ev.Intensity, 0.2, 2.0),
            OriginDip = new WpfPoint(localOrigin.X, localOrigin.Y),
            TargetDip = new WpfPoint(localTarget.X, localTarget.Y),
            TargetRectDip = localRect,
            Accent = ColorFromArgb(ev.AccentArgb)
        };

        AllocatePrimitivesForEffect(eff);
        if (eff.Elements.Count == 0)
        {
            return;
        }

        _active.Add(eff);
        EnsureShown();
        UpdateEffectVisual(eff, 0.0);
    }

    public void UpdateEffects(double dtSec)
    {
        if (_closed)
        {
            return;
        }

        if (_suppressed || _active.Count == 0)
        {
            if (_isShown)
            {
                HideOverlay();
            }

            return;
        }

        for (int i = _active.Count - 1; i >= 0; i--)
        {
            ActiveEffect eff = _active[i];
            eff.ElapsedSec += dtSec;
            double t = eff.ElapsedSec / eff.DurationSec;
            if (t >= 1.0)
            {
                RecycleEffect(eff);
                _active.RemoveAt(i);
            }
            else
            {
                UpdateEffectVisual(eff, t);
            }
        }

        if (_active.Count == 0 && _isShown)
        {
            HideOverlay();
        }
    }

    private void AllocatePrimitivesForEffect(ActiveEffect eff)
    {
        switch (eff.Kind)
        {
            case VfxKind.OdmWireAnchor:
                RentLine(eff);
                RentLine(eff);
                RentEllipse(eff);
                break;

            case VfxKind.TeleportBurst:
                RentEllipse(eff);
                RentEllipse(eff);
                RentLine(eff);
                RentLine(eff);
                RentLine(eff);
                break;

            case VfxKind.HighlightPulse:
                RentRect(eff);
                RentRect(eff);
                break;

            case VfxKind.Beam:
                RentLine(eff);
                RentLine(eff);
                RentEllipse(eff);
                break;

            case VfxKind.Shockwave:
            case VfxKind.Aura:
                RentEllipse(eff);
                RentEllipse(eff);
                break;

            case VfxKind.Lightning:
                RentLine(eff);
                RentLine(eff);
                RentEllipse(eff);
                break;

            case VfxKind.Spark:
            case VfxKind.SaveSparkle:
            case VfxKind.SteamBurst:
            default:
                RentEllipse(eff);
                RentLine(eff);
                RentLine(eff);
                break;
        }
    }

    private void UpdateEffectVisual(ActiveEffect eff, double t)
    {
        double fade = Math.Clamp(1.0 - t, 0.0, 1.0);
        double easeOut = 1.0 - ((1.0 - t) * (1.0 - t));
        SolidColorBrush accentBrush = GetBrush(eff.Accent);
        SolidColorBrush whiteBrush = GetBrush(WpfColor.FromArgb(240, 255, 255, 255));

        switch (eff.Kind)
        {
            case VfxKind.OdmWireAnchor:
                UpdateOdmWire(eff, t, fade, accentBrush, whiteBrush);
                break;

            case VfxKind.TeleportBurst:
                UpdateTeleportBurst(eff, easeOut, fade, accentBrush, whiteBrush);
                break;

            case VfxKind.HighlightPulse:
                UpdateHighlightPulse(eff, easeOut, fade, accentBrush);
                break;

            case VfxKind.Beam:
                UpdateBeam(eff, t, fade, accentBrush, whiteBrush);
                break;

            case VfxKind.Shockwave:
            case VfxKind.Aura:
                UpdateShockwave(eff, easeOut, fade, accentBrush, whiteBrush);
                break;

            case VfxKind.Lightning:
                UpdateLightning(eff, easeOut, fade, accentBrush, whiteBrush);
                break;

            default:
                UpdateSpark(eff, easeOut, fade, accentBrush, whiteBrush);
                break;
        }
    }

    private static void UpdateLightning(ActiveEffect eff, double easeOut, double fade, SolidColorBrush accent, SolidColorBrush white)
    {
        double topY = Math.Max(0.0, eff.OriginDip.Y - (260.0 * eff.Intensity));
        double midX = eff.OriginDip.X + 26.0;
        double midY = (topY + eff.OriginDip.Y) * 0.5;

        if (eff.Elements.Count >= 1 && eff.Elements[0] is Line upper)
        {
            upper.X1 = eff.OriginDip.X - 18.0;
            upper.Y1 = topY;
            upper.X2 = midX;
            upper.Y2 = midY;
            upper.Stroke = white;
            upper.StrokeThickness = 3.2;
            upper.Opacity = fade * 0.95;
        }

        if (eff.Elements.Count >= 2 && eff.Elements[1] is Line lower)
        {
            lower.X1 = midX;
            lower.Y1 = midY;
            lower.X2 = eff.OriginDip.X;
            lower.Y2 = eff.OriginDip.Y;
            lower.Stroke = accent;
            lower.StrokeThickness = 3.0;
            lower.Opacity = fade * 0.9;
        }

        if (eff.Elements.Count >= 3 && eff.Elements[2] is Ellipse orb)
        {
            double r = 14.0 + (28.0 * easeOut);
            orb.Width = r * 2.0;
            orb.Height = r * 2.0;
            Canvas.SetLeft(orb, eff.OriginDip.X - r);
            Canvas.SetTop(orb, eff.OriginDip.Y - r);
            orb.Fill = accent;
            orb.Stroke = white;
            orb.StrokeThickness = 1.5;
            // WCAG 2.3.1 photosensitive safety: orb opacity <= 0.35.
            orb.Opacity = fade * 0.35;
        }
    }

    private static void UpdateOdmWire(ActiveEffect eff, double t, double fade, SolidColorBrush accent, SolidColorBrush white)
    {
        double extend = Math.Clamp(t * 4.0, 0.0, 1.0);
        double tx = eff.OriginDip.X + ((eff.TargetDip.X - eff.OriginDip.X) * extend);
        double ty = eff.OriginDip.Y + ((eff.TargetDip.Y - eff.OriginDip.Y) * extend);

        if (eff.Elements.Count >= 1 && eff.Elements[0] is Line wire1)
        {
            wire1.X1 = eff.OriginDip.X;
            wire1.Y1 = eff.OriginDip.Y - 12.0;
            wire1.X2 = tx;
            wire1.Y2 = ty;
            wire1.Stroke = white;
            wire1.StrokeThickness = 2.0;
            wire1.Opacity = fade * 0.95;
        }

        if (eff.Elements.Count >= 2 && eff.Elements[1] is Line wire2)
        {
            wire2.X1 = eff.OriginDip.X + 4.0;
            wire2.Y1 = eff.OriginDip.Y - 8.0;
            wire2.X2 = tx;
            wire2.Y2 = ty;
            wire2.Stroke = accent;
            wire2.StrokeThickness = 1.2;
            wire2.Opacity = fade * 0.7;
        }

        if (eff.Elements.Count >= 3 && eff.Elements[2] is Ellipse anchor)
        {
            double r = 6.0 + (14.0 * t);
            anchor.Width = r * 2.0;
            anchor.Height = r * 2.0;
            Canvas.SetLeft(anchor, tx - r);
            Canvas.SetTop(anchor, ty - r);
            anchor.Fill = null;
            anchor.Stroke = accent;
            anchor.StrokeThickness = 2.0;
            anchor.Opacity = fade;
        }
    }

    private static void UpdateTeleportBurst(ActiveEffect eff, double easeOut, double fade, SolidColorBrush accent, SolidColorBrush white)
    {
        // Flash ring + gold afterimage ring + 3 speed streaks (no full-screen flash; WCAG safe).
        if (eff.Elements.Count >= 1 && eff.Elements[0] is Ellipse ring1)
        {
            double r = 14.0 + (54.0 * easeOut * eff.Intensity);
            ring1.Width = r * 2.0;
            ring1.Height = r * 2.0;
            Canvas.SetLeft(ring1, eff.OriginDip.X - r);
            Canvas.SetTop(ring1, eff.OriginDip.Y - 32.0 - r);
            ring1.Fill = null;
            ring1.Stroke = accent;
            ring1.StrokeThickness = 3.5 * fade + 0.5;
            ring1.Opacity = fade * 0.85;
        }

        if (eff.Elements.Count >= 2 && eff.Elements[1] is Ellipse core)
        {
            double r = 24.0 * (1.0 - easeOut * 0.7);
            core.Width = r * 2.0;
            core.Height = r * 2.0;
            Canvas.SetLeft(core, eff.OriginDip.X - r);
            Canvas.SetTop(core, eff.OriginDip.Y - 32.0 - r);
            core.Fill = white;
            core.Stroke = null;
            core.Opacity = fade * 0.35;
        }

        for (int i = 0; i < 3; i++)
        {
            int idx = 2 + i;
            if (idx >= eff.Elements.Count || eff.Elements[idx] is not Line streak)
            {
                continue;
            }

            double yOff = -48.0 + (i * 18.0);
            double span = 28.0 + (40.0 * easeOut);
            streak.X1 = eff.OriginDip.X - span;
            streak.Y1 = eff.OriginDip.Y + yOff;
            streak.X2 = eff.OriginDip.X + span;
            streak.Y2 = eff.OriginDip.Y + yOff;
            streak.Stroke = i == 1 ? white : accent;
            streak.StrokeThickness = i == 1 ? 2.5 : 1.5;
            streak.Opacity = fade * 0.85;
        }
    }

    private static void UpdateHighlightPulse(ActiveEffect eff, double easeOut, double fade, SolidColorBrush accent)
    {
        if (eff.TargetRectDip.IsEmpty)
        {
            return;
        }

        if (eff.Elements.Count >= 1 && eff.Elements[0] is WpfRectangle inner)
        {
            inner.Width = eff.TargetRectDip.Width;
            inner.Height = eff.TargetRectDip.Height;
            Canvas.SetLeft(inner, eff.TargetRectDip.Left);
            Canvas.SetTop(inner, eff.TargetRectDip.Top);
            inner.Stroke = accent;
            inner.StrokeThickness = 3.0;
            inner.Fill = null;
            inner.RadiusX = 6.0;
            inner.RadiusY = 6.0;
            inner.Opacity = fade * 0.9;
        }

        if (eff.Elements.Count >= 2 && eff.Elements[1] is WpfRectangle outer)
        {
            double pad = 10.0 * easeOut;
            outer.Width = eff.TargetRectDip.Width + (pad * 2.0);
            outer.Height = eff.TargetRectDip.Height + (pad * 2.0);
            Canvas.SetLeft(outer, eff.TargetRectDip.Left - pad);
            Canvas.SetTop(outer, eff.TargetRectDip.Top - pad);
            outer.Stroke = accent;
            outer.StrokeThickness = 1.5;
            outer.Fill = null;
            outer.RadiusX = 8.0;
            outer.RadiusY = 8.0;
            outer.Opacity = fade * 0.45;
        }
    }

    private static void UpdateBeam(ActiveEffect eff, double t, double fade, SolidColorBrush accent, SolidColorBrush white)
    {
        double widthScale = t < 0.2 ? t / 0.2 : fade;
        if (eff.Elements.Count >= 1 && eff.Elements[0] is Line outer)
        {
            outer.X1 = eff.OriginDip.X;
            outer.Y1 = eff.OriginDip.Y;
            outer.X2 = eff.TargetDip.X;
            outer.Y2 = eff.TargetDip.Y;
            outer.Stroke = accent;
            outer.StrokeThickness = Math.Max(2.0, 22.0 * widthScale * eff.Intensity);
            outer.StrokeStartLineCap = PenLineCap.Round;
            outer.StrokeEndLineCap = PenLineCap.Round;
            outer.Opacity = fade * 0.75;
        }

        if (eff.Elements.Count >= 2 && eff.Elements[1] is Line core)
        {
            core.X1 = eff.OriginDip.X;
            core.Y1 = eff.OriginDip.Y;
            core.X2 = eff.TargetDip.X;
            core.Y2 = eff.TargetDip.Y;
            core.Stroke = white;
            core.StrokeThickness = Math.Max(1.0, 9.0 * widthScale * eff.Intensity);
            core.StrokeStartLineCap = PenLineCap.Round;
            core.StrokeEndLineCap = PenLineCap.Round;
            core.Opacity = fade * 0.9;
        }

        if (eff.Elements.Count >= 3 && eff.Elements[2] is Ellipse flare)
        {
            double r = 12.0 + (22.0 * widthScale);
            flare.Width = r * 2.0;
            flare.Height = r * 2.0;
            Canvas.SetLeft(flare, eff.OriginDip.X - r);
            Canvas.SetTop(flare, eff.OriginDip.Y - r);
            flare.Fill = accent;
            flare.Stroke = white;
            flare.StrokeThickness = 2.0;
            flare.Opacity = fade * 0.35;
        }
    }

    private static void UpdateShockwave(ActiveEffect eff, double easeOut, double fade, SolidColorBrush accent, SolidColorBrush white)
    {
        if (eff.Elements.Count >= 1 && eff.Elements[0] is Ellipse ring)
        {
            double rx = 16.0 + (58.0 * easeOut * eff.Intensity);
            double ry = 8.0 + (22.0 * easeOut * eff.Intensity);
            ring.Width = rx * 2.0;
            ring.Height = ry * 2.0;
            Canvas.SetLeft(ring, eff.OriginDip.X - rx);
            Canvas.SetTop(ring, eff.OriginDip.Y - ry);
            ring.Fill = null;
            ring.Stroke = accent;
            ring.StrokeThickness = 3.0 * fade + 0.5;
            ring.Opacity = fade * 0.9;
        }

        if (eff.Elements.Count >= 2 && eff.Elements[1] is Ellipse inner)
        {
            double rx = 10.0 + (34.0 * easeOut * eff.Intensity);
            double ry = 5.0 + (12.0 * easeOut * eff.Intensity);
            inner.Width = rx * 2.0;
            inner.Height = ry * 2.0;
            Canvas.SetLeft(inner, eff.OriginDip.X - rx);
            Canvas.SetTop(inner, eff.OriginDip.Y - ry);
            inner.Fill = null;
            inner.Stroke = white;
            inner.StrokeThickness = 1.5;
            inner.Opacity = fade * 0.65;
        }
    }

    private static void UpdateSpark(ActiveEffect eff, double easeOut, double fade, SolidColorBrush accent, SolidColorBrush white)
    {
        double spread = 8.0 + (26.0 * easeOut * eff.Intensity);
        if (eff.Elements.Count >= 1 && eff.Elements[0] is Ellipse dot)
        {
            double r = Math.Max(2.0, 10.0 * fade);
            dot.Width = r * 2.0;
            dot.Height = r * 2.0;
            Canvas.SetLeft(dot, eff.OriginDip.X - r);
            Canvas.SetTop(dot, eff.OriginDip.Y - r);
            dot.Fill = accent;
            dot.Stroke = null;
            dot.Opacity = fade * 0.8;
        }

        if (eff.Elements.Count >= 2 && eff.Elements[1] is Line l1)
        {
            l1.X1 = eff.OriginDip.X - spread;
            l1.Y1 = eff.OriginDip.Y - (spread * 0.4);
            l1.X2 = eff.OriginDip.X + spread;
            l1.Y2 = eff.OriginDip.Y + (spread * 0.4);
            l1.Stroke = white;
            l1.StrokeThickness = 2.0;
            l1.Opacity = fade;
        }

        if (eff.Elements.Count >= 3 && eff.Elements[2] is Line l2)
        {
            l2.X1 = eff.OriginDip.X - (spread * 0.4);
            l2.Y1 = eff.OriginDip.Y + spread;
            l2.X2 = eff.OriginDip.X + (spread * 0.4);
            l2.Y2 = eff.OriginDip.Y - spread;
            l2.Stroke = accent;
            l2.StrokeThickness = 2.0;
            l2.Opacity = fade;
        }
    }

    private void RentLine(ActiveEffect eff)
    {
        if (_linePool.Count == 0) return;
        Line el = _linePool.Pop();
        el.Visibility = Visibility.Visible;
        eff.Elements.Add(el);
    }

    private void RentEllipse(ActiveEffect eff)
    {
        if (_ellipsePool.Count == 0) return;
        Ellipse el = _ellipsePool.Pop();
        el.Visibility = Visibility.Visible;
        eff.Elements.Add(el);
    }

    private void RentRect(ActiveEffect eff)
    {
        if (_rectPool.Count == 0) return;
        WpfRectangle el = _rectPool.Pop();
        el.Visibility = Visibility.Visible;
        eff.Elements.Add(el);
    }

    private void RecycleEffect(ActiveEffect eff)
    {
        for (int i = 0; i < eff.Elements.Count; i++)
        {
            UIElement el = eff.Elements[i];
            el.Visibility = Visibility.Collapsed;
            switch (el)
            {
                case Line l:
                    _linePool.Push(l);
                    break;
                case Ellipse e:
                    _ellipsePool.Push(e);
                    break;
                case Polygon p:
                    _polygonPool.Push(p);
                    break;
                case WpfRectangle r:
                    _rectPool.Push(r);
                    break;
            }
        }

        eff.Elements.Clear();
    }

    private void ClearAllEffects()
    {
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            RecycleEffect(_active[i]);
        }

        _active.Clear();
    }

    private void EnsureShown()
    {
        if (_closed || _suppressed || _isShown)
        {
            return;
        }

        Show();
        _isShown = true;
        ApplyNativeBounds();
    }

    private void HideOverlay()
    {
        if (_closed || !_isShown)
        {
            return;
        }

        Hide();
        _isShown = false;
    }

    private void ApplyNativeBounds()
    {
        if (_hwnd == 0)
        {
            return;
        }

        User32.SetWindowPos(
            _hwnd,
            NativeConstants.HWND_TOPMOST,
            (int)Math.Round(_monitor.BoundsPx.Left),
            (int)Math.Round(_monitor.BoundsPx.Top),
            Math.Max(1, (int)Math.Round(_monitor.BoundsPx.Width)),
            Math.Max(1, (int)Math.Round(_monitor.BoundsPx.Height)),
            NativeConstants.SWP_NOACTIVATE | NativeConstants.SWP_NOOWNERZORDER);
    }

    private SolidColorBrush GetBrush(WpfColor color)
    {
        uint key = ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
        if (!_brushCache.TryGetValue(key, out SolidColorBrush? brush))
        {
            brush = new SolidColorBrush(color);
            brush.Freeze();
            _brushCache[key] = brush;
        }

        return brush;
    }

    private static WpfColor ColorFromArgb(uint argb) =>
        WpfColor.FromArgb(
            (byte)((argb >> 24) & 0xFF),
            (byte)((argb >> 16) & 0xFF),
            (byte)((argb >> 8) & 0xFF),
            (byte)(argb & 0xFF));

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        ClearAllEffects();
        base.OnClosed(e);
    }
}
