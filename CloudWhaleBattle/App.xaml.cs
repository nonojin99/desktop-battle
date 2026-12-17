using System;
using System.IO;
using System.Linq;
using System.Windows;
using CloudWhaleBattle.Engine;

namespace CloudWhaleBattle
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            string assets = Path.Combine(AppContext.BaseDirectory, "Assets");

            // CloudWhaleBattle.exe --export-placeholders
            // 임시 스프라이트시트를 PNG+JSON으로 저장하고 종료합니다. Blender 렌더 크기·행 배치 참고용.
            if (e.Args.Contains("--export-placeholders"))
            {
                string outDir = Path.Combine(assets, "_placeholder");
                SpriteLibrary.ExportPlaceholders(outDir);
                MessageBox.Show($"임시 스프라이트시트를 저장했어요:\n{outDir}", "CloudWhaleBattle");
                Shutdown();
                return;
            }

            var library = SpriteLibrary.Load(assets);
            var window = new OverlayWindow(library);
            MainWindow = window;
            window.Show();
        }
    }
}
