using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace TitanDesktopBattle.Engine
{
    /// <summary>
    /// 스프라이트 로딩 우선순위:
    /// 1) 실행 파일 옆 Assets/{name}.png (+ .json) — 사용자가 직접 스프라이트를 교체할 수 있음
    /// 2) exe 내부 EmbeddedResource (Assets.{name}.png / .json) — 단일 exe 파일만 옮겨도 바로 실행
    /// 3) 코드로 그린 임시 스프라이트(PlaceholderArt) — 안전 폴백
    /// </summary>
    public sealed class SpriteLibrary
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
        };

        public SpriteSheet Titan { get; private init; } = null!;
        public SpriteSheet ScoutEren { get; private init; } = null!;
        public SpriteSheet ScoutMikasa { get; private init; } = null!;
        public SpriteSheet ScoutLevi { get; private init; } = null!;
        public SpriteSheet Steam { get; private init; } = null!;
        public SpriteSheet Slash { get; private init; } = null!;
        public SpriteSheet Spark { get; private init; } = null!;
        public SpriteSheet ThunderSpear { get; private init; } = null!;
        public SpriteSheet Explosion { get; private init; } = null!;

        public SpriteSheet GetScout(int index) => (index % 3) switch
        {
            0 => ScoutEren,
            1 => ScoutMikasa,
            _ => ScoutLevi,
        };

        public static SpriteLibrary Load(string assetsDir) => new()
        {
            Titan = LoadSheet(SpriteDefs.Titan, assetsDir),
            ScoutEren = LoadSheet(SpriteDefs.ScoutEren, assetsDir),
            ScoutMikasa = LoadSheet(SpriteDefs.ScoutMikasa, assetsDir),
            ScoutLevi = LoadSheet(SpriteDefs.ScoutLevi, assetsDir),
            Steam = LoadSheet(SpriteDefs.Steam, assetsDir),
            Slash = LoadSheet(SpriteDefs.Slash, assetsDir),
            Spark = LoadSheet(SpriteDefs.Spark, assetsDir),
            ThunderSpear = LoadSheet(SpriteDefs.ThunderSpear, assetsDir),
            Explosion = LoadSheet(SpriteDefs.Explosion, assetsDir),
        };

        private static SpriteSheet LoadSheet(SheetDef fallback, string dir)
        {
            string pngPath = Path.Combine(dir, fallback.Name + ".png");
            string jsonPath = Path.Combine(dir, fallback.Name + ".json");

            SheetDef def = fallback;
            if (File.Exists(jsonPath))
            {
                def = JsonSerializer.Deserialize<SheetDef>(File.ReadAllText(jsonPath), JsonOptions) ?? fallback;
            }
            else if (TryOpenEmbedded($"{fallback.Name}.json", out var jsonStream))
            {
                using (jsonStream)
                using (var reader = new StreamReader(jsonStream))
                {
                    def = JsonSerializer.Deserialize<SheetDef>(reader.ReadToEnd(), JsonOptions) ?? fallback;
                }
            }

            BitmapSource source;
            if (File.Exists(pngPath))
            {
                source = LoadPngFromFile(pngPath);
            }
            else if (TryOpenEmbedded($"{fallback.Name}.png", out var pngStream))
            {
                using (pngStream)
                {
                    source = LoadPngFromStream(pngStream);
                }
            }
            else
            {
                source = PlaceholderArt.Build(def);
            }

            return SpriteSheet.FromBitmap(source, def);
        }

        private static bool TryOpenEmbedded(string fileName, out Stream stream)
        {
            var asm = Assembly.GetExecutingAssembly();
            string resName = $"TitanDesktopBattle.Assets.{fileName}";
            var s = asm.GetManifestResourceStream(resName);
            if (s != null)
            {
                stream = s;
                return true;
            }
            stream = Stream.Null;
            return false;
        }

        private static BitmapSource LoadPngFromFile(string path)
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.EndInit();
            image.Freeze();
            return image;
        }

        private static BitmapSource LoadPngFromStream(Stream stream)
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.EndInit();
            image.Freeze();
            return image;
        }

        /// <summary>임시 시트를 PNG+JSON으로 저장 (스프라이트 커스터마이징 견본용).</summary>
        public static void ExportPlaceholders(string outDir)
        {
            Directory.CreateDirectory(outDir);
            foreach (var def in SpriteDefs.All)
            {
                var bitmap = PlaceholderArt.Build(def);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = File.Create(Path.Combine(outDir, def.Name + ".png")))
                    encoder.Save(stream);
                File.WriteAllText(Path.Combine(outDir, def.Name + ".json"), JsonSerializer.Serialize(def, JsonOptions));
            }
        }
    }
}
