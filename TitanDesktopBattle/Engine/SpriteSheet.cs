using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media.Imaging;

namespace TitanDesktopBattle.Engine
{
    /// <summary>잘라 둔 프레임 묶음. 앱 시작 시 한 번만 CroppedBitmap을 생성해 Freeze 캐싱합니다 (GC 부담 제거).</summary>
    public sealed class SpriteAnimation
    {
        public string Name { get; }
        public BitmapSource[] Frames { get; }
        public double Fps { get; }
        public bool Loop { get; }
        public double Duration => Frames.Length / Fps;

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
            _anims.TryGetValue(name, out var a)
                ? a
                : throw new KeyNotFoundException($"'{Def.Name}' 시트에 '{name}' 애니메이션이 없어요. JSON의 anims 이름을 확인해 주세요.");

        public static SpriteSheet FromBitmap(BitmapSource source, SheetDef def)
        {
            var sheet = new SpriteSheet(def);
            foreach (var anim in def.Anims)
            {
                var frames = new BitmapSource[anim.Frames];
                for (int i = 0; i < anim.Frames; i++)
                {
                    var rect = new Int32Rect(i * def.FrameWidth, anim.Row * def.FrameHeight, def.FrameWidth, def.FrameHeight);
                    if (rect.X + rect.Width > source.PixelWidth || rect.Y + rect.Height > source.PixelHeight)
                        throw new InvalidOperationException(
                            $"'{def.Name}' 시트가 작아요: '{anim.Name}' {i}번 프레임이 {source.PixelWidth}x{source.PixelHeight} 밖으로 나갑니다.");

                    var frame = new CroppedBitmap(source, rect);
                    frame.Freeze(); // 변경 추적을 끄고 캐싱하여 매 프레임 할당 없이 빠르게 표시
                    frames[i] = frame;
                }
                sheet._anims[anim.Name] = new SpriteAnimation(anim.Name, frames, anim.Fps, anim.Loop);
            }
            return sheet;
        }
    }
}
