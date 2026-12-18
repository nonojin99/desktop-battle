using System.Runtime.InteropServices;

namespace DesktopCompanion.Win32;

internal static class Shcore
{
    [DllImport("shcore.dll")]
    public static extern int GetDpiForMonitor(
        nint hmonitor,
        MONITOR_DPI_TYPE dpiType,
        out uint dpiX,
        out uint dpiY);

    public static int GetEffectiveDpi(nint hMonitor)
    {
        try
        {
            int hr = GetDpiForMonitor(hMonitor, MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out uint dpiX, out _);
            if (hr == 0 && dpiX >= 48)
            {
                return (int)dpiX;
            }
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }

        return 96;
    }
}
