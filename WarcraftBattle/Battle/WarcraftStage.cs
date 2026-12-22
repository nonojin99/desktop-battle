using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WarcraftBattle.Engine;

namespace WarcraftBattle.Battle
{
    internal sealed class TimedFx
    {
        public UIElement Element = null!;
        public double Age;
        public double Life;
        public Action<TimedFx, double>? OnTick;
    }

    internal sealed class EnergyBeam
    {
        public readonly Grid Container;
        public readonly Rectangle Outer;
        public readonly Rectangle Mid;
        public readonly Rectangle Core;
        public readonly RotateTransform Rotate = new();
        public readonly TranslateTransform Translate = new();

        public EnergyBeam(Color outerColor, Color midColor, Color coreColor, int z)
        {
            Outer = new Rectangle
            {
                RadiusX = 24,
                RadiusY = 24,
                Fill = new SolidColorBrush(Color.FromArgb(140, outerColor.R, outerColor.G, outerColor.B)),
                IsHitTestVisible = false,
            };
            Mid = new Rectangle
            {
                RadiusX = 16,
                RadiusY = 16,
                Fill = new SolidColorBrush(Color.FromArgb(225, midColor.R, midColor.G, midColor.B)),
                IsHitTestVisible = false,
            };
            Core = new Rectangle
            {
                RadiusX = 10,
                RadiusY = 10,
                Fill = new SolidColorBrush(coreColor),
                IsHitTestVisible = false,
            };
            Outer.VerticalAlignment = VerticalAlignment.Center;
            Mid.VerticalAlignment = VerticalAlignment.Center;
            Core.VerticalAlignment = VerticalAlignment.Center;

            var group = new TransformGroup();
            group.Children.Add(Rotate);
            group.Children.Add(Translate);

            Container = new Grid
            {
                RenderTransformOrigin = new Point(0, 0.5),
                RenderTransform = group,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
            };
            Container.Children.Add(Outer);
            Container.Children.Add(Mid);
            Container.Children.Add(Core);
            Panel.SetZIndex(Container, z);
        }

        public void Set(double x1, double y1, double x2, double y2, double thickness, double opacity = 1.0)
        {
            double dx = x2 - x1;
            double dy = y2 - y1;
            double len = Math.Max(1.0, Math.Sqrt(dx * dx + dy * dy));
            double angle = Math.Atan2(dy, dx) * (180.0 / Math.PI);

            Container.Width = len;
            Container.Height = Math.Max(4.0, thickness * 1.45);
            Outer.Height = thickness * 1.40;
            Mid.Height = thickness * 0.88;
            Core.Height = thickness * 0.42;

            Translate.X = x1;
            Translate.Y = y1 - Container.Height * 0.5;
            Rotate.Angle = angle;
            Container.Opacity = Math.Clamp(opacity, 0.0, 1.0);
            Container.Visibility = opacity > 0.02 ? Visibility.Visible : Visibility.Collapsed;
        }

        public void Hide() => Container.Visibility = Visibility.Collapsed;
    }

    internal sealed class AuraVisual
    {
        public readonly Ellipse Outer;
        public readonly Ellipse Inner;

        public AuraVisual(Color outer, Color inner, int z)
        {
            Outer = new Ellipse
            {
                Fill = new RadialGradientBrush(
                    Color.FromArgb(145, outer.R, outer.G, outer.B),
                    Color.FromArgb(0, outer.R, outer.G, outer.B)),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
            };
            Inner = new Ellipse
            {
                Stroke = new SolidColorBrush(Color.FromArgb(200, inner.R, inner.G, inner.B)),
                StrokeThickness = 2.5,
                Fill = Brushes.Transparent,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
            };
            Panel.SetZIndex(Outer, z);
            Panel.SetZIndex(Inner, z + 1);
        }

