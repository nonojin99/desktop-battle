using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TitanDesktopBattle.Engine
{
    /// <summary>
    /// 캔버스 위 Image 하나 + 프레임 재생기. X,Y는 기준점(Anchor)의 화면 좌표입니다.
    /// </summary>
    public sealed class Actor
    {
        private readonly SpriteSheet _sheet;
        private readonly ScaleTransform _flip = new();
        private readonly RotateTransform _rotate = new();
        private SpriteAnimation? _anim;
        private double _time;
        private int _shownFrame = -1;

        public Image View { get; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Scale { get; }
        public double AnchorX { get; }
        public double AnchorY { get; }
        public double Rotation { get; set; }
        public bool FlipX { get; set; }
        public double Opacity { get; set; } = 1;

        public double Width => _sheet.FrameWidth * Scale;
        public double Height => _sheet.FrameHeight * Scale;
        public string? Playing => _anim?.Name;
        public bool Finished { get; private set; }
        public double AnimTime => _time;
        public BitmapSource? CurrentFrame => View.Source as BitmapSource;

        public Actor(SpriteSheet sheet, double scale = 1, double anchorX = 0.5, double anchorY = 0.5, int z = 0)
        {
            _sheet = sheet;
            Scale = scale;
            AnchorX = anchorX;
            AnchorY = anchorY;

            var group = new TransformGroup();
            group.Children.Add(_flip);
            group.Children.Add(_rotate);

            // PNG DPI와 무관하게 DIP 기준 크기를 고정
            View = new Image
            {
                Width = Width,
                Height = Height,
                Stretch = Stretch.Fill,
                RenderTransformOrigin = new Point(anchorX, anchorY),
                RenderTransform = group,
                IsHitTestVisible = false,
            };
            RenderOptions.SetBitmapScalingMode(View, BitmapScalingMode.HighQuality);
            Panel.SetZIndex(View, z);
        }

        public void Play(string name, bool restart = false)
        {
            if (!restart && _anim?.Name == name) return;
            _anim = _sheet[name];
            _time = 0;
            _shownFrame = -1;
            Finished = false;
        }

        public void Update(double dt)
        {
            if (_anim == null) return;
            _time += dt;
            int count = _anim.Frames.Length;
            int index = (int)(_time * _anim.Fps);
            if (_anim.Loop) index %= count;
            else if (index >= count) { index = count - 1; Finished = true; }

            if (index != _shownFrame)
            {
                View.Source = _anim.Frames[index];
                _shownFrame = index;
            }
        }

        public void SetPivot(double pivotX, double pivotY)
        {
            var pt = new Point(pivotX, pivotY);
            if (View.RenderTransformOrigin != pt) View.RenderTransformOrigin = pt;
        }

        /// <summary>위치·회전·투명도를 화면에 반영. 매 프레임 Update 뒤에 부릅니다.</summary>
        public void Sync()
        {
            Canvas.SetLeft(View, X - AnchorX * Width);
            Canvas.SetTop(View, Y - AnchorY * Height);
            double sx = FlipX ? -1 : 1;
            if (_flip.ScaleX != sx) _flip.ScaleX = sx;
            if (_rotate.Angle != Rotation) _rotate.Angle = Rotation;
            double op = Math.Clamp(Opacity, 0, 1);
            if (View.Opacity != op) View.Opacity = op;
        }
    }
}
