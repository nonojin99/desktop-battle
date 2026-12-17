using System;
using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace CloudWhaleBattle.Engine
{
    /// <summary>
    /// Assets/{name}.png (+ 선택: {name}.json)가 있으면 그 그림을, 없으면 코드로 그린 임시 그림을 씁니다.
    /// 그래서 그림 파일이 하나도 없어도 바로 실행됩니다.
    /// </summary>
    public sealed class SpriteLibrary
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
        };

        public SpriteSheet Whale { get; private init; } = null!;
        public SpriteSheet Knight { get; private init; } = null!;
        public SpriteSheet Scale { get; private init; } = null!;
        public SpriteSheet Puff { get; private init; } = null!;
        public SpriteSheet Spark { get; private init; } = null!;

        public static SpriteLibrary Load(string assetsDir) => new()
        {
            Whale = LoadOrPlaceholder(SpriteDefs.Whale, assetsDir),
            Knight = LoadOrPlaceholder(SpriteDefs.Knight, assetsDir),
            Scale = LoadOrPlaceholder(SpriteDefs.Scale, assetsDir),
            Puff = LoadOrPlaceholder(SpriteDefs.Puff, assetsDir),
            Spark = LoadOrPlaceholder(SpriteDefs.Spark, assetsDir),
        };

        private static SpriteSheet LoadOrPlaceholder(SheetDef fallback, string dir)
        {
            string png = Path.Combine(dir, fallback.Name + ".png");
            string json = Path.Combine(dir, fallback.Name + ".json");

            SheetDef def = File.Exists(json)
                ? JsonSerializer.Deserialize<SheetDef>(File.ReadAllText(json), JsonOptions) ?? fallback
                : fallback;

            BitmapSource source = File.Exists(png) ? LoadPng(png) : PlaceholderArt.Build(def);
            return SpriteSheet.FromBitmap(source, def);
        }

        private static BitmapSource LoadPng(string path)
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.CacheOption = BitmapCacheOption.OnLoad; // 파일 잠금 없이 메모리로 읽기
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.EndInit();
            image.Freeze();
            return image;
        }

        /// <summary>임시 시트를 PNG+JSON으로 저장. 실제 그림을 만들 때 크기·행 배치 견본으로 씁니다.</summary>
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
