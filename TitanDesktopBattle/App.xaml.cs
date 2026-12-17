using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using TitanDesktopBattle.Engine;

namespace TitanDesktopBattle
{
    public partial class App : Application
    {
        private Mutex? _singleInstanceMutex;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            string assets = Path.Combine(AppContext.BaseDirectory, "Assets");

            // TitanDesktopBattle.exe --export-placeholders
            // 스프라이트 커스터마이징 견본 PNG+JSON을 저장하고 종료합니다.
            if (e.Args.Contains("--export-placeholders"))
            {
                string outDir = Path.Combine(assets, "_placeholder");
                SpriteLibrary.ExportPlaceholders(outDir);
                MessageBox.Show($"임시 스프라이트시트를 저장했습니다:\n{outDir}", "TitanDesktopBattle");
                Shutdown();
                return;
            }

            // 중복 실행 방지: 이미 실행 중이면 조용히 종료
            _singleInstanceMutex = new Mutex(true, "Global\\TitanDesktopBattle_SingleInstance_Mutex", out bool createdNew);
            if (!createdNew)
            {
                Shutdown();
                return;
            }

            var library = SpriteLibrary.Load(assets);
            var window = new OverlayWindow(library);
            MainWindow = window;
            window.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                _singleInstanceMutex?.ReleaseMutex();
                _singleInstanceMutex?.Dispose();
            }
            catch { }
            base.OnExit(e);
        }
    }
}
