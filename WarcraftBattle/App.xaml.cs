using System;
using System.IO;
using System.Windows;
using WarcraftBattle.Engine;

namespace WarcraftBattle
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            try
            {
                string assetsDir = Path.Combine(AppContext.BaseDirectory, "Assets");
                var library = SpriteLibrary.Load(assetsDir);
                var window = new OverlayWindow(library);
                MainWindow = window;
                window.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"WarcraftBattle 시작 중 오류가 발생했습니다:\n\n{ex.Message}",
                    "WarcraftBattle",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown(1);
            }
        }
    }
}
