using System.IO;

namespace DesktopCompanion.Shell;

internal static class Log
{
    private static readonly object Gate = new();

    public static string LocalDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopCompanion");

    public static string RoamingDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopCompanion");

    public static string LogFilePath => Path.Combine(LocalDataDir, "companion.log");

    public static string CrashLogPath => Path.Combine(LocalDataDir, "crash.log");

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null)
    {
        string body = ex is null ? message : $"{message}{Environment.NewLine}{ex}";
        Write("ERROR", body);
    }

    public static void WriteCrash(string source, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(LocalDataDir);
            string entry = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] [{source}]{Environment.NewLine}{ex}{Environment.NewLine}{new string('-', 72)}{Environment.NewLine}";
            lock (Gate)
            {
                File.AppendAllText(CrashLogPath, entry);
            }
        }
        catch
        {
            // Never throw from crash logging.
        }
    }

    private static void Write(string level, string message)
    {
        try
        {
            Directory.CreateDirectory(LocalDataDir);
            string line = $"[{DateTimeOffset.Now:HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}";
            lock (Gate)
            {
                File.AppendAllText(LogFilePath, line);
            }
        }
        catch
        {
            // Best-effort diagnostics only.
        }
    }
}