        public void Sync(double cx, double cy, double radius, double intensity, double pulse)
        {
            if (intensity <= 0.01)
            {
                Outer.Visibility = Visibility.Collapsed;
                Inner.Visibility = Visibility.Collapsed;
                return;
            }
            double r = radius * (0.92 + 0.14 * Math.Sin(pulse));
            Outer.Width = r * 2.2;
            Outer.Height = r * 2.2;
            Canvas.SetLeft(Outer, cx - r * 1.1);
            Canvas.SetTop(Outer, cy - r * 1.1);
            Outer.Opacity = Math.Clamp(intensity, 0, 1);
            Outer.Visibility = Visibility.Visible;

            double ri = r * 0.72;
            Inner.Width = ri * 2.0;
            Inner.Height = ri * 2.0;
            Canvas.SetLeft(Inner, cx - ri);
            Canvas.SetTop(Inner, cy - ri);
            Inner.Opacity = Math.Clamp(intensity * 0.85, 0, 1);
            Inner.Visibility = Visibility.Visible;
        }

        public void Hide()
        {
            Outer.Visibility = Visibility.Collapsed;
            Inner.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>
    /// 워크래프트 전투 무대: Zero-shader WPF 벡터/스프라이트 연출(화염 브레스, 대격변 용암 균열,
    /// 지옥 참격/안광 빔, 어둠의 화살 비, 잔상, 충격파 링, 상단 배너 콜아웃).
    /// </summary>
    internal sealed class WarcraftStage
    {
        public const int ZBg = 0;
        public const int ZCrack = 5;
        public const int ZAura = 10;
        public const int ZActor = 20;
        public const int ZBeam = 30;
        public const int ZFx = 40;
        public const int ZBanner = 60;

        private readonly Canvas _canvas;
        private readonly List<TimedFx> _effects = new();
        private readonly List<Actor> _actors = new();
        private readonly Random _rng = new(1337);
        private readonly Border _bannerBorder;
        private readonly TextBlock _bannerText;
        private double _hitstop;
        private double _bannerTimer;
        private double _flashTimer;
        private readonly Rectangle _flashRect;

        public SpriteLibrary Sprites { get; }
        public AudioEngine? Audio { get; }
        public double Width { get; }
        public double Height { get; }
        public double GroundY => Height - 18.0;

        public WarcraftStage(Canvas canvas, SpriteLibrary sprites, double width, double height, AudioEngine? audio)
        {
            _canvas = canvas;
            Sprites = sprites;
            Width = Math.Max(320, width);
            Height = Math.Max(240, height);
            Audio = audio;

            _flashRect = new Rectangle
            {
                Width = Width,
                Height = Height,
                Fill = Brushes.White,
                Opacity = 0,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
            };
            Panel.SetZIndex(_flashRect, ZBanner - 5);

            _bannerText = new TextBlock
            {
                FontFamily = new FontFamily("Malgun Gothic, Segoe UI"),
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(255, 232, 160)),
                TextAlignment = TextAlignment.Center,
            };
            _bannerBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(205, 16, 14, 24)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(220, 255, 152, 48)),
                BorderThickness = new Thickness(1.6),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(20, 8, 20, 8),
                Child = _bannerText,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
            };
            Panel.SetZIndex(_bannerBorder, ZBanner);
        }

        public void Clear()
        {
            _canvas.Children.Clear();
            _effects.Clear();
            _actors.Clear();
            _hitstop = 0;
            _bannerTimer = 0;
            _flashTimer = 0;
            _bannerBorder.Visibility = Visibility.Collapsed;
            _flashRect.Visibility = Visibility.Collapsed;
            _canvas.Children.Add(_flashRect);
            _canvas.Children.Add(_bannerBorder);
        }

        public Actor AddActor(SpriteSheet sheet, double scale, double anchorX = 0.5, double anchorY = 132.0 / 144.0, int z = ZActor)
        {
            var actor = new Actor(sheet, scale, anchorX, anchorY, z);
            _actors.Add(actor);
            _canvas.Children.Add(actor.View);
            return actor;
        }

