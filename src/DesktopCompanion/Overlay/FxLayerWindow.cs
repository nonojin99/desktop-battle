using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Modules.Vfx;
using DesktopCompanion.Win32;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfImage = System.Windows.Controls.Image;
using WpfPoint = System.Windows.Point;
using WpfRectangle = System.Windows.Shapes.Rectangle;

namespace DesktopCompanion.Overlay;

/// <summary>
/// Per-monitor click-through transparent overlay hosting a bottom-most half-resolution
/// WriteableBitmap weather layer plus zero-shader pooled WPF primitives (Lines, Ellipses,
/// Polygons, Rectangles, and pre-sliced Sprite Images) for Stage 1–5 VFX.
/// Automatically hides itself when neither weather content nor VFX are active, or when suppressed.
/// </summary>
internal sealed class FxLayerWindow : Window
{
    private const int LinePoolCap = 40;
    private const int EllipsePoolCap = 36;
    private const int PolygonPoolCap = 12;
    private const int RectPoolCap = 16;
    private const int SpritePoolCap = 24;
    private const double WcagFlashOpacityCap = 0.35;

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
        public int Seed;

        public readonly List<Line> Lines = new(8);
        public readonly List<Ellipse> Ellipses = new(4);
        public readonly List<Polygon> Polygons = new(2);
        public readonly List<WpfRectangle> Rects = new(4);
        public readonly List<WpfImage> Sprites = new(4);

