using System;
using System.IO;
using System.Threading;
using System.Windows;
using DragonBallBattle.Engine;

namespace DragonBallBattle
{
    public partial class App : Application
    {
        private Mutex? _singleInstanceMutex;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _singleInstanceMutex = new Mutex(true, "Global\\DragonBallBattle_SingleInstance_Mutex", out bool createdNew);
            if (!createdNew)
            {
                Shutdown();
                return;
            }

            string assets = Path.Combine(AppContext.BaseDirectory, "Assets");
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
