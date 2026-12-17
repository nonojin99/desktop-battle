using System.Collections.Generic;

namespace TitanDesktopBattle.Engine
{
    /// <summary>
    /// 스프라이트시트 한 장의 배치. 한 행 = 애니메이션 하나, 왼쪽부터 프레임 순서.
    /// Assets/{name}.json (또는 exe 내장 리소스)가 있으면 그 내용을, 없으면 SpriteDefs 기본값을 씁니다.
    /// </summary>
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

        public AnimDef() { }

        public AnimDef(string name, int row, int frames, double fps, bool loop)
        {
            Name = name; Row = row; Frames = frames; Fps = fps; Loop = loop;
        }
    }

    /// <summary>코드가 기대하는 시트와 애니메이션 이름.</summary>
    public static class SpriteDefs
    {
        public static SheetDef Titan => new()
        {
            Name = "titan", FrameWidth = 256, FrameHeight = 256,
            Anims =
            {
                new AnimDef("walk", 0, 4, 5.5, true),
                new AnimDef("roar", 1, 4, 7.0, false),
                new AnimDef("hit", 2, 4, 11.0, false),
                new AnimDef("collapse", 3, 4, 5.0, false),
                new AnimDef("dissolve", 4, 6, 5.0, false),
            }
        };

        private static SheetDef MakeScout(string name) => new()
        {
            Name = name, FrameWidth = 128, FrameHeight = 128,
            Anims =
            {
                new AnimDef("idle", 0, 4, 5.0, true),
                new AnimDef("launch", 1, 4, 12.0, false),
                new AnimDef("zip", 2, 4, 10.0, true),
                new AnimDef("slash", 3, 4, 14.0, true),
                new AnimDef("fall", 4, 4, 8.0, true),
                new AnimDef("salute", 5, 4, 5.0, true),
            }
        };

        public static SheetDef ScoutEren => MakeScout("scout_eren");
        public static SheetDef ScoutMikasa => MakeScout("scout_mikasa");
        public static SheetDef ScoutLevi => MakeScout("scout_levi");

        public static SheetDef Steam => new()
        {
            Name = "steam", FrameWidth = 128, FrameHeight = 128,
            Anims =
            {
                new AnimDef("puff", 0, 6, 9.0, false),
                new AnimDef("plume", 1, 6, 7.0, false),
            }
        };

        public static SheetDef Slash => new()
        {
            Name = "slash", FrameWidth = 128, FrameHeight = 128,
            Anims = { new AnimDef("slash", 0, 5, 18.0, false) }
        };

        public static SheetDef Spark => new()
        {
            Name = "spark", FrameWidth = 64, FrameHeight = 64,
            Anims = { new AnimDef("spark", 0, 5, 18.0, false) }
        };

        public static SheetDef ThunderSpear => new()
        {
            Name = "thunder_spear", FrameWidth = 128, FrameHeight = 48,
            Anims =
            {
                new AnimDef("fly", 0, 4, 18.0, true),
                new AnimDef("embedded", 1, 4, 12.0, true),
            }
        };

        public static SheetDef Explosion => new()
        {
            Name = "explosion", FrameWidth = 160, FrameHeight = 160,
            Anims = { new AnimDef("boom", 0, 6, 14.0, false) }
        };

        public static SheetDef[] All => new[] { Titan, ScoutEren, ScoutMikasa, ScoutLevi, Steam, Slash, Spark, ThunderSpear, Explosion };
    }
}