        public bool HasAnyElements =>
            Lines.Count > 0 || Ellipses.Count > 0 || Polygons.Count > 0 || Rects.Count > 0 || Sprites.Count > 0;
    }

    private readonly Canvas _canvas;
    private readonly WpfImage _weatherImage;
    private readonly Stack<Line> _linePool = new(LinePoolCap);
    private readonly Stack<Ellipse> _ellipsePool = new(EllipsePoolCap);
    private readonly Stack<Polygon> _polygonPool = new(PolygonPoolCap);
    private readonly Stack<WpfRectangle> _rectPool = new(RectPoolCap);
    private readonly Stack<WpfImage> _spritePool = new(SpritePoolCap);
    private readonly Dictionary<uint, SolidColorBrush> _brushCache = new(48);
    private readonly List<ActiveEffect> _active = new(16);

    // Pre-frozen zero-shader cinematic gradient brushes.
    private readonly LinearGradientBrush _beamOuterBrush;
    private readonly LinearGradientBrush _beamMidBrush;
    private readonly LinearGradientBrush _beamCoreBrush;
    private readonly LinearGradientBrush _fireOuterBrush;
    private readonly LinearGradientBrush _fireMidBrush;
    private readonly LinearGradientBrush _fireCoreBrush;
    private readonly LinearGradientBrush _ssjPillarOuterBrush;
    private readonly LinearGradientBrush _ssjPillarInnerBrush;

    private VfxSpriteLibrary? _sprites;
    private MonitorInfo _monitor;
    private WriteableBitmap? _weatherBitmap;
    private double _weatherResolutionScale = 0.5;
    private nint _hwnd;
    private int _nextSeed = 1;
    private bool _reduceFlashing;
    private bool _suppressed;
    private bool _hasWeatherContent;
    private bool _isShown;
    private bool _closed;

    public MonitorInfo Monitor => _monitor;

    public bool HasActiveEffects => _active.Count > 0;

    public bool HasWeatherContent => _hasWeatherContent;

    public bool HasAnyContent => _active.Count > 0 || _hasWeatherContent;

    public FxLayerWindow(MonitorInfo monitor, VfxSpriteLibrary? spriteLibrary = null, bool reduceFlashing = false)
    {
        _monitor = monitor;
        _sprites = spriteLibrary;
        _reduceFlashing = reduceFlashing;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = WpfBrushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        IsHitTestVisible = false;

        _beamOuterBrush = CreateHorizontalBeamBrush(
            WpfColor.FromArgb(0, 21, 101, 192),
            WpfColor.FromArgb(205, 30, 136, 229),
            WpfColor.FromArgb(245, 66, 165, 245));
        _beamMidBrush = CreateHorizontalBeamBrush(
            WpfColor.FromArgb(0, 0, 229, 255),
            WpfColor.FromArgb(230, 0, 229, 255),
            WpfColor.FromArgb(255, 132, 255, 255));
        _beamCoreBrush = CreateHorizontalBeamBrush(
            WpfColor.FromArgb(0, 255, 255, 255),
            WpfColor.FromArgb(240, 240, 253, 255),
            WpfColor.FromArgb(255, 255, 255, 255));

        _fireOuterBrush = CreateHorizontalBeamBrush(
            WpfColor.FromArgb(0, 191, 54, 12),
            WpfColor.FromArgb(210, 230, 74, 25),
            WpfColor.FromArgb(245, 255, 87, 34));
        _fireMidBrush = CreateHorizontalBeamBrush(
            WpfColor.FromArgb(0, 255, 145, 0),
            WpfColor.FromArgb(235, 255, 171, 0),
            WpfColor.FromArgb(255, 255, 213, 79));
        _fireCoreBrush = CreateHorizontalBeamBrush(
            WpfColor.FromArgb(0, 255, 248, 225),
            WpfColor.FromArgb(245, 255, 243, 176),
            WpfColor.FromArgb(255, 255, 255, 255));

        _ssjPillarOuterBrush = CreateVerticalPillarBrush(
            WpfColor.FromArgb(0, 255, 171, 0),
            WpfColor.FromArgb(165, 255, 213, 79),
            WpfColor.FromArgb(220, 255, 241, 118));
        _ssjPillarInnerBrush = CreateVerticalPillarBrush(
            WpfColor.FromArgb(0, 255, 255, 255),
            WpfColor.FromArgb(170, 255, 245, 157),
            WpfColor.FromArgb(235, 255, 255, 255));

        _canvas = new Canvas
        {
            Background = WpfBrushes.Transparent,
            IsHitTestVisible = false,
            ClipToBounds = true
        };

        // Bottom-most weather image stretched cleanly from half-resolution WriteableBitmap.
        _weatherImage = new WpfImage
        {
            Stretch = Stretch.Fill,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        RenderOptions.SetBitmapScalingMode(_weatherImage, BitmapScalingMode.Linear);
        Canvas.SetLeft(_weatherImage, 0.0);
        Canvas.SetTop(_weatherImage, 0.0);
        _canvas.Children.Add(_weatherImage);

        Content = _canvas;

        InitializePools();
        ApplyMonitorGeometry(monitor);

        SourceInitialized += OnSourceInitialized;
    }

    public void AttachSpriteLibrary(VfxSpriteLibrary? spriteLibrary)
    {
        _sprites = spriteLibrary;
    }

    public void SetReduceFlashing(bool reduceFlashing)
    {
        _reduceFlashing = reduceFlashing;
    }

    private void InitializePools()
    {
        for (int i = 0; i < RectPoolCap; i++)
        {
            var rect = new WpfRectangle
            {
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
                RenderTransformOrigin = new WpfPoint(0.5, 0.5),
                RenderTransform = new RotateTransform(0.0)
            };
            _canvas.Children.Add(rect);
            _rectPool.Push(rect);
        }

        for (int i = 0; i < EllipsePoolCap; i++)
        {
            var ellipse = new Ellipse { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            _canvas.Children.Add(ellipse);
            _ellipsePool.Push(ellipse);
        }

        for (int i = 0; i < LinePoolCap; i++)
        {
            var line = new Line { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            _canvas.Children.Add(line);
            _linePool.Push(line);
        }

        for (int i = 0; i < PolygonPoolCap; i++)
        {
            var poly = new Polygon { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            _canvas.Children.Add(poly);
            _polygonPool.Push(poly);
        }

        // VfxSpritePool on top of geometric beams/rings so impact sparks & explosions pop crisply.
        for (int i = 0; i < SpritePoolCap; i++)
        {
            var img = new WpfImage
            {
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
                Stretch = Stretch.Fill,
                RenderTransformOrigin = new WpfPoint(0.5, 0.5),
                RenderTransform = new RotateTransform(0.0)
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.Linear);
            _canvas.Children.Add(img);
            _spritePool.Push(img);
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
        _weatherImage.Width = Width;
        _weatherImage.Height = Height;

        // Recreate weather bitmap cleanly if monitor physical resolution changed.
        if (_weatherBitmap is not null)
        {
            (int targetW, int targetH) = ComputeWeatherBitmapSize(_weatherResolutionScale);
            if (_weatherBitmap.PixelWidth != targetW || _weatherBitmap.PixelHeight != targetH)
            {
                _weatherBitmap = null;
                _weatherImage.Source = null;
            }
        }

        if (_hwnd != 0)
        {
            ApplyNativeBounds();
        }
    }

    /// <summary>
    /// Lazily allocates (or resizes) the half-resolution Bgra32 WriteableBitmap matching MonitorInfo.BoundsPx.
    /// </summary>
    public WriteableBitmap? EnsureWeatherBitmap(double resolutionScale = 0.5)
    {
        if (_closed)
        {
            return null;
        }

        double clampedScale = double.IsFinite(resolutionScale) ? Math.Clamp(resolutionScale, 0.25, 1.0) : 0.5;
        _weatherResolutionScale = clampedScale;

        (int targetW, int targetH) = ComputeWeatherBitmapSize(clampedScale);
        if (_weatherBitmap is null ||
            _weatherBitmap.PixelWidth != targetW ||
            _weatherBitmap.PixelHeight != targetH)
        {
            _weatherBitmap = new WriteableBitmap(targetW, targetH, 96.0, 96.0, PixelFormats.Bgra32, null);
            _weatherImage.Source = _weatherBitmap;
        }

        return _weatherBitmap;
    }

    /// <summary>
    /// Updates whether the weather layer currently has visible content.
    /// When both weather content and active VFX are empty, the FxLayerWindow calls Hide() cleanly.
    /// </summary>
    public void SetWeatherActive(bool hasContent)
    {
        if (_closed)
        {
            return;
        }

        bool effective = hasContent && !_suppressed;
        _hasWeatherContent = effective;

        if (effective)
        {
            if (_weatherImage.Visibility != Visibility.Visible)
            {
                _weatherImage.Visibility = Visibility.Visible;
            }

            EnsureShown();
        }
        else
        {
            if (_weatherImage.Visibility != Visibility.Collapsed)
            {
                _weatherImage.Visibility = Visibility.Collapsed;
            }

            if (_active.Count == 0 && _isShown)
            {
                HideOverlay();
            }
        }
    }

    /// <summary>
    /// Immediately hides weather visuals and releases the backing bitmap when weather is disabled/stopped.
    /// </summary>
    public void ClearWeather(bool releaseBitmap = false)
    {
        _hasWeatherContent = false;
        _weatherImage.Visibility = Visibility.Collapsed;
        if (releaseBitmap)
        {
            _weatherImage.Source = null;
            _weatherBitmap = null;
        }

        if (_active.Count == 0 && _isShown)
        {
            HideOverlay();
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
            _hasWeatherContent = false;
            _weatherImage.Visibility = Visibility.Collapsed;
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

        // Enforce ReplaceGroup immediate recycling so rapid transitions/re-triggers never stack.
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
            Intensity = Math.Clamp(ev.Intensity, 0.15, 2.0),
            OriginDip = new WpfPoint(localOrigin.X, localOrigin.Y),
            TargetDip = new WpfPoint(localTarget.X, localTarget.Y),
            TargetRectDip = localRect,
            Accent = ColorFromArgb(ev.AccentArgb),
            Seed = unchecked(_nextSeed++)
        };

        AllocatePrimitivesForEffect(eff);
        if (!eff.HasAnyElements)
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

        if (_suppressed)
        {
            if (_isShown)
            {
                HideOverlay();
            }

            return;
        }

        if (_active.Count == 0)
        {
            if (!_hasWeatherContent && _isShown)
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

        if (_active.Count == 0 && !_hasWeatherContent && _isShown)
        {
            HideOverlay();
        }
    }

    private (int width, int height) ComputeWeatherBitmapSize(double resolutionScale)
    {
        int w = Math.Max(1, (int)Math.Round(_monitor.BoundsPx.Width * resolutionScale));
        int h = Math.Max(1, (int)Math.Round(_monitor.BoundsPx.Height * resolutionScale));
        return (w, h);
    }

    private void AllocatePrimitivesForEffect(ActiveEffect eff)
    {
        switch (eff.Kind)
        {
            case VfxKind.Kamehameha:
                RentRects(eff, 3);     // outer royal-blue, mid cyan, white-hot core
                RentEllipses(eff, 3);  // charge outer, charge core, impact shockwave
                RentLines(eff, 6);     // converging energy streaks
                RentSprites(eff, 2);   // dbz_vfx_clash_spark + dbz_vfx_explosion
                break;

            case VfxKind.SsjTransform:
                RentRects(eff, 2);     // golden energy pillar outer + inner
                RentEllipses(eff, 3);  // 2 golden aura rings + WCAG-capped flash orb
                RentLines(eff, 8);     // branching cyan/gold lightning bolts
                RentSprites(eff, 1);   // dbz_vfx_clash_spark flash
                break;

            case VfxKind.ThunderSpear:
                RentLines(eff, 2);     // tether wire + smoke trail
                RentEllipses(eff, 3);  // orange/crimson shockwave rings + flash core
                RentSprites(eff, 3);   // aot_vfx_thunder_spear, aot_vfx_explosion, aot_vfx_steam
                break;

            case VfxKind.OdmSlash:
                RentLines(eff, 7);     // 1 wire anchor + 6 crisscrossing silver/cyan slashes
                RentEllipses(eff, 1);  // spin ring
                RentSprites(eff, 2);   // aot_vfx_slash + aot_vfx_spark
                break;

            case VfxKind.SaveFlash:
                RentRects(eff, 1);     // subtle window frame
                RentLines(eff, 6);     // crisp corner/edge speedlines
                RentSprites(eff, 2);   // aot_vfx_spark sparkles
                break;

            case VfxKind.UndoShatter:
                RentEllipses(eff, 2);  // concentric rewind/shatter rings
                RentLines(eff, 6);     // jagged fracture lines
                RentSprites(eff, 1);   // dbz_vfx_clash_spark
                break;

            case VfxKind.WindowVanish:
                RentEllipses(eff, 1);  // soft dissipating ring
                RentSprites(eff, 2);   // aot_vfx_steam + dbz_vfx_explosion mini puff
                break;

            case VfxKind.BeatPulse:
                RentEllipses(eff, 3);  // concentric audio-reactive golden/cyan rings
                break;

            case VfxKind.DeepBreath:
                RentRects(eff, 3);     // dragonfire beam outer/mid/core
                RentEllipses(eff, 2);  // charge orb + sweeping impact ring
                RentSprites(eff, 2);   // 2x wc_vfx_fire_burst
                break;

            case VfxKind.Cataclysm:
                RentLines(eff, 8);     // glowing molten lava fissures
                RentEllipses(eff, 2);  // shockwave rings
                RentSprites(eff, 3);   // 3x wc_vfx_magma_crack eruptions
                break;

            case VfxKind.FelSlash:
                RentLines(eff, 6);     // twin warglaive neon fel slash lines
                RentEllipses(eff, 2);  // metamorphosis aura + impact ring
                RentSprites(eff, 2);   // 2x wc_vfx_fel_slash
                break;

            case VfxKind.DarkArrows:
                RentLines(eff, 8);     // diagonal violet shadow arrow rain
                RentEllipses(eff, 1);  // banshee wail shockwave ring
                RentSprites(eff, 2);   // 2x wc_vfx_dark_volley
                break;

            case VfxKind.OdmWireAnchor:
                RentLines(eff, 2);
                RentEllipses(eff, 1);
                break;

            case VfxKind.TeleportBurst:
                RentEllipses(eff, 2);
                RentLines(eff, 3);
                break;

            case VfxKind.HighlightPulse:
                RentRects(eff, 2);
                break;

            case VfxKind.Beam:
                RentLines(eff, 2);
                RentEllipses(eff, 1);
                break;

            case VfxKind.Shockwave:
            case VfxKind.Aura:
                RentEllipses(eff, 2);
                break;

            case VfxKind.Lightning:
                RentLines(eff, 2);
                RentEllipses(eff, 1);
                break;

            case VfxKind.SteamBurst:
                RentEllipses(eff, 1);
                RentSprites(eff, 1);
                break;

            case VfxKind.Spark:
            case VfxKind.SaveSparkle:
            default:
                RentEllipses(eff, 1);
                RentLines(eff, 2);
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
            case VfxKind.Kamehameha:
                UpdateKamehameha(eff, t, whiteBrush);
                break;

            case VfxKind.SsjTransform:
                UpdateSsjTransform(eff, t, easeOut, fade, accentBrush, whiteBrush);
                break;

            case VfxKind.ThunderSpear:
                UpdateThunderSpear(eff, t, whiteBrush);
                break;

            case VfxKind.OdmSlash:
                UpdateOdmSlash(eff, t, easeOut, fade, accentBrush, whiteBrush);
                break;

            case VfxKind.SaveFlash:
                UpdateSaveFlash(eff, t, easeOut, fade, accentBrush, whiteBrush);
                break;

            case VfxKind.UndoShatter:
                UpdateUndoShatter(eff, t, easeOut, fade, accentBrush, whiteBrush);
                break;

            case VfxKind.WindowVanish:
                UpdateWindowVanish(eff, t, easeOut, fade, accentBrush);
                break;

            case VfxKind.BeatPulse:
                UpdateBeatPulse(eff, easeOut, fade);
                break;

            case VfxKind.DeepBreath:
                UpdateDeepBreath(eff, t, easeOut, fade);
                break;

            case VfxKind.Cataclysm:
                UpdateCataclysm(eff, t, easeOut, fade);
                break;

            case VfxKind.FelSlash:
                UpdateFelSlash(eff, t, easeOut, fade, whiteBrush);
                break;

            case VfxKind.DarkArrows:
                UpdateDarkArrows(eff, t, easeOut, fade);
                break;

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

            case VfxKind.SteamBurst:
                UpdateSteamBurst(eff, t, easeOut, fade, accentBrush);
                break;

            default:
                UpdateSpark(eff, easeOut, fade, accentBrush, whiteBrush);
                break;
        }
    }

    // -------------------------------------------------------------------------
    // Stage 3 Cinematic VFX Renderers (Zero-Shader, Pooled Primitives + Sprites)
    // -------------------------------------------------------------------------

    private void UpdateKamehameha(ActiveEffect eff, double t, SolidColorBrush whiteBrush)
    {
        double ox = eff.OriginDip.X;
        double oy = eff.OriginDip.Y;
        double tx = eff.TargetDip.X;
        double ty = eff.TargetDip.Y;
        double dx = tx - ox;
        double dy = ty - oy;
        double fullDist = Math.Sqrt((dx * dx) + (dy * dy));
        if (fullDist < 80.0)
        {
            dx = 420.0;
            dy = 0.0;
            tx = ox + dx;
            ty = oy;
            fullDist = 420.0;
        }

        double angleDeg = Math.Atan2(dy, dx) * (180.0 / Math.PI);
        double scale = Math.Clamp(eff.Intensity, 0.45, 1.35);
        double flashCap = GetFlashCap(WcagFlashOpacityCap);
        SolidColorBrush cyanBrush = GetBrush(WpfColor.FromArgb(240, 0, 229, 255));
        SolidColorBrush blueBrush = GetBrush(WpfColor.FromArgb(220, 41, 121, 255));

        if (t < 0.30)
        {
            // Phase 1 (0..30%): Pulsing cyan/white charge orb + converging energy lines at OriginDip.
            double p = t / 0.30;
            double pulse = 1.0 + (0.18 * Math.Sin(t * 58.0));

            HideRects(eff);

            if (eff.Ellipses.Count >= 1)
            {
                double r = (12.0 + (26.0 * p)) * pulse * scale;
                PositionEllipse(eff.Ellipses[0], ox, oy, r, r, cyanBrush, whiteBrush, 2.0, 0.30 + (0.50 * p));
            }

            if (eff.Ellipses.Count >= 2)
            {
                double r = (6.0 + (14.0 * p)) * pulse * scale;
                PositionEllipse(eff.Ellipses[1], ox, oy, r, r, whiteBrush, null, 0.0, Math.Min(flashCap, 0.15 + (0.20 * p)));
            }

            if (eff.Ellipses.Count >= 3)
            {
                eff.Ellipses[2].Opacity = 0.0;
            }

            for (int i = 0; i < eff.Lines.Count; i++)
            {
                Line line = eff.Lines[i];
                double a = (i * (Math.PI * 2.0 / Math.Max(1, eff.Lines.Count))) + (p * 1.4);
                double outerR = (115.0 * (1.0 - (p * 0.72))) * scale;
                double innerR = Math.Max(10.0, outerR - (34.0 * scale));
                line.X1 = ox + (Math.Cos(a) * outerR);
                line.Y1 = oy + (Math.Sin(a) * outerR);
                line.X2 = ox + (Math.Cos(a) * innerR);
                line.Y2 = oy + (Math.Sin(a) * innerR);
                line.Stroke = (i & 1) == 0 ? cyanBrush : whiteBrush;
                line.StrokeThickness = 2.0 + (1.5 * p);
                line.Opacity = Math.Clamp(0.25 + (0.70 * p), 0.0, 0.92);
            }

            if (eff.Sprites.Count >= 1)
            {
                if (p > 0.45)
                {
                    double sp = (p - 0.45) / 0.55;
                    DrawSpriteByProgress(eff.Sprites[0], "dbz_vfx_clash_spark", "spark", sp, ox, oy, 72.0 * scale, 72.0 * scale, sp * 120.0, 0.65 * sp);
                }
                else
                {
                    eff.Sprites[0].Opacity = 0.0;
                }
            }

            if (eff.Sprites.Count >= 2)
            {
                eff.Sprites[1].Opacity = 0.0;
            }
        }
        else if (t < 0.85)
        {
            // Phase 2 (30..85%): 3-layer gradient beam + animated dbz_vfx_clash_spark sprite.
            double p = (t - 0.30) / 0.55;
            double extend = Math.Clamp(p * 4.5, 0.0, 1.0);
            double beamLen = fullDist * extend;
            double pulse = 1.0 + (0.14 * Math.Sin(t * 48.0));

            HideLines(eff);

            DrawBeamRect(eff, 0, ox, oy, beamLen, 54.0 * pulse * scale, angleDeg, _beamOuterBrush, 0.85);
            DrawBeamRect(eff, 1, ox, oy, beamLen, 30.0 * pulse * scale, angleDeg, _beamMidBrush, 0.95);
            DrawBeamRect(eff, 2, ox, oy, beamLen, 13.0 * pulse * scale, angleDeg, _beamCoreBrush, 0.98);

            // Muzzle flare at OriginDip
            if (eff.Ellipses.Count >= 1)
            {
                double r = 34.0 * pulse * scale;
                PositionEllipse(eff.Ellipses[0], ox, oy, r, r, blueBrush, cyanBrush, 2.5, 0.55);
            }

            if (eff.Ellipses.Count >= 2)
            {
                double r = 18.0 * pulse * scale;
                PositionEllipse(eff.Ellipses[1], ox, oy, r, r, whiteBrush, null, 0.0, flashCap);
            }

            // Impact shockwave at beam tip
            double tipX = ox + (dx * extend);
            double tipY = oy + (dy * extend);
            if (eff.Ellipses.Count >= 3)
            {
                double ringPhase = (p * 3.0) % 1.0;
                double r = (18.0 + (48.0 * ringPhase)) * scale;
                PositionEllipse(eff.Ellipses[2], tipX, tipY, r, r * 0.8, null, cyanBrush, 3.0 * (1.0 - ringPhase) + 1.0, (1.0 - ringPhase) * 0.85);
            }

            if (eff.Sprites.Count >= 1)
            {
                double sparkCycle = (p * 2.5) % 1.0;
                DrawSpriteByProgress(eff.Sprites[0], "dbz_vfx_clash_spark", "spark", sparkCycle, ox, oy, 108.0 * scale, 108.0 * scale, angleDeg + (p * 180.0), 0.90);
            }

            if (eff.Sprites.Count >= 2)
            {
                if (extend >= 0.85)
                {
                    double impactCycle = ((p - 0.18) * 1.4) % 1.0;
                    DrawSpriteByProgress(eff.Sprites[1], "dbz_vfx_clash_spark", "spark", Math.Max(0.0, impactCycle), tipX, tipY, 100.0 * scale, 100.0 * scale, -angleDeg, 0.85);
                }
                else
                {
                    eff.Sprites[1].Opacity = 0.0;
                }
            }
        }
        else
        {
            // Phase 3 (85..100%): Beam taper + impact shockwave + dbz_vfx_explosion sprite.
            double p = (t - 0.85) / 0.15;
            double taper = Math.Clamp(1.0 - p, 0.0, 1.0);

            HideLines(eff);

            DrawBeamRect(eff, 0, ox, oy, fullDist, Math.Max(2.0, 48.0 * taper * scale), angleDeg, _beamOuterBrush, 0.75 * taper);
            DrawBeamRect(eff, 1, ox, oy, fullDist, Math.Max(1.5, 24.0 * taper * scale), angleDeg, _beamMidBrush, 0.85 * taper);
            DrawBeamRect(eff, 2, ox, oy, fullDist, Math.Max(1.0, 10.0 * taper * scale), angleDeg, _beamCoreBrush, 0.90 * taper);

            if (eff.Ellipses.Count >= 1)
            {
                double r = 26.0 * taper * scale;
                PositionEllipse(eff.Ellipses[0], ox, oy, r, r, cyanBrush, null, 0.0, 0.40 * taper);
            }

            if (eff.Ellipses.Count >= 2)
            {
                eff.Ellipses[1].Opacity = 0.0;
            }

            if (eff.Ellipses.Count >= 3)
            {
                double r = (28.0 + (78.0 * p)) * scale;
                PositionEllipse(eff.Ellipses[2], tx, ty, r, r, null, cyanBrush, Math.Max(1.0, 4.0 * taper), 0.90 * taper);
            }

            if (eff.Sprites.Count >= 1)
            {
                eff.Sprites[0].Opacity = 0.0;
            }

            if (eff.Sprites.Count >= 2)
            {
                double expSize = (132.0 + (54.0 * p)) * scale;
                DrawSpriteByProgress(eff.Sprites[1], "dbz_vfx_explosion", "boom", p, tx, ty, expSize, expSize, 0.0, 0.95 * Math.Min(1.0, taper * 1.4));
            }
        }
    }

    private void UpdateSsjTransform(
        ActiveEffect eff,
        double t,
        double easeOut,
        double fade,
        SolidColorBrush accentBrush,
        SolidColorBrush whiteBrush)
    {
        double ox = eff.OriginDip.X;
        double oy = eff.OriginDip.Y;
        double scale = Math.Clamp(eff.Intensity, 0.45, 1.35);
        double flashCap = GetFlashCap(WcagFlashOpacityCap);

        SolidColorBrush goldBrush = GetBrush(WpfColor.FromArgb(245, 255, 213, 79));
        SolidColorBrush cyanBoltBrush = GetBrush(WpfColor.FromArgb(240, 128, 222, 234));

        // Envelope: quick rise (0..18%), hold/crackle (18..75%), fade out (75..100%).
        double env = t < 0.18
            ? t / 0.18
            : (t > 0.75 ? Math.Clamp((1.0 - t) / 0.25, 0.0, 1.0) : 1.0);
        double pulse = 1.0 + (0.12 * Math.Sin(t * 42.0));

        // Golden energy pillar rising from OriginDip toward top of monitor.
        double pillarH = Math.Max(260.0, oy + 40.0);
        double outerW = (84.0 * pulse * env + 14.0) * scale;
        double innerW = (34.0 * pulse * env + 6.0) * scale;

        if (eff.Rects.Count >= 1)
        {
            WpfRectangle outer = eff.Rects[0];
            outer.Width = outerW;
            outer.Height = pillarH;
            outer.Fill = _ssjPillarOuterBrush;
            outer.Stroke = null;
            outer.RadiusX = outerW * 0.4;
            outer.RadiusY = 18.0;
            ResetRectTransform(outer);
            Canvas.SetLeft(outer, ox - (outerW * 0.5));
            Canvas.SetTop(outer, oy - pillarH + 36.0);
            outer.Opacity = env * (_reduceFlashing ? 0.42 : 0.65);
        }

        if (eff.Rects.Count >= 2)
        {
            WpfRectangle inner = eff.Rects[1];
            inner.Width = innerW;
            inner.Height = pillarH;
            inner.Fill = _ssjPillarInnerBrush;
            inner.Stroke = null;
            inner.RadiusX = innerW * 0.45;
            inner.RadiusY = 14.0;
            ResetRectTransform(inner);
            Canvas.SetLeft(inner, ox - (innerW * 0.5));
            Canvas.SetTop(inner, oy - pillarH + 36.0);
            inner.Opacity = env * (_reduceFlashing ? 0.35 : 0.60);
        }

        // Expanding golden aura rings (2 ellipses) + WCAG-capped flash orb (<= 0.35).
        if (eff.Ellipses.Count >= 1)
        {
            double ringP = (t * 2.0) % 1.0;
            double rx = (28.0 + (96.0 * ringP)) * scale;
            double ry = (14.0 + (34.0 * ringP)) * scale;
            PositionEllipse(eff.Ellipses[0], ox, oy + 14.0, rx, ry, null, goldBrush, 3.5 * (1.0 - ringP) + 0.8, (1.0 - ringP) * env * 0.90);
        }

        if (eff.Ellipses.Count >= 2)
        {
            double ringP = ((t * 2.0) + 0.5) % 1.0;
            double rx = (22.0 + (78.0 * ringP)) * scale;
            double ry = (10.0 + (26.0 * ringP)) * scale;
            PositionEllipse(eff.Ellipses[1], ox, oy + 14.0, rx, ry, null, accentBrush, 2.5 * (1.0 - ringP) + 0.6, (1.0 - ringP) * env * 0.75);
        }

        if (eff.Ellipses.Count >= 3)
        {
            double r = (36.0 + (48.0 * easeOut)) * scale;
            // Strictly clamped <= 0.35 (and <= 0.25 when ReduceFlashing is active).
            double flashOp = Math.Min(flashCap, fade * env * 0.40);
            PositionEllipse(eff.Ellipses[2], ox, oy - 12.0, r, r, whiteBrush, goldBrush, 1.5, flashOp);
        }

        // Multi-segment branching cyan/gold lightning bolts (re-seeded every ~75ms deterministically).
        int stepBucket = (int)(eff.ElapsedSec / 0.075);
        int boltSeed = (eff.Seed * 397) ^ (stepBucket * 7919);

        // Bolt A (left-upper 3 segments + 1 branch) and Bolt B (right-upper 3 segments + 1 branch).
        DrawLightningChain(eff.Lines, 0, ox - (34.0 * scale), oy - (190.0 * scale), ox - (12.0 * scale), oy + 12.0, boltSeed, cyanBoltBrush, whiteBrush, env * 0.92, scale);
        DrawLightningChain(eff.Lines, 4, ox + (38.0 * scale), oy - (180.0 * scale), ox + (14.0 * scale), oy + 14.0, boltSeed ^ 0x5A5A5, goldBrush, cyanBoltBrush, env * 0.90, scale);

        // dbz_vfx_clash_spark flash strictly capped <= 0.35 when ReduceFlashing or WCAG flash cap.
        if (eff.Sprites.Count >= 1)
        {
            double sp = (t * 2.2) % 1.0;
            double size = (118.0 + (34.0 * easeOut)) * scale;
            double spriteOp = Math.Min(flashCap, env * 0.45);
            DrawSpriteByProgress(eff.Sprites[0], "dbz_vfx_clash_spark", "spark", sp, ox, oy - 16.0, size, size, sp * 90.0, spriteOp);
        }
    }

    private void UpdateThunderSpear(ActiveEffect eff, double t, SolidColorBrush whiteBrush)
    {
        double ox = eff.OriginDip.X;
        double oy = eff.OriginDip.Y;
        double tx = eff.TargetDip.X;
        double ty = eff.TargetDip.Y;
        double dx = tx - ox;
        double dy = ty - oy;
        if ((dx * dx) + (dy * dy) < 10000.0)
        {
            ox = tx - 260.0;
            oy = ty - 90.0;
            dx = tx - ox;
            dy = ty - oy;
        }

        double scale = Math.Clamp(eff.Intensity, 0.5, 1.35);
        double flashCap = GetFlashCap(WcagFlashOpacityCap);
        SolidColorBrush wireBrush = GetBrush(WpfColor.FromArgb(220, 224, 247, 250));
        SolidColorBrush smokeBrush = GetBrush(WpfColor.FromArgb(170, 207, 216, 220));
        SolidColorBrush orangeBrush = GetBrush(WpfColor.FromArgb(240, 255, 110, 64));
        SolidColorBrush crimsonBrush = GetBrush(WpfColor.FromArgb(235, 255, 23, 68));

        if (t < 0.45)
        {
            // Phase 1 (0..45%): Flying aot_vfx_thunder_spear sprite along wire/smoke Line from OriginDip to TargetDip.
            double p = t / 0.45;
            double arcLift = Math.Sin(p * Math.PI) * 32.0 * scale;
            double sx = ox + (dx * p);
            double sy = oy + (dy * p) - arcLift;

            // Compute instantaneous tangent angle along slight arc for sprite orientation.
            double nextP = Math.Min(1.0, p + 0.02);
            double nx = ox + (dx * nextP);
            double ny = oy + (dy * nextP) - (Math.Sin(nextP * Math.PI) * 32.0 * scale);
            double angleDeg = Math.Atan2(ny - sy, nx - sx) * (180.0 / Math.PI);

            if (eff.Lines.Count >= 1)
            {
                Line wire = eff.Lines[0];
                wire.X1 = ox;
                wire.Y1 = oy;
                wire.X2 = sx;
                wire.Y2 = sy;
                wire.Stroke = wireBrush;
                wire.StrokeThickness = 1.6;
                wire.Opacity = 0.85;
            }

            if (eff.Lines.Count >= 2)
            {
                double trailP = Math.Max(0.0, p - 0.25);
                double trailX = ox + (dx * trailP);
                double trailY = oy + (dy * trailP) - (Math.Sin(trailP * Math.PI) * 32.0 * scale);
                Line smoke = eff.Lines[1];
                smoke.X1 = trailX;
                smoke.Y1 = trailY;
                smoke.X2 = sx;
                smoke.Y2 = sy;
                smoke.Stroke = smokeBrush;
                smoke.StrokeThickness = 5.5 * scale;
                smoke.StrokeStartLineCap = PenLineCap.Round;
                smoke.StrokeEndLineCap = PenLineCap.Round;
                smoke.Opacity = 0.55;
            }

            HideEllipses(eff);

            if (eff.Sprites.Count >= 1)
            {
                DrawSpriteByTime(eff.Sprites[0], "aot_vfx_thunder_spear", "fly", eff.ElapsedSec, sx, sy, 128.0 * scale, 48.0 * scale, angleDeg, 0.98);
            }

            if (eff.Sprites.Count >= 2) eff.Sprites[1].Opacity = 0.0;
            if (eff.Sprites.Count >= 3) eff.Sprites[2].Opacity = 0.0;
        }
        else
        {
            // Phase 2 (45..100%): Massive aot_vfx_explosion + aot_vfx_steam sprite animation + radial orange/crimson shockwaves.
            double p = (t - 0.45) / 0.55;
            double ease = 1.0 - ((1.0 - p) * (1.0 - p));
            double fade = Math.Clamp(1.0 - p, 0.0, 1.0);

            // Fade trailing wire quickly after detonation.
            if (eff.Lines.Count >= 1)
            {
                eff.Lines[0].X1 = ox;
                eff.Lines[0].Y1 = oy;
                eff.Lines[0].X2 = tx;
                eff.Lines[0].Y2 = ty;
                eff.Lines[0].Opacity = Math.Max(0.0, (1.0 - (p * 3.0)) * 0.5);
            }

            if (eff.Lines.Count >= 2)
            {
                eff.Lines[1].Opacity = 0.0;
            }

            // Hide spear projectile on detonation.
            if (eff.Sprites.Count >= 1)
            {
                eff.Sprites[0].Opacity = 0.0;
            }

            // Radial orange/crimson shockwave rings + WCAG-safe flash core.
            if (eff.Ellipses.Count >= 1)
            {
                double r = (24.0 + (125.0 * ease)) * scale;
                PositionEllipse(eff.Ellipses[0], tx, ty, r, r, null, orangeBrush, Math.Max(1.2, 5.0 * fade), fade * 0.92);
            }

            if (eff.Ellipses.Count >= 2)
            {
                double r = (16.0 + (88.0 * ease)) * scale;
                PositionEllipse(eff.Ellipses[1], tx, ty, r, r, null, crimsonBrush, Math.Max(1.0, 3.5 * fade), fade * 0.85);
            }

            if (eff.Ellipses.Count >= 3)
            {
                double r = (44.0 * (1.0 - (ease * 0.5))) * scale;
                PositionEllipse(eff.Ellipses[2], tx, ty, r, r, whiteBrush, orangeBrush, 2.0, Math.Min(flashCap, fade * 0.50));
            }

            // Massive aot_vfx_explosion sprite.
            if (eff.Sprites.Count >= 2)
            {
                double expSize = (180.0 + (70.0 * ease)) * scale;
                DrawSpriteByProgress(eff.Sprites[1], "aot_vfx_explosion", "boom", Math.Min(1.0, p * 1.15), tx, ty, expSize, expSize, 0.0, Math.Min(1.0, fade * 1.35));
            }

            // Billowing aot_vfx_steam sprite slightly offset upward.
            if (eff.Sprites.Count >= 3)
            {
                double steamSize = (148.0 + (60.0 * ease)) * scale;
                DrawSpriteByProgress(eff.Sprites[2], "aot_vfx_steam", "puff", p, tx, ty - (24.0 * ease * scale), steamSize, steamSize, p * 22.0, fade * 0.85);
            }
        }
    }

    private void UpdateOdmSlash(
        ActiveEffect eff,
        double t,
        double easeOut,
        double fade,
        SolidColorBrush accentBrush,
        SolidColorBrush whiteBrush)
    {
        double ox = eff.OriginDip.X;
        double oy = eff.OriginDip.Y;
        double tx = eff.TargetDip.X;
        double ty = eff.TargetDip.Y;
        if (Math.Abs(tx - ox) < 24.0 && Math.Abs(ty - oy) < 24.0)
        {
            tx = ox + 170.0;
            ty = oy - 130.0;
        }

        double scale = Math.Clamp(eff.Intensity, 0.5, 1.35);
        SolidColorBrush silverBrush = GetBrush(WpfColor.FromArgb(245, 236, 239, 241));
        SolidColorBrush cyanBrush = GetBrush(WpfColor.FromArgb(235, 128, 222, 234));

        // Line 0: ODM wire anchor line.
        if (eff.Lines.Count >= 1)
        {
            double wireExt = Math.Clamp(t * 5.0, 0.0, 1.0);
            Line wire = eff.Lines[0];
            wire.X1 = ox;
            wire.Y1 = oy;
            wire.X2 = ox + ((tx - ox) * wireExt);
            wire.Y2 = oy + ((ty - oy) * wireExt);
            wire.Stroke = silverBrush;
            wire.StrokeThickness = 1.8;
            wire.Opacity = fade * 0.85;
        }

        // Lines 1..6: Fast crisscrossing 360° silver/cyan slash lines with staggered bursts.
        for (int i = 1; i < eff.Lines.Count; i++)
        {
            Line slash = eff.Lines[i];
            int idx = i - 1;
            double startT = idx * 0.09;
            double localP = (t - startT) / 0.42;
            if (localP <= 0.0 || localP >= 1.0)
            {
                slash.Opacity = 0.0;
                continue;
            }

            double slashFade = Math.Sin(localP * Math.PI);
            double baseAngle = (idx * 0.92) + (eff.Seed * 0.37);
            double halfLen = (68.0 + (48.0 * localP)) * scale;
            double offsetX = Math.Cos(baseAngle + 1.57) * ((idx - 2.5) * 14.0 * scale);
            double offsetY = Math.Sin(baseAngle + 1.57) * ((idx - 2.5) * 14.0 * scale);

            double dx = Math.Cos(baseAngle) * halfLen;
            double dy = Math.Sin(baseAngle) * halfLen;

            slash.X1 = ox + offsetX - dx;
            slash.Y1 = oy + offsetY - dy;
            slash.X2 = ox + offsetX + dx;
            slash.Y2 = oy + offsetY + dy;
            slash.Stroke = (idx & 1) == 0 ? whiteBrush : cyanBrush;
            slash.StrokeThickness = (idx & 1) == 0 ? 3.5 : 2.6;
            slash.StrokeStartLineCap = PenLineCap.Triangle;
            slash.StrokeEndLineCap = PenLineCap.Triangle;
            slash.Opacity = slashFade * 0.95;
        }

        // Spin ring ellipse.
        if (eff.Ellipses.Count >= 1)
        {
            double r = (34.0 + (58.0 * easeOut)) * scale;
            PositionEllipse(eff.Ellipses[0], ox, oy, r, r * 0.55, null, accentBrush, 2.5 * fade + 0.6, fade * 0.80);
        }

        // aot_vfx_slash animated sprite (2 rapid passes over effect duration).
        if (eff.Sprites.Count >= 1)
        {
            double slashP = (t * 2.0) % 1.0;
            double slashRot = (t < 0.5 ? -28.0 : 142.0) + (slashP * 40.0);
            double slashSize = (156.0 + (32.0 * easeOut)) * scale;
            DrawSpriteByProgress(eff.Sprites[0], "aot_vfx_slash", "slash", slashP, ox, oy, slashSize, slashSize, slashRot, Math.Min(1.0, fade * 1.4));
        }

        // aot_vfx_spark animated sprite at slash center.
        if (eff.Sprites.Count >= 2)
        {
            double sparkP = (t * 2.5) % 1.0;
            double sparkSize = (86.0 + (20.0 * easeOut)) * scale;
            DrawSpriteByProgress(eff.Sprites[1], "aot_vfx_spark", "spark", sparkP, ox + (18.0 * Math.Cos(t * 16.0)), oy + (12.0 * Math.Sin(t * 16.0)), sparkSize, sparkSize, t * 240.0, fade * 0.92);
        }
    }

    private void UpdateSaveFlash(
        ActiveEffect eff,
        double t,
        double easeOut,
        double fade,
        SolidColorBrush accentBrush,
        SolidColorBrush whiteBrush)
    {
        // Strictly eye-safe non-intrusive opacity <= 0.35 (<= 0.25 when ReduceFlashing).
        double maxOp = GetFlashCap(WcagFlashOpacityCap);
        double envelope = Math.Sin(t * Math.PI);
        double safeOp = Math.Min(maxOp, envelope * maxOp);

        Rect frame = !eff.TargetRectDip.IsEmpty && eff.TargetRectDip.Width >= 40.0 && eff.TargetRectDip.Height >= 40.0
            ? eff.TargetRectDip
            : new Rect(eff.OriginDip.X - 110.0, eff.OriginDip.Y - 70.0, 220.0, 140.0);

        if (eff.Rects.Count >= 1)
        {
            WpfRectangle border = eff.Rects[0];
            double pad = 4.0 * easeOut;
            border.Width = frame.Width + (pad * 2.0);
            border.Height = frame.Height + (pad * 2.0);
            border.Fill = null;
            border.Stroke = accentBrush;
            border.StrokeThickness = 2.5;
            border.RadiusX = 6.0;
            border.RadiusY = 6.0;
            ResetRectTransform(border);
            Canvas.SetLeft(border, frame.Left - pad);
            Canvas.SetTop(border, frame.Top - pad);
            border.Opacity = safeOp;
        }

        // 6 crisp subtle speedlines framing top/left/right edges of TargetRectDip.
        double lineSpan = Math.Min(120.0, frame.Width * 0.28) * (0.45 + (0.55 * easeOut));
        for (int i = 0; i < eff.Lines.Count; i++)
        {
            Line l = eff.Lines[i];
            l.Stroke = (i & 1) == 0 ? accentBrush : whiteBrush;
            l.StrokeThickness = 2.0;
            l.Opacity = safeOp;

            switch (i)
            {
                case 0: // top-left horizontal glide
                    l.X1 = frame.Left + 8.0;
                    l.Y1 = frame.Top + 2.0;
                    l.X2 = frame.Left + 8.0 + lineSpan;
                    l.Y2 = frame.Top + 2.0;
                    break;
                case 1: // top-right horizontal glide
                    l.X1 = frame.Right - 8.0 - lineSpan;
                    l.Y1 = frame.Top + 2.0;
                    l.X2 = frame.Right - 8.0;
                    l.Y2 = frame.Top + 2.0;
                    break;
                case 2: // top-left vertical accent
                    l.X1 = frame.Left + 2.0;
                    l.Y1 = frame.Top + 8.0;
                    l.X2 = frame.Left + 2.0;
                    l.Y2 = frame.Top + 8.0 + (lineSpan * 0.55);
                    break;
                case 3: // top-right vertical accent
                    l.X1 = frame.Right - 2.0;
                    l.Y1 = frame.Top + 8.0;
                    l.X2 = frame.Right - 2.0;
                    l.Y2 = frame.Top + 8.0 + (lineSpan * 0.55);
                    break;
                case 4: // bottom-left corner tick
                    l.X1 = frame.Left + 8.0;
                    l.Y1 = frame.Bottom - 2.0;
                    l.X2 = frame.Left + 8.0 + (lineSpan * 0.7);
                    l.Y2 = frame.Bottom - 2.0;
                    break;
                default: // bottom-right corner tick
                    l.X1 = frame.Right - 8.0 - (lineSpan * 0.7);
                    l.Y1 = frame.Bottom - 2.0;
                    l.X2 = frame.Right - 8.0;
                    l.Y2 = frame.Bottom - 2.0;
                    break;
            }
        }

        // 2 aot_vfx_spark sparkles at upper corners of TargetRectDip, eye-safe opacity <= 0.35.
        if (eff.Sprites.Count >= 1)
        {
            double s = 54.0 + (18.0 * easeOut);
            DrawSpriteByProgress(eff.Sprites[0], "aot_vfx_spark", "spark", t, frame.Left + 16.0, frame.Top + 12.0, s, s, t * 70.0, Math.Min(maxOp, fade * maxOp));
        }

        if (eff.Sprites.Count >= 2)
        {
            double s = 54.0 + (18.0 * easeOut);
            DrawSpriteByProgress(eff.Sprites[1], "aot_vfx_spark", "spark", t, frame.Right - 16.0, frame.Top + 12.0, s, s, -t * 70.0, Math.Min(maxOp, fade * maxOp));
        }
    }

    private void UpdateUndoShatter(
        ActiveEffect eff,
        double t,
        double easeOut,
        double fade,
        SolidColorBrush accentBrush,
        SolidColorBrush whiteBrush)
    {
        double ox = eff.OriginDip.X;
        double oy = eff.OriginDip.Y;
        double scale = Math.Clamp(eff.Intensity, 0.5, 1.35);
        SolidColorBrush cyanBrush = GetBrush(WpfColor.FromArgb(230, 128, 222, 234));

        // Concentric rewind/shatter rings (brief inward rewind 0..25%, then outward shatter 25..100%).
        double radiusCurve = t < 0.25
            ? 46.0 - (24.0 * (t / 0.25))
            : 22.0 + (82.0 * ((t - 0.25) / 0.75));

        if (eff.Ellipses.Count >= 1)
        {
            double r = radiusCurve * scale;
            PositionEllipse(eff.Ellipses[0], ox, oy, r, r, null, accentBrush, Math.Max(1.0, 3.5 * fade), fade * 0.90);
        }

        if (eff.Ellipses.Count >= 2)
        {
            double r = Math.Max(10.0, (radiusCurve * 0.62) * scale);
            PositionEllipse(eff.Ellipses[1], ox, oy, r, r, null, cyanBrush, Math.Max(0.8, 2.2 * fade), fade * 0.75);
        }

        // 6 jagged fracture lines radiating & splitting from OriginDip.
        for (int i = 0; i < eff.Lines.Count; i++)
        {
            Line frac = eff.Lines[i];
            double angle = (i * (Math.PI * 2.0 / Math.Max(1, eff.Lines.Count))) + 0.35 + (t * 0.4);
            double innerR = (10.0 + (26.0 * easeOut)) * scale;
            double outerR = (28.0 + (74.0 * easeOut)) * scale;
            double jitter = ((i & 1) == 0 ? 1.0 : -1.0) * 9.0 * scale;

            frac.X1 = ox + (Math.Cos(angle) * innerR);
            frac.Y1 = oy + (Math.Sin(angle) * innerR);
            frac.X2 = ox + (Math.Cos(angle) * outerR) + (Math.Sin(angle) * jitter);
            frac.Y2 = oy + (Math.Sin(angle) * outerR) - (Math.Cos(angle) * jitter);
            frac.Stroke = (i % 3 == 0) ? whiteBrush : ((i & 1) == 0 ? accentBrush : cyanBrush);
            frac.StrokeThickness = Math.Max(1.0, 2.8 * fade);
            frac.Opacity = fade * 0.92;
        }

        // dbz_vfx_clash_spark sprite at shatter center.
        if (eff.Sprites.Count >= 1)
        {
            double size = (96.0 + (34.0 * easeOut)) * scale;
            DrawSpriteByProgress(eff.Sprites[0], "dbz_vfx_clash_spark", "spark", t, ox, oy, size, size, -t * 140.0, fade * 0.90);
        }
    }

    private void UpdateWindowVanish(
        ActiveEffect eff,
        double t,
        double easeOut,
        double fade,
        SolidColorBrush accentBrush)
    {
        double ox = eff.OriginDip.X;
        double oy = eff.OriginDip.Y;
        double scale = Math.Clamp(eff.Intensity, 0.5, 1.3);

        if (eff.Ellipses.Count >= 1)
        {
            double r = (24.0 + (62.0 * easeOut)) * scale;
            PositionEllipse(eff.Ellipses[0], ox, oy, r, r, null, accentBrush, Math.Max(1.0, 2.5 * fade), fade * 0.55);
        }

        // aot_vfx_steam puff at closed window center.
        if (eff.Sprites.Count >= 1)
        {
            double steamSize = (138.0 + (48.0 * easeOut)) * scale;
            DrawSpriteByProgress(eff.Sprites[0], "aot_vfx_steam", "puff", t, ox, oy - (14.0 * easeOut), steamSize, steamSize, t * 18.0, fade * 0.88);
        }

        // dbz_vfx_explosion mini puff.
        if (eff.Sprites.Count >= 2)
        {
            double miniP = Math.Min(1.0, t * 1.45);
            double miniFade = Math.Clamp(1.0 - (t * 1.35), 0.0, 1.0);
            double puffSize = (78.0 + (32.0 * miniP)) * scale;
            DrawSpriteByProgress(eff.Sprites[1], "dbz_vfx_explosion", "boom", miniP, ox, oy, puffSize, puffSize, 0.0, miniFade * 0.78);
        }
    }

    private void UpdateBeatPulse(ActiveEffect eff, double easeOut, double fade)
    {
        double ox = eff.OriginDip.X;
        double oy = eff.OriginDip.Y;
        double scale = Math.Clamp(eff.Intensity, 0.25, 1.5);
        double maxOp = _reduceFlashing ? 0.35 : 0.82;

        SolidColorBrush goldBrush = GetBrush(WpfColor.FromArgb(240, 255, 213, 79));
        SolidColorBrush cyanBrush = GetBrush(WpfColor.FromArgb(230, 79, 195, 247));
        SolidColorBrush whiteBrush = GetBrush(WpfColor.FromArgb(220, 255, 255, 255));

        if (eff.Ellipses.Count >= 1)
        {
            double r = (24.0 + (78.0 * easeOut * scale));
            PositionEllipse(eff.Ellipses[0], ox, oy, r, r, null, goldBrush, Math.Max(1.2, (3.8 * scale) * fade), fade * maxOp);
        }

        if (eff.Ellipses.Count >= 2)
        {
            double r = (16.0 + (54.0 * easeOut * scale));
            PositionEllipse(eff.Ellipses[1], ox, oy, r, r, null, cyanBrush, Math.Max(1.0, (2.6 * scale) * fade), fade * maxOp * 0.85);
        }

        if (eff.Ellipses.Count >= 3)
        {
            double r = (10.0 + (32.0 * easeOut * scale));
            PositionEllipse(eff.Ellipses[2], ox, oy, r, r, null, whiteBrush, Math.Max(0.8, 1.6 * fade), fade * Math.Min(0.35, maxOp * 0.55));
        }
    }

    private void UpdateDeepBreath(ActiveEffect eff, double t, double easeOut, double fade)
    {
        double ox = eff.OriginDip.X;
        double oy = eff.OriginDip.Y;
        double tx = eff.TargetDip.X;
        double ty = eff.TargetDip.Y;
        double scale = Math.Clamp(eff.Intensity, 0.5, 1.5);

        double sweepX = ox + ((tx - ox) * Math.Clamp((t - 0.12) / 0.72, 0.0, 1.0));
        double sweepY = ty;
        double dx = sweepX - ox;
        double dy = sweepY - oy;
        double len = Math.Max(20.0, Math.Sqrt((dx * dx) + (dy * dy)));
        double angleDeg = Math.Atan2(dy, dx) * (180.0 / Math.PI);

        double beamOp = t < 0.18 ? t / 0.18 : (t > 0.80 ? Math.Max(0.0, (1.0 - t) / 0.20) : 0.94);
        double pulse = 1.0 + (0.14 * Math.Sin(t * 36.0));
        double thick = 56.0 * scale * pulse;

        DrawBeamRect(eff, 0, ox, oy, len, thick * 1.35, angleDeg, _fireOuterBrush, beamOp * 0.86);
        DrawBeamRect(eff, 1, ox, oy, len, thick * 0.82, angleDeg, _fireMidBrush, beamOp * 0.94);
        DrawBeamRect(eff, 2, ox, oy, len, thick * 0.36, angleDeg, _fireCoreBrush, beamOp * 0.98);

        if (eff.Ellipses.Count >= 1)
        {
            double orbR = (28.0 + (18.0 * Math.Sin(t * 28.0))) * scale;
            double flashCap = GetFlashCap(0.32);
            PositionEllipse(eff.Ellipses[0], ox, oy, orbR, orbR, _fireMidBrush, _fireCoreBrush, 2.5, Math.Min(flashCap, beamOp * flashCap));
        }

        if (eff.Ellipses.Count >= 2)
        {
            double ringR = (24.0 + (96.0 * easeOut)) * scale;
            PositionEllipse(eff.Ellipses[1], sweepX, sweepY, ringR, ringR * 0.42, null, GetBrush(WpfColor.FromArgb(230, 255, 112, 32)), Math.Max(1.2, 5.0 * fade), fade * 0.88);
        }

        if (eff.Sprites.Count >= 1)
        {
            double s = (138.0 + (54.0 * easeOut)) * scale;
            DrawSpriteByProgress(eff.Sprites[0], "wc_vfx_fire_burst", "boom", (t * 2.2) % 1.0, sweepX, sweepY - 26.0, s, s, t * 40.0, beamOp * 0.96);
        }

        if (eff.Sprites.Count >= 2)
        {
            double midX = (ox + sweepX) * 0.5;
            double midY = (oy + sweepY) * 0.5;
            double s = (112.0 + (38.0 * easeOut)) * scale;
            DrawSpriteByProgress(eff.Sprites[1], "wc_vfx_fire_burst", "boom", ((t * 2.2) + 0.45) % 1.0, midX, midY, s, s, -t * 35.0, beamOp * 0.85);
        }
    }

    private void UpdateCataclysm(ActiveEffect eff, double t, double easeOut, double fade)
    {
        Rect area = eff.TargetRectDip.IsEmpty ? new Rect(0, 0, Width, Height) : eff.TargetRectDip;
        double baseY = Math.Max(area.Top + 40.0, area.Bottom - 10.0);
        double scale = Math.Clamp(eff.Intensity, 0.5, 1.5);
        SolidColorBrush outerLava = GetBrush(WpfColor.FromArgb(235, 255, 86, 16));
        SolidColorBrush coreLava = GetBrush(WpfColor.FromArgb(250, 255, 224, 96));

        double crackOp = t < 0.14 ? t / 0.14 : (t > 0.72 ? Math.Max(0.0, (1.0 - t) / 0.28) : 0.94);

        for (int i = 0; i < eff.Lines.Count; i++)
        {
            Line l = eff.Lines[i];
            int idx = i / 2;
            double xBase = area.Left + (area.Width * (0.14 + (idx * 0.22)));
            double spread = (idx % 2 == 0 ? 1.0 : -1.0) * (76.0 + ((idx * 17) % 34)) * scale * Math.Min(1.0, t * 2.6);
            double height = (58.0 + ((idx * 29) % 44)) * scale * Math.Min(1.0, t * 2.6);
            l.X1 = xBase;
            l.Y1 = baseY;
            l.X2 = xBase + spread;
            l.Y2 = baseY - height;
            bool isCore = (i & 1) == 1;
            l.Stroke = isCore ? coreLava : outerLava;
            l.StrokeThickness = isCore ? 3.2 : 8.5;
            l.StrokeStartLineCap = PenLineCap.Round;
            l.StrokeEndLineCap = PenLineCap.Round;
            l.Opacity = crackOp;
        }

        if (eff.Ellipses.Count >= 1)
        {
            double r = (36.0 + (220.0 * easeOut)) * scale;
            PositionEllipse(eff.Ellipses[0], area.Left + (area.Width * 0.5), baseY - 12.0, r, r * 0.28, null, outerLava, Math.Max(1.5, 7.0 * fade), fade * 0.85);
        }

        if (eff.Ellipses.Count >= 2)
        {
            double r = (24.0 + (120.0 * easeOut)) * scale;
            double flashCap = GetFlashCap(0.32);
            PositionEllipse(eff.Ellipses[1], area.Left + (area.Width * 0.5), baseY - 18.0, r, r * 0.45, _fireMidBrush, null, 0.0, Math.Min(flashCap, fade * flashCap));
        }

        for (int i = 0; i < eff.Sprites.Count; i++)
        {
            double px = area.Left + (area.Width * (0.24 + (i * 0.26)));
            double s = (146.0 + (58.0 * easeOut)) * scale;
            double phase = Math.Clamp((t - (i * 0.10)) / 0.80, 0.0, 1.0);
            DrawSpriteByProgress(eff.Sprites[i], "wc_vfx_magma_crack", "erupt", phase, px, baseY - (56.0 * scale), s, s, 0.0, crackOp);
        }
    }

    private void UpdateFelSlash(ActiveEffect eff, double t, double easeOut, double fade, SolidColorBrush whiteBrush)
    {
        double ox = eff.OriginDip.X;
        double oy = eff.OriginDip.Y;
        double tx = eff.TargetDip.X;
        double ty = eff.TargetDip.Y;
        double scale = Math.Clamp(eff.Intensity, 0.5, 1.5);
        SolidColorBrush felBrush = GetBrush(WpfColor.FromArgb(245, 57, 255, 20));
        SolidColorBrush felCore = GetBrush(WpfColor.FromArgb(245, 195, 255, 155));

        double cx = ox + ((tx - ox) * Math.Min(1.0, t * 1.4));
        double cy = oy + ((ty - oy) * Math.Min(1.0, t * 1.4));

        for (int i = 0; i < eff.Lines.Count; i++)
        {
            Line l = eff.Lines[i];
            double ang = (i * (Math.PI / 3.0)) + (t * 2.2) + ((eff.Seed % 7) * 0.2);
            double rad = (62.0 + (34.0 * easeOut)) * scale;
            l.X1 = cx - (Math.Cos(ang) * rad);
            l.Y1 = cy - (Math.Sin(ang) * rad);
            l.X2 = cx + (Math.Cos(ang) * rad);
            l.Y2 = cy + (Math.Sin(ang) * rad);
            l.Stroke = (i % 3 == 0) ? whiteBrush : ((i & 1) == 0 ? felBrush : felCore);
            l.StrokeThickness = Math.Max(1.2, 4.8 * fade);
            l.StrokeStartLineCap = PenLineCap.Round;
            l.StrokeEndLineCap = PenLineCap.Round;
            l.Opacity = fade * 0.94;
        }

        if (eff.Ellipses.Count >= 1)
        {
            double r = (24.0 + (88.0 * easeOut)) * scale;
            PositionEllipse(eff.Ellipses[0], cx, cy, r, r, null, felBrush, Math.Max(1.2, 4.2 * fade), fade * 0.88);
        }

        if (eff.Ellipses.Count >= 2)
        {
            double r = (18.0 + (48.0 * easeOut)) * scale;
            double flashCap = GetFlashCap(0.30);
            PositionEllipse(eff.Ellipses[1], cx, cy, r, r, felCore, null, 0.0, Math.Min(flashCap, fade * flashCap));
        }

        if (eff.Sprites.Count >= 1)
        {
            double s = (138.0 + (42.0 * easeOut)) * scale;
            DrawSpriteByProgress(eff.Sprites[0], "wc_vfx_fel_slash", "slash", t, cx, cy, s, s, -35.0 + (t * 80.0), fade * 0.96);
        }

        if (eff.Sprites.Count >= 2)
        {
            double s = (128.0 + (36.0 * easeOut)) * scale;
            DrawSpriteByProgress(eff.Sprites[1], "wc_vfx_fel_slash", "slash", Math.Min(1.0, t * 1.15), cx + 18.0, cy - 10.0, s, s, 145.0 - (t * 70.0), fade * 0.90);
        }
    }

    private void UpdateDarkArrows(ActiveEffect eff, double t, double easeOut, double fade)
    {
        double ox = eff.OriginDip.X;
        double oy = eff.OriginDip.Y;
        double tx = eff.TargetDip.X;
        double ty = eff.TargetDip.Y;
        double scale = Math.Clamp(eff.Intensity, 0.5, 1.5);
        SolidColorBrush violetBrush = GetBrush(WpfColor.FromArgb(245, 179, 136, 255));
        SolidColorBrush tealBrush = GetBrush(WpfColor.FromArgb(235, 92, 240, 214));

        for (int i = 0; i < eff.Lines.Count; i++)
        {
            Line l = eff.Lines[i];
            double stagger = (i * 0.08);
            double u = Math.Clamp((t - stagger) / 0.45, 0.0, 1.0);
            double offX = ((i - 3.5) * 34.0) * scale;
            double sx = ox + offX;
            double sy = oy + ((i % 2 == 0) ? -18.0 : 18.0);
            double ex = tx + offX;
            double ey = ty + ((i % 3) * 14.0);
            double dx = ex - sx;
            double dy = ey - sy;
            double len = Math.Max(1.0, Math.Sqrt((dx * dx) + (dy * dy)));
            double ux = dx / len;
            double uy = dy / len;
            double px = sx + (dx * u);
            double py = sy + (dy * u);
            l.X1 = px - (ux * 34.0 * scale);
            l.Y1 = py - (uy * 34.0 * scale);
            l.X2 = px + (ux * 22.0 * scale);
            l.Y2 = py + (uy * 22.0 * scale);
            l.Stroke = (i & 1) == 0 ? violetBrush : tealBrush;
            l.StrokeThickness = 3.4;
            l.StrokeStartLineCap = PenLineCap.Round;
            l.StrokeEndLineCap = PenLineCap.Triangle;
            l.Opacity = (t < stagger || u >= 0.99) ? 0.0 : Math.Min(1.0, fade * 1.35);
        }

        if (eff.Ellipses.Count >= 1)
        {
            double r = (22.0 + (116.0 * easeOut)) * scale;
            PositionEllipse(eff.Ellipses[0], tx, ty, r, r, null, violetBrush, Math.Max(1.2, 4.0 * fade), fade * 0.85);
        }

        if (eff.Sprites.Count >= 1)
        {
            double p = Math.Clamp((t - 0.18) / 0.82, 0.0, 1.0);
            double s = (108.0 + (44.0 * p)) * scale;
            DrawSpriteByProgress(eff.Sprites[0], "wc_vfx_dark_volley", "impact", p, tx, ty, s, s, -t * 50.0, t < 0.18 ? 0.0 : fade * 0.96);
        }

        if (eff.Sprites.Count >= 2)
        {
            double p = Math.Clamp((t - 0.32) / 0.68, 0.0, 1.0);
            double s = (96.0 + (36.0 * p)) * scale;
            DrawSpriteByProgress(eff.Sprites[1], "wc_vfx_dark_volley", "impact", p, tx - (46.0 * scale), ty + (14.0 * scale), s, s, t * 65.0, t < 0.32 ? 0.0 : fade * 0.88);
        }
    }

    private void UpdateSteamBurst(ActiveEffect eff, double t, double easeOut, double fade, SolidColorBrush accentBrush)
    {
        double ox = eff.OriginDip.X;
        double oy = eff.OriginDip.Y;
        double scale = Math.Clamp(eff.Intensity, 0.5, 1.3);

        if (eff.Ellipses.Count >= 1)
        {
            double r = (14.0 + (42.0 * easeOut)) * scale;
            PositionEllipse(eff.Ellipses[0], ox, oy, r, r, null, accentBrush, 2.0 * fade + 0.5, fade * 0.5);
        }

        if (eff.Sprites.Count >= 1)
        {
            double s = (108.0 + (34.0 * easeOut)) * scale;
            DrawSpriteByProgress(eff.Sprites[0], "aot_vfx_steam", "puff", t, ox, oy - (12.0 * easeOut), s, s, t * 15.0, fade * 0.85);
        }
    }

    // -------------------------------------------------------------------------
    // Existing Stage 1 / Stage 2 / Stage 5 Primitives Renderers
    // -------------------------------------------------------------------------

    private void UpdateLightning(ActiveEffect eff, double easeOut, double fade, SolidColorBrush accent, SolidColorBrush white)
    {
        double topY = Math.Max(0.0, eff.OriginDip.Y - (260.0 * eff.Intensity));
        double midX = eff.OriginDip.X + 26.0;
        double midY = (topY + eff.OriginDip.Y) * 0.5;

        if (eff.Lines.Count >= 1)
        {
            Line upper = eff.Lines[0];
            upper.X1 = eff.OriginDip.X - 18.0;
            upper.Y1 = topY;
            upper.X2 = midX;
            upper.Y2 = midY;
            upper.Stroke = white;
            upper.StrokeThickness = 3.2;
            upper.Opacity = fade * 0.95;
        }

        if (eff.Lines.Count >= 2)
        {
            Line lower = eff.Lines[1];
            lower.X1 = midX;
            lower.Y1 = midY;
            lower.X2 = eff.OriginDip.X;
            lower.Y2 = eff.OriginDip.Y;
            lower.Stroke = accent;
            lower.StrokeThickness = 3.0;
            lower.Opacity = fade * 0.9;
        }

        if (eff.Ellipses.Count >= 1)
        {
            double r = 14.0 + (28.0 * easeOut);
            PositionEllipse(eff.Ellipses[0], eff.OriginDip.X, eff.OriginDip.Y, r, r, accent, white, 1.5, fade * GetFlashCap(WcagFlashOpacityCap));
        }
    }

    private static void UpdateOdmWire(ActiveEffect eff, double t, double fade, SolidColorBrush accent, SolidColorBrush white)
    {
        double extend = Math.Clamp(t * 4.0, 0.0, 1.0);
        double tx = eff.OriginDip.X + ((eff.TargetDip.X - eff.OriginDip.X) * extend);
        double ty = eff.OriginDip.Y + ((eff.TargetDip.Y - eff.OriginDip.Y) * extend);

        if (eff.Lines.Count >= 1)
        {
            Line wire1 = eff.Lines[0];
            wire1.X1 = eff.OriginDip.X;
            wire1.Y1 = eff.OriginDip.Y - 12.0;
            wire1.X2 = tx;
            wire1.Y2 = ty;
            wire1.Stroke = white;
            wire1.StrokeThickness = 2.0;
            wire1.Opacity = fade * 0.95;
        }

        if (eff.Lines.Count >= 2)
        {
            Line wire2 = eff.Lines[1];
            wire2.X1 = eff.OriginDip.X + 4.0;
            wire2.Y1 = eff.OriginDip.Y - 8.0;
            wire2.X2 = tx;
            wire2.Y2 = ty;
            wire2.Stroke = accent;
            wire2.StrokeThickness = 1.2;
            wire2.Opacity = fade * 0.7;
        }

        if (eff.Ellipses.Count >= 1)
        {
            double r = 6.0 + (14.0 * t);
            PositionEllipse(eff.Ellipses[0], tx, ty, r, r, null, accent, 2.0, fade);
        }
    }

    private void UpdateTeleportBurst(ActiveEffect eff, double easeOut, double fade, SolidColorBrush accent, SolidColorBrush white)
    {
        if (eff.Ellipses.Count >= 1)
        {
            double r = 14.0 + (54.0 * easeOut * eff.Intensity);
            PositionEllipse(eff.Ellipses[0], eff.OriginDip.X, eff.OriginDip.Y - 32.0, r, r, null, accent, (3.5 * fade) + 0.5, fade * 0.85);
        }

        if (eff.Ellipses.Count >= 2)
        {
            double r = 24.0 * (1.0 - (easeOut * 0.7));
            PositionEllipse(eff.Ellipses[1], eff.OriginDip.X, eff.OriginDip.Y - 32.0, r, r, white, null, 0.0, fade * GetFlashCap(WcagFlashOpacityCap));
        }

        for (int i = 0; i < Math.Min(3, eff.Lines.Count); i++)
        {
            Line streak = eff.Lines[i];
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

        if (eff.Rects.Count >= 1)
        {
            WpfRectangle inner = eff.Rects[0];
            inner.Width = eff.TargetRectDip.Width;
            inner.Height = eff.TargetRectDip.Height;
            ResetRectTransform(inner);
            Canvas.SetLeft(inner, eff.TargetRectDip.Left);
            Canvas.SetTop(inner, eff.TargetRectDip.Top);
            inner.Stroke = accent;
            inner.StrokeThickness = 3.0;
            inner.Fill = null;
            inner.RadiusX = 6.0;
            inner.RadiusY = 6.0;
            inner.Opacity = fade * 0.9;
        }

        if (eff.Rects.Count >= 2)
        {
            WpfRectangle outer = eff.Rects[1];
            double pad = 10.0 * easeOut;
            outer.Width = eff.TargetRectDip.Width + (pad * 2.0);
            outer.Height = eff.TargetRectDip.Height + (pad * 2.0);
            ResetRectTransform(outer);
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

    private void UpdateBeam(ActiveEffect eff, double t, double fade, SolidColorBrush accent, SolidColorBrush white)
    {
        double widthScale = t < 0.2 ? t / 0.2 : fade;
        if (eff.Lines.Count >= 1)
        {
            Line outer = eff.Lines[0];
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

        if (eff.Lines.Count >= 2)
        {
            Line core = eff.Lines[1];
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

        if (eff.Ellipses.Count >= 1)
        {
            double r = 12.0 + (22.0 * widthScale);
            PositionEllipse(eff.Ellipses[0], eff.OriginDip.X, eff.OriginDip.Y, r, r, accent, white, 2.0, fade * GetFlashCap(WcagFlashOpacityCap));
        }
    }

    private static void UpdateShockwave(ActiveEffect eff, double easeOut, double fade, SolidColorBrush accent, SolidColorBrush white)
    {
        if (eff.Ellipses.Count >= 1)
        {
            double rx = 16.0 + (58.0 * easeOut * eff.Intensity);
            double ry = 8.0 + (22.0 * easeOut * eff.Intensity);
            PositionEllipse(eff.Ellipses[0], eff.OriginDip.X, eff.OriginDip.Y, rx, ry, null, accent, (3.0 * fade) + 0.5, fade * 0.9);
        }

        if (eff.Ellipses.Count >= 2)
        {
            double rx = 10.0 + (34.0 * easeOut * eff.Intensity);
            double ry = 5.0 + (12.0 * easeOut * eff.Intensity);
            PositionEllipse(eff.Ellipses[1], eff.OriginDip.X, eff.OriginDip.Y, rx, ry, null, white, 1.5, fade * 0.65);
        }
    }

    private static void UpdateSpark(ActiveEffect eff, double easeOut, double fade, SolidColorBrush accent, SolidColorBrush white)
    {
        double spread = 8.0 + (26.0 * easeOut * eff.Intensity);
        if (eff.Ellipses.Count >= 1)
        {
            double r = Math.Max(2.0, 10.0 * fade);
            PositionEllipse(eff.Ellipses[0], eff.OriginDip.X, eff.OriginDip.Y, r, r, accent, null, 0.0, fade * 0.8);
        }

        if (eff.Lines.Count >= 1)
        {
            Line l1 = eff.Lines[0];
            l1.X1 = eff.OriginDip.X - spread;
            l1.Y1 = eff.OriginDip.Y - (spread * 0.4);
            l1.X2 = eff.OriginDip.X + spread;
            l1.Y2 = eff.OriginDip.Y + (spread * 0.4);
            l1.Stroke = white;
            l1.StrokeThickness = 2.0;
            l1.Opacity = fade;
        }

        if (eff.Lines.Count >= 2)
        {
            Line l2 = eff.Lines[1];
            l2.X1 = eff.OriginDip.X - (spread * 0.4);
            l2.Y1 = eff.OriginDip.Y + spread;
            l2.X2 = eff.OriginDip.X + (spread * 0.4);
            l2.Y2 = eff.OriginDip.Y - spread;
            l2.Stroke = accent;
            l2.StrokeThickness = 2.0;
            l2.Opacity = fade;
        }
    }

    // -------------------------------------------------------------------------
    // Zero-Allocation Visual & Pool Helpers
    // -------------------------------------------------------------------------

    private double GetFlashCap(double normalCap) =>
        _reduceFlashing ? Math.Min(normalCap, 0.25) : Math.Min(normalCap, WcagFlashOpacityCap);

    private static void DrawBeamRect(
        ActiveEffect eff,
        int rectIndex,
        double ox,
        double oy,
        double length,
        double thickness,
        double angleDeg,
        System.Windows.Media.Brush fill,
        double opacity)
    {
        if (rectIndex >= eff.Rects.Count)
        {
            return;
        }

        WpfRectangle rect = eff.Rects[rectIndex];
        double h = Math.Max(1.0, thickness);
        double w = Math.Max(1.0, length);

        rect.Width = w;
        rect.Height = h;
        rect.Fill = fill;
        rect.Stroke = null;
        rect.RadiusX = h * 0.45;
        rect.RadiusY = h * 0.45;
        rect.RenderTransformOrigin = new WpfPoint(0.0, 0.5);
        if (rect.RenderTransform is RotateTransform rt)
        {
            rt.Angle = angleDeg;
        }

        Canvas.SetLeft(rect, ox);
        Canvas.SetTop(rect, oy - (h * 0.5));
        rect.Opacity = Math.Clamp(opacity, 0.0, 1.0);
    }

    private static void ResetRectTransform(WpfRectangle rect)
    {
        rect.RenderTransformOrigin = new WpfPoint(0.5, 0.5);
        if (rect.RenderTransform is RotateTransform rt)
        {
            rt.Angle = 0.0;
        }
    }

    private static void PositionEllipse(
        Ellipse el,
        double cx,
        double cy,
        double rx,
        double ry,
        System.Windows.Media.Brush? fill,
        System.Windows.Media.Brush? stroke,
        double strokeThickness,
        double opacity)
    {
        double safeRx = Math.Max(0.5, rx);
        double safeRy = Math.Max(0.5, ry);
        el.Width = safeRx * 2.0;
        el.Height = safeRy * 2.0;
        Canvas.SetLeft(el, cx - safeRx);
        Canvas.SetTop(el, cy - safeRy);
        el.Fill = fill;
        el.Stroke = stroke;
        el.StrokeThickness = strokeThickness;
        el.Opacity = Math.Clamp(opacity, 0.0, 1.0);
    }

    private static void DrawLightningChain(
        List<Line> lines,
        int startIndex,
        double x0,
        double y0,
        double x3,
        double y3,
        int seed,
        SolidColorBrush primaryBrush,
        SolidColorBrush branchBrush,
        double opacity,
        double scale)
    {
        if (startIndex + 3 >= lines.Count)
        {
            return;
        }

        double j1 = (((HashInt(seed + 1) & 0xFF) / 255.0) - 0.5) * 44.0 * scale;
        double j2 = (((HashInt(seed + 2) & 0xFF) / 255.0) - 0.5) * 44.0 * scale;
        double bDx = (((HashInt(seed + 3) & 0xFF) / 255.0) - 0.5) * 62.0 * scale;
        double bDy = (22.0 + (((HashInt(seed + 4) & 0xFF) / 255.0) * 34.0)) * scale;

        double x1 = x0 + ((x3 - x0) * 0.34) + j1;
        double y1 = y0 + ((y3 - y0) * 0.34);
        double x2 = x0 + ((x3 - x0) * 0.68) + j2;
        double y2 = y0 + ((y3 - y0) * 0.68);

        SetBoltSegment(lines[startIndex], x0, y0, x1, y1, primaryBrush, 2.8, opacity);
        SetBoltSegment(lines[startIndex + 1], x1, y1, x2, y2, primaryBrush, 2.5, opacity);
        SetBoltSegment(lines[startIndex + 2], x2, y2, x3, y3, primaryBrush, 2.2, opacity);
        SetBoltSegment(lines[startIndex + 3], x1, y1, x1 + bDx, y1 + bDy, branchBrush, 1.6, opacity * 0.85);
    }

    private static void SetBoltSegment(Line line, double x1, double y1, double x2, double y2, SolidColorBrush stroke, double thickness, double opacity)
    {
        line.X1 = x1;
        line.Y1 = y1;
        line.X2 = x2;
        line.Y2 = y2;
        line.Stroke = stroke;
        line.StrokeThickness = thickness;
        line.StrokeStartLineCap = PenLineCap.Round;
        line.StrokeEndLineCap = PenLineCap.Round;
        line.Opacity = Math.Clamp(opacity, 0.0, 1.0);
    }

    private void DrawSpriteByProgress(
        WpfImage img,
        string assetKey,
        string? animName,
        double progress01,
        double cx,
        double cy,
        double widthDip,
        double heightDip,
        double angleDeg,
        double opacity)
    {
        BitmapSource? frame = _sprites?.GetFrameByProgress(assetKey, animName, progress01, out _, out _);
        ApplySpriteFrame(img, frame, cx, cy, widthDip, heightDip, angleDeg, opacity);
    }

    private void DrawSpriteByTime(
        WpfImage img,
        string assetKey,
        string? animName,
        double elapsedSec,
        double cx,
        double cy,
        double widthDip,
        double heightDip,
        double angleDeg,
        double opacity)
    {
        BitmapSource? frame = _sprites?.GetFrameByTime(assetKey, animName, elapsedSec, out _, out _);
        ApplySpriteFrame(img, frame, cx, cy, widthDip, heightDip, angleDeg, opacity);
    }

    private static void ApplySpriteFrame(
        WpfImage img,
        BitmapSource? frame,
        double cx,
        double cy,
        double widthDip,
        double heightDip,
        double angleDeg,
        double opacity)
    {
        if (frame is null || opacity <= 0.005)
        {
            img.Opacity = 0.0;
            return;
        }

        double w = Math.Max(1.0, widthDip);
        double h = Math.Max(1.0, heightDip);
        img.Source = frame;
        img.Width = w;
        img.Height = h;
        Canvas.SetLeft(img, cx - (w * 0.5));
        Canvas.SetTop(img, cy - (h * 0.5));
        if (img.RenderTransform is RotateTransform rt)
        {
            rt.Angle = angleDeg;
        }

        img.Opacity = Math.Clamp(opacity, 0.0, 1.0);
    }

    private static void HideRects(ActiveEffect eff)
    {
        for (int i = 0; i < eff.Rects.Count; i++) eff.Rects[i].Opacity = 0.0;
    }

    private static void HideLines(ActiveEffect eff)
    {
        for (int i = 0; i < eff.Lines.Count; i++) eff.Lines[i].Opacity = 0.0;
    }

    private static void HideEllipses(ActiveEffect eff)
    {
        for (int i = 0; i < eff.Ellipses.Count; i++) eff.Ellipses[i].Opacity = 0.0;
    }

    private static int HashInt(int x)
    {
        unchecked
        {
            x = ((x >> 16) ^ x) * 0x45d9f3b;
            x = ((x >> 16) ^ x) * 0x45d9f3b;
            return (x >> 16) ^ x;
        }
    }

    private void RentLines(ActiveEffect eff, int count)
    {
        for (int i = 0; i < count && _linePool.Count > 0; i++)
        {
            Line el = _linePool.Pop();
            el.Visibility = Visibility.Visible;
            el.Opacity = 1.0;
            eff.Lines.Add(el);
        }
    }

    private void RentEllipses(ActiveEffect eff, int count)
    {
        for (int i = 0; i < count && _ellipsePool.Count > 0; i++)
        {
            Ellipse el = _ellipsePool.Pop();
            el.Visibility = Visibility.Visible;
            el.Opacity = 1.0;
            eff.Ellipses.Add(el);
        }
    }

    private void RentRects(ActiveEffect eff, int count)
    {
        for (int i = 0; i < count && _rectPool.Count > 0; i++)
        {
            WpfRectangle el = _rectPool.Pop();
            el.Visibility = Visibility.Visible;
            el.Opacity = 1.0;
            eff.Rects.Add(el);
        }
    }

    private void RentSprites(ActiveEffect eff, int count)
    {
        for (int i = 0; i < count && _spritePool.Count > 0; i++)
        {
            WpfImage el = _spritePool.Pop();
            el.Visibility = Visibility.Visible;
            el.Opacity = 0.0;
            eff.Sprites.Add(el);
        }
    }

    private void RecycleEffect(ActiveEffect eff)
    {
        for (int i = 0; i < eff.Lines.Count; i++)
        {
            Line l = eff.Lines[i];
            l.Visibility = Visibility.Collapsed;
            l.Opacity = 1.0;
            l.Stroke = null;
            l.StrokeStartLineCap = PenLineCap.Flat;
            l.StrokeEndLineCap = PenLineCap.Flat;
            _linePool.Push(l);
        }
        eff.Lines.Clear();

        for (int i = 0; i < eff.Ellipses.Count; i++)
        {
            Ellipse e = eff.Ellipses[i];
            e.Visibility = Visibility.Collapsed;
            e.Opacity = 1.0;
            e.Fill = null;
            e.Stroke = null;
            _ellipsePool.Push(e);
        }
        eff.Ellipses.Clear();

        for (int i = 0; i < eff.Polygons.Count; i++)
        {
            Polygon p = eff.Polygons[i];
            p.Visibility = Visibility.Collapsed;
            p.Opacity = 1.0;
            p.Fill = null;
            p.Stroke = null;
            _polygonPool.Push(p);
        }
        eff.Polygons.Clear();

        for (int i = 0; i < eff.Rects.Count; i++)
        {
            WpfRectangle r = eff.Rects[i];
            r.Visibility = Visibility.Collapsed;
            r.Opacity = 1.0;
            r.Fill = null;
            r.Stroke = null;
            r.RadiusX = 0.0;
            r.RadiusY = 0.0;
            ResetRectTransform(r);
            _rectPool.Push(r);
        }
        eff.Rects.Clear();

        for (int i = 0; i < eff.Sprites.Count; i++)
        {
            WpfImage img = eff.Sprites[i];
            img.Visibility = Visibility.Collapsed;
            img.Opacity = 0.0;
            img.Source = null;
            if (img.RenderTransform is RotateTransform rt)
            {
                rt.Angle = 0.0;
            }
            _spritePool.Push(img);
        }
        eff.Sprites.Clear();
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

    private static LinearGradientBrush CreateHorizontalBeamBrush(WpfColor edge, WpfColor mid, WpfColor center)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new WpfPoint(0.0, 0.0),
            EndPoint = new WpfPoint(0.0, 1.0)
        };
        brush.GradientStops.Add(new GradientStop(edge, 0.0));
        brush.GradientStops.Add(new GradientStop(mid, 0.22));
        brush.GradientStops.Add(new GradientStop(center, 0.50));
        brush.GradientStops.Add(new GradientStop(mid, 0.78));
        brush.GradientStops.Add(new GradientStop(edge, 1.0));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush CreateVerticalPillarBrush(WpfColor edge, WpfColor mid, WpfColor center)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new WpfPoint(0.0, 0.0),
            EndPoint = new WpfPoint(1.0, 0.0)
        };
        brush.GradientStops.Add(new GradientStop(edge, 0.0));
        brush.GradientStops.Add(new GradientStop(mid, 0.25));
        brush.GradientStops.Add(new GradientStop(center, 0.50));
        brush.GradientStops.Add(new GradientStop(mid, 0.75));
        brush.GradientStops.Add(new GradientStop(edge, 1.0));
        brush.Freeze();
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
        _hasWeatherContent = false;
        _weatherImage.Source = null;
        _weatherBitmap = null;
        base.OnClosed(e);
    }
}
