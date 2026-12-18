using System.IO;
using System.Runtime;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using DesktopCompanion.Core.Config;
using DesktopCompanion.Overlay;
using DesktopCompanion.Shell;
using DesktopCompanion.Win32;

namespace DesktopCompanion;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = "Local\\DesktopCompanion_SingleInstance_v1";

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private CompanionHost? _host;

    internal void ReleaseSingleInstanceMutex()
    {
        if (_singleInstanceMutex is null)
        {
            return;
        }

        if (_ownsMutex)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch
            {
                // Ignore if already released.
            }

            _ownsMutex = false;
        }

        _singleInstanceMutex.Dispose();
        _singleInstanceMutex = null;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        InstallGlobalExceptionHandlers();

        if (HasArg(e.Args, "--selftest"))
        {
            int code = RunSelfTest();
            Shutdown(code);
            return;
        }

        bool isRestart = HasArg(e.Args, "--restart");
        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        _ownsMutex = createdNew;

        if (!createdNew && isRestart)
        {
            try
            {
                _ownsMutex = _singleInstanceMutex.WaitOne(TimeSpan.FromSeconds(3));
            }
            catch (AbandonedMutexException)
            {
                _ownsMutex = true;
            }
        }

        if (!_ownsMutex)
        {
            Log.Info("Another DesktopCompanion instance is already running; exiting.");
            ReleaseSingleInstanceMutex();
            Shutdown(0);
            return;
        }

        try
        {
            GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
        }
        catch
        {
            // Optional GC hint.
        }

        try
        {
            _host = new CompanionHost(Dispatcher);
            _host.Start();
        }
        catch (Exception ex)
        {
            Log.WriteCrash("Startup", ex);
            Log.Error("Fatal startup error.", ex);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _host?.Dispose();
            _host = null;
        }
        catch (Exception ex)
        {
            Log.WriteCrash("OnExit", ex);
        }

        ReleaseSingleInstanceMutex();
        base.OnExit(e);
    }

    private void InstallGlobalExceptionHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.WriteCrash("AppDomain.UnhandledException", args.ExceptionObject as Exception);
        };

        DispatcherUnhandledException += (_, args) =>
        {
            Log.WriteCrash("DispatcherUnhandledException", args.Exception);
            args.Handled = true;
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.WriteCrash("TaskScheduler.UnobservedTaskException", args.Exception);
            args.SetObserved();
        };
    }

    private static bool HasArg(string[] args, string flag)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static int RunSelfTest()
    {
        var errors = new List<string>();
        string defaultSkinId = string.Empty;
        int embeddedAssetCount = 0;
        int skinCount = 0;
        bool perMonitorV2 = false;

        try
        {
            var resources = new ResourceResolver();
            embeddedAssetCount = resources.EmbeddedFileNames.Count;

            string[] requiredAssets =
            {
                "skins.json",
                "vfx_rules.default.json",
                "app.ico",
                "sfx_dbz_bgm.wav",
                "sfx_dbz_teleport.wav",
                "sfx_dbz_aura.wav",
                "sfx_aot_wire.wav"
            };

            foreach (string asset in requiredAssets)
            {
                if (!resources.Exists(asset))
                {
                    errors.Add($"Missing required embedded asset: {asset}");
                }
            }

            var skins = new SkinLibrary(resources);
            defaultSkinId = skins.DefaultSkinId;
            skinCount = skins.Skins.Count;
            errors.AddRange(skins.ValidateMetadataAndAssets());

            CompanionSettings defaultSettings = CompanionSettings.CreateDefault();
            if (!string.Equals(defaultSettings.General.DefaultSkinId, "dbz_goku_ssj", StringComparison.Ordinal))
            {
                errors.Add($"Default settings skin expected 'dbz_goku_ssj', got '{defaultSettings.General.DefaultSkinId}'.");
            }

            if (OperatingSystem.IsWindows())
            {
                try
                {
                    nint ctx = User32.GetThreadDpiAwarenessContext();
                    perMonitorV2 = User32.AreDpiAwarenessContextsEqual(
                        ctx,
                        NativeConstants.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
                }
                catch
                {
                    perMonitorV2 = false;
                }
            }
        }
        catch (Exception ex)
        {
            errors.Add($"Unhandled exception in selftest: {ex.Message}");
        }

        try
        {
            Directory.CreateDirectory(Log.LocalDataDir);
            string reportPath = Path.Combine(Log.LocalDataDir, "selftest.json");
            var report = new
            {
                passed = errors.Count == 0,
                timestampUtc = DateTimeOffset.UtcNow,
                defaultSkinId,
                skinCount,
                embeddedAssetCount,
                perMonitorV2,
                errors
            };
            File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Ignore write errors in restricted environments.
        }

        return errors.Count == 0 ? 0 : 1;
    }
}
