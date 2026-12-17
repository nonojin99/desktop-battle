using System.Collections.Generic;

namespace CloudWhaleBattle.Engine
{
    /// <summary>
    /// 스프라이트시트 한 장의 배치. 한 행 = 애니메이션 하나, 왼쪽부터 프레임 순서.
    /// Assets/{name}.json 이 있으면 그 내용을 쓰고, 없으면 SpriteDefs의 기본값을 씁니다.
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

    /// <summary>코드가 기대하는 시트와 애니메이션 이름. 실제 그림도 이 이름을 맞춰 주세요.</summary>
    public static class SpriteDefs
    {
        public static SheetDef Whale => new()
        {
            Name = "whale", FrameWidth = 480, FrameHeight = 240,
            Anims =
            {
                new AnimDef("swim", 0, 8, 8, true),
                new AnimDef("hit", 1, 4, 12, false),
                new AnimDef("dissolve", 2, 8, 6, false),
            }
        };

        public static SheetDef Knight => new()
        {
            Name = "knight", FrameWidth = 64, FrameHeight = 64,
            Anims =
            {
                new AnimDef("idle", 0, 4, 5, true),
                new AnimDef("launch", 1, 4, 10, false),
                new AnimDef("swing", 2, 4, 8, true),
                new AnimDef("climb", 3, 4, 8, true),
                new AnimDef("pry", 4, 6, 10, true),
                new AnimDef("fall", 5, 4, 10, true),
                new AnimDef("cheer", 6, 4, 6, true),
            }
        };

        public static SheetDef Scale => new()
        {
            Name = "scale", FrameWidth = 48, FrameHeight = 48,
            Anims =
            {
                new AnimDef("glow", 0, 6, 8, true),
                new AnimDef("loose", 1, 4, 14, true),
            }
        };

        public static SheetDef Puff => new()
        {
            Name = "puff", FrameWidth = 96, FrameHeight = 96,
            Anims = { new AnimDef("puff", 0, 6, 5, false) }
        };

        public static SheetDef Spark => new()
        {
            Name = "spark", FrameWidth = 32, FrameHeight = 32,
            Anims = { new AnimDef("spark", 0, 5, 16, false) }
        };

        public static SheetDef[] All => new[] { Whale, Knight, Scale, Puff, Spark };
    }
}