        public EnergyBeam CreateBeam(Color outer, Color mid, Color core, int z = ZBeam)
        {
            var beam = new EnergyBeam(outer, mid, core, z);
            _canvas.Children.Add(beam.Container);
            return beam;
        }

        public AuraVisual CreateAura(Color outer, Color inner, int z = ZAura)
        {
            var aura = new AuraVisual(outer, inner, z);
            _canvas.Children.Add(aura.Outer);
            _canvas.Children.Add(aura.Inner);
            return aura;
        }

        public void ShowBanner(string text, Color borderColor, Color textColor, double durationSec = 2.8)
        {
            _bannerText.Text = text;
            _bannerText.Foreground = new SolidColorBrush(textColor);
            _bannerBorder.BorderBrush = new SolidColorBrush(borderColor);
            _bannerBorder.Measure(new Size(Width, 120));
            double bw = Math.Max(220, _bannerBorder.DesiredSize.Width);
            Canvas.SetLeft(_bannerBorder, (Width - bw) * 0.5);
            Canvas.SetTop(_bannerBorder, 28);
            _bannerBorder.Opacity = 1.0;
            _bannerBorder.Visibility = Visibility.Visible;
            _bannerTimer = durationSec;
        }

        public void Hitstop(double seconds = BattleConfig.HitstopSeconds)
        {
            if (seconds > _hitstop) _hitstop = seconds;
        }

        public bool ConsumeHitstop(double dt)
        {
            if (_hitstop <= 0) return false;
            _hitstop -= dt;
            return true;
        }

        public void ScreenFlash(Color color, double maxAlpha = 0.28, double durationSec = 0.22)
        {
            // Keep screen flash eye-safe (<= 0.35 alpha).
            double clamped = Math.Clamp(maxAlpha, 0.0, 0.35);
            _flashRect.Width = Width;
            _flashRect.Height = Height;
            _flashRect.Fill = new SolidColorBrush(color);
            _flashRect.Opacity = clamped;
            _flashRect.Visibility = Visibility.Visible;
            _flashTimer = durationSec;
        }

        public void PlaySfx(SfxKind kind, double volumeScale = 1.0) => Audio?.PlaySfx(kind, volumeScale);

