using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DragonBallBattle.Engine
{
    public sealed class SheetDef
    {
        public string Name { get; set; } = "";
        public int FrameWidth { get; set; }
        public int FrameHeight { get; set; }
        public List<AnimDef> Anims { get; set; } = new();
    }

    public sealed class AnimDef
    {
        public string Name { get; set; } = "";
        public int Row { get; set; }
        public int Frames { get; set; }
        public double Fps { get; set; } = 10;
        public bool Loop { get; set; } = true;
    }

    public sealed class SpriteAnimation
    {
        public string Name { get; }
        public BitmapSource[] Frames { get; }
        public double Fps { get; }
        public bool Loop { get; }

        public SpriteAnimation(string name, BitmapSource[] frames, double fps, bool loop)
        {
            Name = name; Frames = frames; Fps = fps; Loop = loop;
        }
    }

    public sealed class SpriteSheet
    {
        private readonly Dictionary<string, SpriteAnimation> _anims = new();
        public SheetDef Def { get; }
        public int FrameWidth => Def.FrameWidth;
        public int FrameHeight => Def.FrameHeight;

        private SpriteSheet(SheetDef def) { Def = def; }

        public SpriteAnimation this[string name] =>
            _anims.TryGetValue(name, out var a) ? a : throw new KeyNotFoundException($"'{Def.Name}' 시트에 '{name}' 애니메이션이 없습니다.");

        public static SpriteSheet FromBitmap(BitmapSource source, SheetDef def)
        {
            var sheet = new SpriteSheet(def);
            foreach (var anim in def.Anims)
            {
                var frames = new BitmapSource[anim.Frames];
                for (int i = 0; i < anim.Frames; i++)
                {
                    var rect = new Int32Rect(i * def.FrameWidth, anim.Row * def.FrameHeight, def.FrameWidth, def.FrameHeight);
                    var frame = new CroppedBitmap(source, rect);
                    frame.Freeze();
                    frames[i] = frame;
                }
                sheet._anims[anim.Name] = new SpriteAnimation(anim.Name, frames, anim.Fps, anim.Loop);
            }
            return sheet;
        }
    }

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
        public bool Visible { get => View.Visibility == Visibility.Visible; set => View.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

        public double Width => _sheet.FrameWidth * Scale;
        public double Height => _sheet.FrameHeight * Scale;
        public string? Playing => _anim?.Name;
        public bool Finished { get; private set; }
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
            Update(0);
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

    /// <summary>외부 Assets 폴더 우선 → exe 내장 EmbeddedResource 폴백 로더.</summary>
    public sealed class SpriteLibrary
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

        public SpriteSheet GokuBase { get; private init; } = null!;
        public SpriteSheet GokuSsj { get; private init; } = null!;
        public SpriteSheet Krillin { get; private init; } = null!;
        public SpriteSheet Frieza { get; private init; } = null!;
        public SpriteSheet GohanSsj2 { get; private init; } = null!;
        public SpriteSheet Cell { get; private init; } = null!;
        public SpriteSheet GotenksSsj3 { get; private init; } = null!;
        public SpriteSheet Buu { get; private init; } = null!;
        public SpriteSheet Ghost { get; private init; } = null!;
        public SpriteSheet Explosion { get; private init; } = null!;
        public SpriteSheet ClashSpark { get; private init; } = null!;

        public static SpriteLibrary Load(string assetsDir) => new()
        {
            GokuBase = LoadSheet("goku_base", assetsDir),
            GokuSsj = LoadSheet("goku_ssj", assetsDir),
            Krillin = LoadSheet("krillin", assetsDir),
            Frieza = LoadSheet("frieza", assetsDir),
            GohanSsj2 = LoadSheet("gohan_ssj2", assetsDir),
            Cell = LoadSheet("cell", assetsDir),
            GotenksSsj3 = LoadSheet("gotenks_ssj3", assetsDir),
            Buu = LoadSheet("buu", assetsDir),
            Ghost = LoadSheet("ghost", assetsDir),
            Explosion = LoadSheet("explosion", assetsDir),
            ClashSpark = LoadSheet("clash_spark", assetsDir),
        };

        private static SpriteSheet LoadSheet(string name, string dir)
        {
            string jsonPath = Path.Combine(dir, name + ".json");
            string pngPath = Path.Combine(dir, name + ".png");

            SheetDef def;
            if (File.Exists(jsonPath))
            {
                def = JsonSerializer.Deserialize<SheetDef>(File.ReadAllText(jsonPath), JsonOptions)!;
            }
            else
            {
                using var js = OpenEmbedded($"{name}.json");
                using var sr = new StreamReader(js);
                def = JsonSerializer.Deserialize<SheetDef>(sr.ReadToEnd(), JsonOptions)!;
            }

            BitmapSource src;
            if (File.Exists(pngPath))
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.UriSource = new Uri(pngPath, UriKind.Absolute);
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                img.EndInit();
                img.Freeze();
                src = img;
            }
            else
            {
                using var ps = OpenEmbedded($"{name}.png");
                var img = new BitmapImage();
                img.BeginInit();
                img.StreamSource = ps;
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                img.EndInit();
                img.Freeze();
                src = img;
            }

            return SpriteSheet.FromBitmap(src, def);
        }

        private static Stream OpenEmbedded(string fileName)
        {
            var asm = Assembly.GetExecutingAssembly();
            return asm.GetManifestResourceStream($"DragonBallBattle.Assets.{fileName}")
                ?? throw new FileNotFoundException($"내장 리소스 누락: DragonBallBattle.Assets.{fileName}");
        }
    }
}