        public void SpawnSpriteBurst(SpriteSheet sheet, string animName, double x, double y, double scale = 1.2, double rotation = 0, int z = ZFx)
        {
            var anim = sheet[animName];
            double w = sheet.FrameWidth * scale;
            double h = sheet.FrameHeight * scale;
            var img = new Image
            {
                Width = w,
                Height = h,
                Source = anim.Frames[0],
                Stretch = Stretch.Fill,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform(rotation),
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(img, x - w * 0.5);
            Canvas.SetTop(img, y - h * 0.5);
            Panel.SetZIndex(img, z);
            _canvas.Children.Add(img);

            double life = anim.Frames.Length / Math.Max(1.0, anim.Fps);
            _effects.Add(new TimedFx
            {
                Element = img,
                Life = life,
                OnTick = (fx, u) =>
                {
                    int idx = Math.Min(anim.Frames.Length - 1, (int)(u * anim.Frames.Length));
                    img.Source = anim.Frames[idx];
                    img.Opacity = u < 0.72 ? 1.0 : Math.Max(0.0, (1.0 - u) / 0.28);
                }
            });
        }

        public void SpawnShockwave(double x, double y, Color color, double startR, double endR, double thickness = 6.0, double life = 0.45)
        {
            var ring = new Ellipse
            {
                Width = startR * 2,
                Height = startR * 2,
                Stroke = new SolidColorBrush(color),
                StrokeThickness = thickness,
                Fill = Brushes.Transparent,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(ring, x - startR);
            Canvas.SetTop(ring, y - startR);
            Panel.SetZIndex(ring, ZFx);
            _canvas.Children.Add(ring);

            _effects.Add(new TimedFx
            {
                Element = ring,
                Life = life,
                OnTick = (_, u) =>
                {
                    double ease = 1.0 - Math.Pow(1.0 - u, 2.5);
                    double r = startR + (endR - startR) * ease;
                    ring.Width = r * 2;
                    ring.Height = r * 2;
                    ring.StrokeThickness = Math.Max(1.0, thickness * (1.0 - u * 0.75));
                    Canvas.SetLeft(ring, x - r);
                    Canvas.SetTop(ring, y - r);
                    ring.Opacity = Math.Max(0.0, 1.0 - u);
                }
            });
        }

        public void SpawnAfterimage(Actor actor, Color tint, double life = 0.28)
        {
            if (actor.CurrentFrame == null) return;
            var group = new TransformGroup();
            group.Children.Add(new ScaleTransform(actor.FlipX ? -1 : 1, 1));
            group.Children.Add(new RotateTransform(actor.Rotation));

            var img = new Image
            {
                Width = actor.Width,
                Height = actor.Height,
                Source = actor.CurrentFrame,
                Stretch = Stretch.Fill,
                Opacity = 0.48,
                RenderTransformOrigin = new Point(actor.AnchorX, actor.AnchorY),
                RenderTransform = group,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(img, actor.X - actor.AnchorX * actor.Width);
            Canvas.SetTop(img, actor.Y - actor.AnchorY * actor.Height);
            Panel.SetZIndex(img, ZActor - 2);
            _canvas.Children.Add(img);

            _effects.Add(new TimedFx
            {
                Element = img,
                Life = life,
                OnTick = (_, u) => img.Opacity = Math.Max(0.0, 0.48 * (1.0 - u)),
            });
        }

        public void SpawnFireball(double startX, double startY, double targetX, double targetY, double life = 0.48, double size = 28)
        {
            var ball = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = new RadialGradientBrush(
                    Color.FromRgb(255, 244, 175),
                    Color.FromRgb(235, 62, 16)),
                Stroke = new SolidColorBrush(Color.FromArgb(200, 255, 198, 72)),
                StrokeThickness = 2,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(ball, startX - size * 0.5);
            Canvas.SetTop(ball, startY - size * 0.5);
            Panel.SetZIndex(ball, ZFx);
            _canvas.Children.Add(ball);

            _effects.Add(new TimedFx
            {
                Element = ball,
                Life = life,
                OnTick = (_, u) =>
                {
                    double x = startX + (targetX - startX) * u;
                    double y = startY + (targetY - startY) * u;
                    Canvas.SetLeft(ball, x - size * 0.5);
                    Canvas.SetTop(ball, y - size * 0.5);
                    if (u >= 0.96)
                        SpawnSpriteBurst(Sprites.FireBurst, "boom", targetX, targetY, 0.95);
                }
            });
        }

        public void SpawnDarkArrow(double startX, double startY, double targetX, double targetY, double life = 0.34)
        {
            double dx = targetX - startX;
            double dy = targetY - startY;
            double len = Math.Max(1.0, Math.Sqrt(dx * dx + dy * dy));
            double ux = dx / len;
            double uy = dy / len;

            var line = new Line
            {
                X1 = startX,
                Y1 = startY,
                X2 = startX + ux * 58,
                Y2 = startY + uy * 58,
                Stroke = new SolidColorBrush(Color.FromRgb(192, 128, 255)),
                StrokeThickness = 3.5,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Triangle,
                IsHitTestVisible = false,
            };
            Panel.SetZIndex(line, ZFx);
            _canvas.Children.Add(line);

            _effects.Add(new TimedFx
            {
                Element = line,
                Life = life,
                OnTick = (_, u) =>
                {
                    double px = startX + dx * u;
                    double py = startY + dy * u;
                    line.X1 = px - ux * 38;
                    line.Y1 = py - uy * 38;
                    line.X2 = px + ux * 24;
                    line.Y2 = py + uy * 24;
                    line.Opacity = u < 0.85 ? 1.0 : Math.Max(0.0, (1.0 - u) / 0.15);
                    if (u >= 0.95)
                        SpawnSpriteBurst(Sprites.DarkVolley, "impact", targetX, targetY, 0.65);
                }
            });
        }

        public void SpawnLavaCrack(double x1, double y1, double x2, double y2, double life = 3.2)
        {
            var outer = new Polyline
            {
                Stroke = new SolidColorBrush(Color.FromRgb(255, 86, 16)),
                StrokeThickness = 9,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false,
            };
            var inner = new Polyline
            {
                Stroke = new SolidColorBrush(Color.FromRgb(255, 224, 96)),
                StrokeThickness = 3.5,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false,
            };

            const int segs = 10;
            for (int i = 0; i <= segs; i++)
            {
                double u = (double)i / segs;
                double jx = (i == 0 || i == segs) ? 0 : (_rng.NextDouble() - 0.5) * 26;
                double jy = (i == 0 || i == segs) ? 0 : (_rng.NextDouble() - 0.5) * 22;
                var pt = new Point(x1 + (x2 - x1) * u + jx, y1 + (y2 - y1) * u + jy);
                outer.Points.Add(pt);
                inner.Points.Add(pt);
            }

            Panel.SetZIndex(outer, ZCrack);
            Panel.SetZIndex(inner, ZCrack + 1);
            _canvas.Children.Add(outer);
            _canvas.Children.Add(inner);

            _effects.Add(new TimedFx
            {
                Element = outer,
                Life = life,
                OnTick = (_, u) => outer.Opacity = u < 0.7 ? 0.92 : Math.Max(0.0, (1.0 - u) / 0.3) * 0.92,
            });
            _effects.Add(new TimedFx
            {
                Element = inner,
                Life = life,
                OnTick = (_, u) => inner.Opacity = u < 0.7 ? 0.95 : Math.Max(0.0, (1.0 - u) / 0.3) * 0.95,
            });
        }

        public void SpawnSlashArcLine(double cx, double cy, Color color, double radius = 64, double life = 0.25)
        {
            double a0 = _rng.NextDouble() * Math.PI;
            var line = new Line
            {
                X1 = cx - Math.Cos(a0) * radius,
                Y1 = cy - Math.Sin(a0) * radius,
                X2 = cx + Math.Cos(a0) * radius,
                Y2 = cy + Math.Sin(a0) * radius,
                Stroke = new SolidColorBrush(color),
                StrokeThickness = 5.5,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false,
            };
            Panel.SetZIndex(line, ZFx + 1);
            _canvas.Children.Add(line);

            _effects.Add(new TimedFx
            {
                Element = line,
                Life = life,
                OnTick = (_, u) =>
                {
                    line.StrokeThickness = Math.Max(1.0, 5.5 * (1.0 - u));
                    line.Opacity = Math.Max(0.0, 1.0 - u);
                }
            });
        }

        public void UpdateEffects(double dt)
        {
            foreach (var actor in _actors)
            {
                actor.Update(dt);
                actor.Sync();
            }

            for (int i = _effects.Count - 1; i >= 0; i--)
            {
                var fx = _effects[i];
                fx.Age += dt;
                double u = Math.Clamp(fx.Age / Math.Max(0.01, fx.Life), 0.0, 1.0);
                fx.OnTick?.Invoke(fx, u);
                if (fx.Age >= fx.Life)
                {
                    _canvas.Children.Remove(fx.Element);
                    _effects.RemoveAt(i);
                }
            }

            if (_bannerTimer > 0)
            {
                _bannerTimer -= dt;
                if (_bannerTimer <= 0.45)
                    _bannerBorder.Opacity = Math.Max(0.0, _bannerTimer / 0.45);
                if (_bannerTimer <= 0)
                    _bannerBorder.Visibility = Visibility.Collapsed;
            }

            if (_flashTimer > 0)
            {
                _flashTimer -= dt;
                _flashRect.Opacity = Math.Max(0.0, _flashRect.Opacity - dt * 1.45);
                if (_flashTimer <= 0 || _flashRect.Opacity <= 0.01)
                    _flashRect.Visibility = Visibility.Collapsed;
            }
        }
    }
}
